using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// How every time a run's records hold is written and read - <c>flow.json</c>, each <c>step.json</c>,
/// <c>workflow.json</c>, <c>workflow-plan.jsonl</c>, <c>pre-existing-issues.jsonl</c>, the events, <c>questions.jsonl</c>, <c>stop.json</c>,
/// <c>inbox.json</c>, the owner and the report: UTC, <c>yyyy-MM-dd HH:mm:ss</c>,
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
    public static string Written(DateTimeOffset at) => Written(at, Form);

    /// <summary>A time in <paramref name="form"/>, UTC.</summary>
    /// <param name="at">The time.</param>
    /// <param name="form">The form.</param>
    internal static string Written(DateTimeOffset at, string form) => at.ToUniversalTime().ToString(form, CultureInfo.InvariantCulture);

    /// <summary><paramref name="at"/> as it is written and read back: in UTC, cut to the whole second.</summary>
    /// <param name="at">A moment.</param>
    internal static DateTimeOffset Cut(DateTimeOffset at) => new(at.UtcTicks - (at.UtcTicks % TimeSpan.TicksPerSecond), TimeSpan.Zero);

    /// <summary>The time <paramref name="reader"/> stands at, written in <paramref name="form"/>; anything else refuses.</summary>
    /// <param name="reader">The reader.</param>
    /// <param name="form">The form.</param>
    /// <exception cref="JsonException">It is no time written so.</exception>
    internal static DateTimeOffset Read(ref Utf8JsonReader reader, string form)
        => reader.TokenType == JsonTokenType.String
            && DateTimeOffset.TryParseExact(reader.GetString(), form, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
                ? at
                : throw new JsonException($"a time is written '{form}' (UTC)");

    /// <summary>Reads a time as it is written; anything else refuses, for a record is never guessed at.</summary>
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Read(ref reader, Form);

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
/// <param name="Step">
/// The declared step the instance is one of: its own name, beside its <see cref="Place"/> - and its dotted path, with no
/// place, in an event a release up to 0.7.2 wrote; null where no instance is named.
/// </param>
/// <param name="From">The state the instance stood in before it; null where none applies.</param>
/// <param name="To">The state the instance stands in now; null where none applies.</param>
/// <param name="Attempt">Which attempt of the instance's visit the event tells of; null for the run's own events.</param>
/// <param name="Detail">What the event says in words, where the kinds alone cannot.</param>
/// <param name="Session">
/// The run's session the event belongs to, from 1, one more for each session the run's engines drive: what its start wrote
/// - held, or at once before the session was driven - among it, and what was written after its end and before the next
/// session's, which the time between the two runs over (<see cref="FlowRunReport"/>). Every event names one; one that names
/// none is one only a release older than 0.7.2 wrote, and does not read (<see cref="Problem"/>).
/// </param>
/// <param name="Place">
/// The number of that declared step in the run's definition (<see cref="FlowScope.Tree.All"/>), as long at any depth; null
/// where no instance is named, and in an event an older release wrote.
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
    int? Session = null,
    int? Place = null)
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
            : !FlowInstanceId.IsId(Instance ?? "step") && Instance is not null ? $"'{Instance}' is not an instance id"
            : Session is null ? "it names no session of the run, as only a release older than 0.7.2 wrote it"
            : Session is < 1 ? $"its session is {Session.Value.ToString(CultureInfo.InvariantCulture)}, and a run's first session is 1"
            : FlowScope.PlaceProblem(Place) is { } place ? place
            : Place is not null && Step is null ? "it holds the place of a step it does not name"
            : null;
}

/// <summary>
/// A step's own record, <c>step.json</c> in its directory - the run's or an agent's, as the rule places it: the full
/// record of that step, written first, so after a crash it can differ from the index only by being ahead of it.
/// </summary>
/// <param name="Instance">The instance's id: a key in a run this build began, its dotted spelling in one an earlier release began (<see cref="FlowInstanceTree"/>).</param>
/// <param name="Step">The declared step it is an instance of: its own name, beside its <see cref="Place"/> - and its dotted path, with no place, in a record a release up to 0.7.2 wrote.</param>
/// <param name="Group">Whether this is a group's own record - of an expansion or of an iteration.</param>
/// <param name="State">How the instance stands: one of <see cref="FlowInstanceState"/>'s names, exactly.</param>
/// <param name="Attempt">Which attempt of this visit has run: 1 for the first, one more for each retry.</param>
/// <param name="Visit">Which visit of the step this is.</param>
/// <param name="Answers">The answers the questions of this visit were given that went back into an attempt of it, in the order they were given (<see cref="FlowInstance.Answers"/>).</param>
/// <param name="WaitsOn">What the instance waits on, where it waits: a dependency, a claim, a counter, a question, the resume.</param>
/// <param name="Assumptions">
/// What the step's agents assumed where a person could have told it, of every attempt of the visit - the envelope's own
/// shape of each - read as <c>&lt;step&gt;.assumptions</c> and written into the run's own <c>run.assumptions</c>; null
/// where nothing was.
/// </param>
/// <param name="Type">The step's type; null for a group's own record.</param>
/// <param name="StartedAt">
/// The step's first start, which no later attempt, resume or redraw moves; one attempt's own start is its entry's in
/// <see cref="FlowStepMeasure.Attempts"/>; written null until it has.
/// </param>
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
/// <param name="Agent">The agent the step works in - as its <c>in</c> or <c>of</c> names, made by its create-agent - where it names one, as the engine stores it (<see cref="FlowInstance.WorksIn"/>).</param>
/// <param name="Made">
/// The agent the step makes - a create-agent step's, or the read-only one of its own a reason step works in: named by the
/// engine and written here, with <paramref name="Model"/>, before anything makes it, so the step run again asks for the
/// same agent; null for a step that makes none, and for one whose name is spent.
/// </param>
/// <param name="Question">
/// The id of the question the step asks and no answer has come for, or one answered whose answer is still to be carried out:
/// the visit of the recovery it gives waits, or an accept or a fail is being carried out; null where there is neither.
/// </param>
/// <param name="Handoff">The handoff a stop left, where one was written: who wrote it and why.</param>
/// <param name="Output">The step's output, as later steps read it; null where it wrote none.</param>
/// <param name="Item">The work item of the <c>forEach</c> this instance is one of; null outside every one.</param>
/// <param name="Index">The item's index, from 0; null outside every <c>forEach</c>.</param>
/// <param name="Iteration">The iteration of the <c>repeat</c> this instance is one of, from 1; null outside every one.</param>
/// <param name="Handlers">What the ending of this step owes and owes no longer: each handler declared beside it, and where it stands - <c>owed</c>, <c>raised</c>, <c>done</c>, <c>passed</c> or <c>left</c> (<see cref="FlowHandlerState.States"/>).</param>
/// <param name="HandledBy">The handler that took this step's failure, where one did: its name; the question whose answer accepted its ending at a bound, where it did that.</param>
/// <param name="Leftover">What a repeat that ended with its until still false says it left, as its leftover expression read it; null where the loop names none.</param>
/// <param name="RaisedBy">The instance whose ending raised this one - a handler's source; the step whose failure a visit of the recovery took, or the triage whose issue it fixes; the step that reported the issue a triage triages - null for every step the schedule starts. Only a handler is one its source's ending waits on: the source's <paramref name="Handlers"/> name it.</param>
/// <param name="Direction">The solution a question of it was answered fix with, which its agents are told; null where none was.</param>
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
/// refusal whose only obstacle was a lock another run held and <c>FilesHeld</c> for one whose only obstacle was files
/// another program held open, which the retry table runs again and a run that ended on it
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
/// <param name="Told">
/// Each telling of the step by a plan update, as a record an earlier build wrote kept them inside it: read for ever, never
/// written - the resume that takes such a run up makes the step's log whole of them once and writes its record naming the
/// log (<c>FlowResume.Load</c>). This build keeps them in the step's own log of them beside its record (<see cref="ToldKept"/>), a line for each
/// telling and for each taking out of one, written once, so a step told by as many updates as a run takes writes what they are,
/// never every telling again at each write of its record. Null where none did, and in every record this build writes.
/// </param>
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
/// for every other record: a visit's record that keeps none is one only a release older than 0.7.0 wrote, refused
/// where it is met (<see cref="FlowStepRecord.OnlyOlderReleasesWrote"/>).
/// </param>
/// <param name="RaisedByAttempt">
/// A handler's or a recovery's visit: the attempt of the instance <paramref name="RaisedBy"/> names whose ending raised
/// it, written with its first record - a source run again as a new attempt raises its handlers anew for that attempt's
/// ending, so which raise answers which ending is read from here. Null for every other record. A visit of the recovery a
/// release up to 0.7.2 made names none - those releases wrote it of a handler's visit alone - and is read as attempt 0,
/// which no source's attempt is; a handler's visit whose record names none is one only a release older than 0.7.0 wrote,
/// refused where it is met (<see cref="FlowStepRecord.OnlyOlderReleasesWrote"/>).
/// </param>
/// <param name="Reruns">
/// A visit of the recovery that ended done: what it sent the run back to as what it put right runs again - each by the id
/// of the instance it sent back, the step whose failure it took or the reporter of an issue it fixed - each written in
/// the same write as that decision, the redirect or the question the redirect asks, so a session that goes on decides
/// none of them again, whatever became of it: made, given up by a <c>no</c>, dropped with a work item a plan update
/// brings to rest, or resetting nothing. Empty from its done record until one is decided; null for every other record:
/// a done visit whose record keeps none is one only a release older than 0.7.0 wrote, refused where it is met
/// (<see cref="FlowStepRecord.OnlyOlderReleasesWrote"/>). A handler put right is run again as a new visit, whose own first
/// record says it (<see cref="RaisedByAttempt"/>).
/// </param>
/// <param name="Retried">
/// A visit that failed whose next visit the schedule draws in its place: a group's, run again as a retry the schedule
/// opens - answered <c>retry</c>, or its failure's stop run again at a resume - and an always step's whose failure ended
/// the run, or was answered <c>retry</c>, which is settled for the always phase to decide anew. Written with the write
/// that settles its failure, so a session that takes the run up while the visit is still its scope's newest draws its new
/// visit, which the schedule had not drawn yet. And a visit of the recovery whose retry waits - for a visit at work on an
/// issue its visit would fix, its own or one it would mend beside it, to end; for its turn among the fixes of such an issue,
/// taken in the order their triages ended; or for a session that gives the recovery work - until that retry's own visit is
/// made. Null for every other record.
/// </param>
/// <param name="CarriesOn">
/// An item's own record: the instance whose work item it carries on, or its own id, where its work item is its own -
/// settled as the item is opened, or made for a piece of a plan update, and never changed after, so whatever reads the
/// run's work items reads each item once, as it is made. Where its group's visit took no other's place it is its own,
/// unless it joins its round for a piece of a plan update it was owed, which settles it as it does one made for a piece;
/// where the visit took another's (<paramref name="InPlaceOf"/>), told, and which item of that visit it is can be told,
/// that one's. One made for a piece carries on the instance it visits again (<paramref name="AgainOf"/>), or the one a redo or
/// an undo started from, and is its own where it is work the plan did not have, whatever else is named so. Null where
/// which item it carries on cannot be told: <paramref name="MayCarryOn"/> says what it may. An earlier release kept none
/// of this, and visited one again for work the plan did not have too: the session that takes such a run up settles each
/// of its items once, as its records read (<see cref="FlowItems"/>), and writes it into the item's own record as it
/// starts, so no later session settles it again; until then, whether two instances are one work item is not known,
/// however they are named.
/// </param>
/// <param name="MayCarryOn">
/// An item's own record where which work item it carries on cannot be told - its visit took the place of one whose items
/// it may be, and no value of theirs names one alone, or one does and whose place its visit took is not told, so that one
/// is all it may be (with <paramref name="MayCarryOnAlone"/> where the place it may have is its visit's alone): each
/// instance whose work item it may carry on, every one read as one work item with it, whose changes nobody is known to
/// have made (<see cref="FlowItems"/>). Settled as the item is
/// opened, or once by the session that takes up a run an earlier release began, and never changed after; null for
/// every other record.
/// </param>
/// <param name="MayCarryOnAlone">
/// Where <paramref name="MayCarryOn"/> names one instance: <see langword="true"/> where no other item may carry that one
/// on - its visit took the place of that one's alone - which what is opened inside it reads (<see cref="FlowPlaces"/>).
/// Null for every other record.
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
    string? InPlaceOf = null,
    IReadOnlyList<string>? MayCarryOn = null,
    bool? MayCarryOnAlone = null) : IRecordEntry
{
    /// <summary>The instance's id, which the run's steps hold its record once under (<see cref="FlowStepsHeld"/>).</summary>
    string IRecordEntry.Id => Instance;

    /// <summary>Where a failure can leave the run, as the record names each of <see cref="FlowFailure"/>'s values.</summary>
    public static readonly IReadOnlyList<string> Failures = [.. Enum.GetValues<FlowFailure>().Select(NameOf)];

    /// <summary>
    /// The number of the declared step this is an instance of in the run's definition (<see cref="FlowScope.Tree.All"/>),
    /// beside its own name (<see cref="Step"/>): as long at any depth, where the dotted path a release up to 0.7.2 wrote in
    /// its place grows with the groups the step is declared in. Null in a record such a release wrote, whose
    /// <see cref="Step"/> is that path; each record says which it is, for a run such a release began goes on with records of
    /// both. <see cref="FlowScope.Tree.PlaceOf(string, int?, out string?)"/> is the one reader of the two.
    /// </summary>
    public int? Place { get; init; }

    /// <summary>
    /// In a run this build began, whose instances are keys, the key of the instance this one stands in
    /// (<see cref="FlowInstanceTree.LinkOf"/>): a member's scope's, an iteration's or an item's loop's visit's; null at the
    /// run's top, and in a run an earlier release began, whose ids are spelt and link nothing.
    /// </summary>
    public string? Parent { get; init; }

    /// <summary>
    /// In a run this build began, its own mark - a member's name with its visit from the second, an iteration's <c>#n</c>,
    /// an item's <c>[n]</c> - which with <see cref="Parent"/> makes its key, so a reader holds the run's instances again from
    /// their records alone (<see cref="FlowInstanceTree.Hold"/>); null in a run an earlier release began.
    /// </summary>
    public string? Mark { get; init; }

    /// <summary>
    /// A group's visit that failed by itself - no member of it failed, it did: a round past a cap on the run's instances, a
    /// use whose outputs or inputs cannot be read, a loop whose condition cannot be read - so nothing more of it starts and
    /// it ends failed once what is at work in it has ended: the code and the words it ends with, written in the write that
    /// says it, so a session that takes the run up while the visit is still open ends it so, however the session before
    /// ended. Null for
    /// every other record, for a group a member's failure fails (that member's own record says it took the failure), and
    /// in a record an earlier release or an earlier build of this one wrote, which kept none of it.
    /// </summary>
    public FlowGroupFailing? Failing { get; init; }

    /// <summary>The question whose plan the step makes, by its id, where one raised it (<see cref="WorkflowStep.RaisedByPlan"/>); null for every other step.</summary>
    public string? PlansFor { get; init; }

    /// <summary>
    /// True for an instance whose making passed a cap on the run's instances - refused as it was made, or made failed for a
    /// <c>when</c> that could not be read, which is never refused: what a new attempt of it is refused again for while the
    /// run still holds more than that cap allows, never one made inside the cap that never began for another reason. Null for every other record, and in a record an earlier release or an earlier build of this one
    /// wrote, which kept none of it.
    /// </summary>
    public bool? PastTheCap { get; init; }

    /// <summary>
    /// How far the step's own log of its tellings by plan updates reads (<see cref="OrchestratorLayout.StepToldFileName"/>):
    /// its lines up to the byte this names are the record's, folded into what the step was told by
    /// <see cref="FlowStepTellings.Fold"/> - lines past it a crash between the log's write and the record's left, none of
    /// the record's, which the next write of the log cuts. Null where the step was told nothing, and in a record an earlier
    /// build wrote, whose tellings, where it kept any, are its own (<see cref="Told"/>).
    /// </summary>
    public FlowStepToldKept? ToldKept { get; init; }

    /// <summary>
    /// True for a new attempt a session that takes the run up gave a failure that ended the run, not admitted yet - its
    /// <c>when</c> not read again, the caps not asked - written in the write that makes the attempt, so a crash or a failed
    /// write before its admission leaves it owed, and every session that takes the run up admits it before anything runs.
    /// Null for every other record, and in a record an earlier release or an earlier build of this one wrote, which kept
    /// none of it.
    /// </summary>
    public bool? AdmissionOwed { get; init; }

    /// <summary>
    /// A question the run's log of questions may not hold yet, whole and open, as that log is to hold it: the one a running
    /// step's attempt asks, written in the one write of the step's own record that goes before that question is on the disk
    /// (<see cref="IFlowRecords.StepAnswered"/>), so a process ended between the two leaves the question where a resume
    /// finds it, which puts it in that log where it holds no question of its id (<see cref="FlowResume.Load"/>), and the
    /// step's agent is never asked, nor paid, again; and the one a step waits on that no write of that log holding it has
    /// been whole - its write failed, and the one made again before the session's last record too - whichever it is, its
    /// attempt's or one the engine raised on it, a failure's among them, which every later record of the step says while it
    /// waits on it, and none once a write holding it is whole. The run's state and its log of steps never say it, and refuse a
    /// step that does (<see cref="AskingAmong"/>). Null for every other record, and in a record
    /// an earlier release or an earlier build of this one wrote, which kept none of it.
    /// </summary>
    public FlowQuestionEntry? Asking { get; init; }

    /// <summary>
    /// What the step kept in the run's record of affected tests that no whole write of that record holds: each entry it
    /// kept there, whole, as the write that failed was to put it. Said by the step's own record alone, as
    /// <see cref="Asking"/> is, so a step that stands done beside a record of affected tests that lacks what its answer named
    /// says it, and the resume keeps it there again (<see cref="FlowResume.TakeUpTheKeeping"/>) before anything reads that
    /// record: the answer is never paid for again, and no gate runs without its tests. Null for every other record.
    /// </summary>
    public IReadOnlyList<FlowAffectedTests>? Keeping { get; init; }

    /// <summary>
    /// Of a test step its <c>when</c> skipped: the entry it took out of the run's record of affected tests, and where in the
    /// run's own order (<see cref="FlowTookOut"/>), said for good. So a resume takes it out again where no write of that
    /// record without it was whole, and never puts back one a step kept before it
    /// (<see cref="FlowResume.TakeUpTheKeeping"/>). Null for every other, and where it kept nothing there.
    /// </summary>
    public FlowTookOut? TookOut { get; init; }

    /// <summary>
    /// True for a visit a person's answer to its failure skipped - <c>skip</c> answered to the question its
    /// <c>onFailure: pause</c> asked, or to the one the recovery asks at its bound: a failure settled with the visit kept
    /// (<see cref="FlowInstance.SettledWithItsVisitKept"/>), so a group so skipped is put in progress again around a round a
    /// plan update adds to the work-item group in it, as one whose failure a handler took is. Null for every other record,
    /// and in a record an earlier release or an earlier build of this one wrote, which kept none of it: such a skip reads as
    /// one no answer made, for ever.
    /// </summary>
    public bool? SkippedOverItsFailure { get; init; }

    /// <summary>
    /// True for a triage given up - over its own failure, or that of the fix it had sent - whose issue is there still: nothing
    /// built since that report was made has it fixed, whichever triage had it built. Of the triages of one issue the one that met
    /// it last alone says so. What a person is told the run leaves them is read of it (<see cref="FlowGivenUp"/>). Null for
    /// every other record.
    /// </summary>
    public bool? LeavesItsIssue { get; init; }

    /// <summary>
    /// True for a triage of whose issue a person, or the workflow, chose a workaround or a plan, and which the run has solved all
    /// the same since that report was made, whichever triage had it built. What a person is told such a choice leaves them is read
    /// of it (<see cref="FlowReports.LeftForAPerson"/>). Null for every other record: one whose solution is not built, or was given up, among them.
    /// </summary>
    public bool? SolvedSince { get; init; }

    /// <summary>
    /// The id of each triage of its own whose issue it waits for no more: the fix of each waited, round, for the visit of the
    /// recovery this step is in, so the step was failed for it, and its next attempt goes on without that fix. Said in the write
    /// that says it failed, so a person asked of that failure is asked once, wherever the engine's process ends. Null where
    /// there is none.
    /// </summary>
    public IReadOnlyList<string>? WaitsCut { get; init; }

    /// <summary>
    /// True for a create-agent step that made its agent within a used workflow whose use, or one around it, says a
    /// <c>maxOpenAgents</c> of its own: its agent is counted there, and never against the run's, which the orchestrator's limit of
    /// open agents is (<see cref="FlowStatus.CountsBeside"/>). Null for every other record.
    /// </summary>
    public bool? OwnPool { get; init; }

    /// <summary>
    /// Where the visit's first attempt began in the run's own order, where a later attempt began since
    /// (<see cref="AttemptBegan"/> is the latest's): what a resume reads where a visit of the recovery's diagnosis began
    /// from, the first attempt any of its steps ever began, as the session before read it. Null where the latest attempt is
    /// the first, which a record says by saying nothing, and in a record an earlier release or an earlier build of this one
    /// wrote, which kept none of it: there the latest attempt is read as the first, as those builds read it.
    /// </summary>
    public long? FirstAttemptBegan { get; init; }

    /// <summary>
    /// A group's: where each value it carries on came from that read a red entry's log or a part of such an entry - an input
    /// its use was filled with, an output it declares or gathers, its work item, what it left as a loop - and a pause step's:
    /// where the question it asked did - by the number the run's step log says it whole by (<see cref="FlowStepsLine.Origins"/>), so a resume tells it to each step as the
    /// session that made it would have (<see cref="FlowOrigin"/>). Null where none did, and in a record an earlier release
    /// wrote, which kept none of it.
    /// </summary>
    public IReadOnlyList<FlowOriginNamed>? Origins { get; init; }

    /// <summary>
    /// A step that has not started that the admission walk did not decide: the number of the queue it waits in, as the run
    /// gave it (<see cref="FlowQueues{T}.NumberOf"/>) - 0 for one asked one by one - its own words none: one its class's word
    /// or a plan update's hold holds among them, parked in its queue. One put in its queue since that walk, which no walk
    /// weighed there yet, names none and says so in its own words (<see cref="FlowWaits.NotWeighed"/>). What it waits on is
    /// that word or the hold's, else - let out of being parked there since the last walk, which the lift says once for every step
    /// it let out - that none has weighed it, else the quiet, a claim past the place of its tree of its own (<see cref="OwnTree"/>), or its
    /// queue's word, which the run's step log says once for all the steps they hold
    /// (<see cref="FlowWaitsStanding.Whole"/>, <see cref="FlowWaitsStanding.LooseWordOf"/>), and a reader of the run's state
    /// puts back in its words. Null for every other record, and in a record an earlier release wrote, which says that word in
    /// its own words.
    /// </summary>
    public int? Queue { get; init; }

    /// <summary>
    /// A step that names the queue it waits in (<see cref="Queue"/>), of a queue told per step (<see cref="FlowQueueKey.ToldPerStep"/>):
    /// the tree of its own it claims, and what it claims of it. Where it stands past the place of that tree the run's step log
    /// says once for every step that claims it so (<see cref="FlowWaitTurn.OfTree"/>), it waits on a claim in the place of its
    /// queue's word, which a reader of the run's state puts back in its words. Null for every other record.
    /// </summary>
    public FlowStepOwnTree? OwnTree { get; init; }

    /// <summary>
    /// A visit of the check that opens the rounds of the work-item group plan updates owe their work to: the owed work it was
    /// handed as it started, each work item's name with the update whose piece it was handed for that name
    /// (<see cref="FlowJoined"/>) - a withdrawal among them. The round about to open from it asks whether that is what the
    /// updates owe it still (<see cref="FlowOwedWork.DiffersFrom"/>). Null for every other record, and where it was handed none.
    /// </summary>
    public IReadOnlyList<FlowJoined>? Joined { get; init; }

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
        => !FlowInstanceId.IsId(Instance) ? $"'{Instance}' is not an instance id"
            : FlowInstanceLink.Problem(Instance, Parent, Mark) is { } link ? link
            : string.IsNullOrWhiteSpace(Step) ? "it names no step"
            : FlowScope.PlaceProblem(Place) is { } place ? place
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
            : HandledBy is not null && !FlowInstanceId.IsId(HandledBy) && !FlowQuestionIds.IsWellFormed(HandledBy) ? $"'{HandledBy}' names neither an instance nor a question"
            : RaisedBy is not null && !FlowInstanceId.IsId(RaisedBy) ? $"'{RaisedBy}' is not an instance id"
            : RaisedByAttempt is not null && RaisedBy is null ? "it names the attempt of what raised it, and names nothing that raised it"
            : RaisedByAttempt < 1 ? $"it was raised for attempt {RaisedByAttempt.Value.ToString(CultureInfo.InvariantCulture)}, and the first is 1"
            : RaisedByUpdate is not null && !FlowUpdateIds.IsId(RaisedByUpdate) ? $"'{RaisedByUpdate}' is not an update's id"
            : LeftBy is not null && !FlowInstanceId.IsId(LeftBy) ? $"'{LeftBy}' is not an instance id"
            : Told?.Any(told => !FlowUpdateIds.IsId(told.Update) || string.IsNullOrWhiteSpace(told.How)) == true ? "one it was told holds no update or no way it reached it"
            : ToldKept is not null && Told is not null ? "it names its log of tellings and holds tellings of its own"
            : ToldKept?.Problem() is { } kept ? $"its log of tellings: {kept}"
            : EndedFor is not null && !FlowUpdateIds.IsId(EndedFor) ? $"it was ended for '{EndedFor}', which is not an update's id"
            : PieceOf is not null && !FlowUpdateIds.IsId(PieceOf) ? $"it carries a piece of '{PieceOf}', which is not an update's id"
            : (PieceOf ?? AgainOf) is not null && !Group ? "it carries a piece of a plan update, and only an instance of the work-item group does"
            : AgainOf is not null && !FlowInstanceId.IsId(AgainOf) ? $"it visits '{AgainOf}' again, which is not an instance id"
            : AgainOf is not null && AgainOf == Instance ? "it visits itself again"
            : AgainOf is not null && PieceOf is null ? "it visits an instance again for no piece of a plan update"
            : CarriesOn is not null && !Group ? "it says whose work item it carries on, and only an item's own record does"
            : CarriesOn is not null && !FlowInstanceId.IsId(CarriesOn) ? $"it carries on the work item of '{CarriesOn}', which is no item's instance"
            : CarriesOn is not null && AgainOf is not null && CarriesOn != AgainOf ? $"it visits '{AgainOf}' again, and says it carries on the work item of '{CarriesOn}'"
            : MayCarryOn is not null && !Group ? "it says whose work items it may carry on, and only an item's own record does"
            : MayCarryOn is not null && CarriesOn is not null ? $"it says it carries on the work item of '{CarriesOn}', and that which one it carries on cannot be told"
            : MayCarryOn is [] ? "it names no work item it may carry on"
            : MayCarryOn?.FirstOrDefault(may => !FlowInstanceId.IsId(may)) is { } none ? $"it may carry on the work item of '{none}', which is no item's instance"
            : MayCarryOn?.Contains(Instance, StringComparer.Ordinal) == true ? "it names its own work item among those it may carry on"
            : MayCarryOn?.GroupBy(may => may, StringComparer.Ordinal).FirstOrDefault(may => may.Count() > 1) is { } named ? $"it names '{named.Key}' twice among the work items it may carry on"
            : MayCarryOnAlone is not null && MayCarryOn is not [_] ? "it says whether it alone may carry on a work item, and names no one work item it may carry on"
            : InPlaceOf is not null && !Group ? "it says whose place it took, and only a group's visit does"
            : InPlaceOf is not null && !FlowInstanceId.IsId(InPlaceOf) ? $"it took the place of '{InPlaceOf}', which is not an instance id"
            : Handoff?.Problem() is { } handoff ? $"its handoff: {handoff}"
            : Targets?.FirstOrDefault(target => target.Problem() is not null) is { } target ? $"its target '{target.Agent}': {target.Problem()}"
            : Targets?.GroupBy(target => target.Agent, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice ? $"it names target '{twice.Key}' twice"
            : Skills?.Any(skill => skill is null || new[] { skill.Name, skill.Place, skill.File, skill.Digest, skill.FolderDigest, skill.Folder }.Any(string.IsNullOrWhiteSpace)) == true
                ? "a skill it was given names no name, place, file, digest or folder"
            : (Inputs is not null || Decided is not null) && !Group ? "it holds what only a group's own record holds: a use's inputs, or a loop's decision"
            : Origins?.Select(origin => origin is null ? "it says where a value it names not came from" : origin.Problem(Group, Type == "pause", Inputs, Index)).OfType<string>().FirstOrDefault() is { } unsound ? unsound
            : Origins?.GroupBy(origin => origin.Name, StringComparer.Ordinal).FirstOrDefault(origin => origin.Count() > 1) is { } again ? $"it says where '{again.Key}' came from twice"
            : Decided?.Problem() is { } decided ? $"its loop's decision: {decided}"
            : Counted is not null && !Group ? "it holds where a loop's bound counts from, and only a loop's own record does"
            : Counted?.Problem() is { } counted ? $"where its bound counts from: {counted}"
            : Thread is not null && !Group ? "it holds what a visit of the recovery puts right, and only a visit's own record does"
            : Thread?.Problem() is { } thread ? $"what it puts right: {thread}"
            : Reruns is not null && (!Group || RaisedBy is null) ? "it holds what a visit of the recovery sent the run back to, and only a visit's own record does"
            : Reruns?.FirstOrDefault(rerun => !FlowInstanceId.IsId(rerun)) is { } rerun ? $"it sent the run back to '{rerun}', which is not an instance id"
            : Retried is not null && State != nameof(FlowInstanceState.Failed) ? "it says a next visit is owed in its place, and only a visit that failed does"
            : Failing is not null && !Group ? "it says what failed a group by itself, and only a group's own record does"
            : PastTheCap == false ? "it says its making was not past a cap, which a record says by saying nothing"
            : AdmissionOwed == false ? "it says no admission is owed, which a record says by saying nothing"
            : AdmissionOwed is not null && State != nameof(FlowInstanceState.NotStarted) ? "it says a new attempt owes its admission, and only one not started does"
            : Asking is not null && State != nameof(FlowInstanceState.Running) && !string.Equals(Question, Asking.Id, StringComparison.Ordinal)
                ? "it holds the question its attempt asks, and only a running step's record, or one waiting on that very question, does"
            : Asking?.Problem() is { } asking ? $"the question its attempt asks: {asking}"
            : Asking is not null && Asking.State != "open" ? $"the question its attempt asks stands {Asking.State}, and one asked and not yet on the disk is open"
            : Asking is not null && !string.Equals(Asking.RaisedBy?.Step, Instance, StringComparison.Ordinal) ? "the question its attempt asks is not one its own step raised"
            : Keeping is [] ? "it says it keeps affected tests the run's record of them lacks, and names none"
            : Keeping is not null && FlowAffectedTestsFile.EntriesProblem(Keeping) is { } keeping ? $"the affected tests it keeps: {keeping}"
            : TookOut?.Problem() is { } tookOut ? tookOut
            : Keeping?.FirstOrDefault(kept => kept.By != Instance) is { } others ? $"the affected tests it keeps under '{others.Key}' are of '{others.By}', another step's"
            : SkippedOverItsFailure == false ? "it says no answer to its failure skipped it, which a record says by saying nothing"
            : SkippedOverItsFailure is not null && State != nameof(FlowInstanceState.Skipped) ? "it says a person's answer to its failure skipped it, and only a skipped visit does"
            : LeavesItsIssue == false ? "it says its issue is not left there, which a record says by saying nothing"
            : LeavesItsIssue is not null && (State != nameof(FlowInstanceState.Skipped) || Issue is null) ? "it says its issue is there still, given up, and only a skipped triage's does"
            : SolvedSince == false ? "it says its issue was not solved since, which a record says by saying nothing"
            : SolvedSince is not null && Issue is null ? "it says its issue was solved since it was decided on, and only a triage's record does"
            : WaitsCut is not null && (Group || WaitsCut.Count == 0) ? "it says which issues it waits for no more, and names none, or is a group, which waits for none"
            : OwnPool == false ? "it says its agent counts in no use's own pool, which a record says by saying nothing"
            : OwnPool is not null && (Type != "create-agent" || Made is null) ? "it says its agent counts in a use's own pool, and only a create-agent step that made one does"
            : FirstAttemptBegan is not null && AttemptBegan is null ? "it says where its first attempt began, and says no attempt began"
            : FirstAttemptBegan == AttemptBegan && FirstAttemptBegan is not null ? "it says its first attempt began where its latest did, which a record says by saying nothing"
            : FirstAttemptBegan > AttemptBegan || FirstAttemptBegan < 1 ? $"it says its first attempt began at {FirstAttemptBegan.Value.ToString(CultureInfo.InvariantCulture)}, after its latest began, or before the run's order counts from 1"
            : Measure?.Problem() is { } measure ? $"its measure: {measure}"
            : Queue < 0 ? $"it waits in queue {Queue.Value.ToString(CultureInfo.InvariantCulture)}, and the queues count from 0"
            : Queue is not null && (Group || State != nameof(FlowInstanceState.NotStarted) || WaitsOn is { Count: > 0 }) ? "it names the queue it waits in, and only a step not started that says no words of its own does"
            : OwnTree is not null && Queue is null ? "it names the tree of its own it claims in its queue, and only a step that names the queue it waits in does"
            : OwnTree?.Problem() is { } own ? $"its tree of its own: {own}"
            : Joined is not null && (Group || Joined.Count == 0) ? "it says the owed work it was handed, and only a check handed some does"
            : Joined?.Select(joined => joined.Problem()).FirstOrDefault(wrong => wrong is not null) is { } handed ? $"the owed work it was handed: {handed}"
            : Joined?.GroupBy(joined => joined.Item, StringComparer.Ordinal).FirstOrDefault(named => named.Count() > 1) is { Key: var handedTwice } ? $"it was handed the owed work item '{handedTwice}' twice"
            : null;

    /// <summary>
    /// What is wrong with this record beside the definition its run froze as it began: that it names a declared step the
    /// definition does not hold, or holds under another name - the record's own step, and the failed step a visit of the
    /// recovery puts right - by its place, or by the path a release up to 0.7.2 wrote, through the one reader of both
    /// (<see cref="FlowScope.Tree.PlaceOf(string, int?, out string?)"/>). Null when nothing is.
    /// </summary>
    /// <param name="tree">The definition's placed steps.</param>
    public string? PlaceProblem(FlowScope.Tree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);

        if (tree.PlaceOf(Step, Place, out var why) is null)
        {
            return why;
        }

        return Thread is { } thread && thread.PlacedIn(tree, out why) is null ? $"puts right the failure of a step, and {why}" : null;
    }

    /// <summary>
    /// What this record is, and what it lacks that only a release older than 0.7.0 left out, where it is in a shape only such
    /// a release wrote: a visit of the recovery that keeps no thread (<see cref="Thread"/>), one that ended done and keeps no
    /// list of what it sent the run back to (<see cref="Reruns"/>), a handler's visit that names no attempt of what raised
    /// it (<see cref="RaisedByAttempt"/>), a handler's visit that is a group whose record says it never started, a step
    /// whose redirect the run owes names a question withdrawn (<paramref name="askedWithdrawn"/>), or a step
    /// other than a visit of the recovery whose redirect the run owes names no question beside the question it asked of the
    /// agents that redirect would leave open (<paramref name="askedUnnamed"/>). Every release from 0.7.0 on writes each of
    /// them with the visit's first record, or with its done record, makes a handler's group running in its first record,
    /// writes a redirect out of the run's records before it withdraws its question,
    /// and names a redirect's question in the question's own write. The one owner of those shapes: every reader of a run's records
    /// beside its definition refuses a run whose records hold one (<see cref="FlowPlaced.RefuseWhatOnlyOlderReleasesWrote"/>),
    /// before anything is written. Null for every other record.
    /// </summary>
    /// <param name="place">The declared step the record is an instance of; null where it names none.</param>
    /// <param name="askedUnnamed">
    /// The question this step asked of open agents that the redirect it is owed names not, where one is still in play
    /// (<see cref="FlowRedirectRecord.AskedUnnamed"/>); null where none is, and for a reader that holds no questions.
    /// </param>
    /// <param name="askedWithdrawn">
    /// The question withdrawn that a redirect owed by this step names (<see cref="FlowRedirectRecord.AskedWithdrawn"/>);
    /// null where none does, and for a reader that holds no questions.
    /// </param>
    /// <param name="takingUp">
    /// Whether the reader takes the run up, which alone reads which attempt's report raised a triage (<see cref="ReportedIn"/>)
    /// and where a group's ending stands in the run's order (<see cref="EndedIn"/>).
    /// </param>
    /// <param name="holdsSteps">
    /// Whether the run records an instance in this one: only of a group that holds one does the take-up read where its ending
    /// stands, and 0.7.2 wrote none of a group that failed as it was drawn, its <c>when</c> unread.
    /// </param>
    internal string? OnlyOlderReleasesWrote(FlowScope.Placed? place, string? askedUnnamed = null, string? askedWithdrawn = null, bool takingUp = false, bool holdsSteps = false)
        => place is null ? null
            : IsRecoveryVisit(place) && Thread is null ? "a visit of its recovery whose record keeps no thread"
            : IsRecoveryVisit(place) && State == nameof(FlowInstanceState.Done) && Reruns is null
                ? "a visit of its recovery that ended done whose record keeps no list of what it sent the run back to"
            : place.Step.On is not null && RaisedBy is not null && RaisedByAttempt is null ? "a handler's visit whose record names no attempt of what raised it"
            : place.Step.On is not null && place.Step.IsGroup && RaisedBy is not null && State == nameof(FlowInstanceState.NotStarted)
                ? "a handler's visit that is a group whose record says it never started"
            : askedWithdrawn is not null ? $"a step whose owed redirect names the question '{askedWithdrawn}', which was withdrawn"
            : askedUnnamed is not null && !place.IsRecovery ? $"a step whose owed redirect names not the question '{askedUnnamed}' it asked of the agents that redirect would leave open"
            : takingUp && Issue is not null && ReportedIn is null ? "a triage whose record names no attempt of the step that reported its issue"
            : takingUp && holdsSteps && State is nameof(FlowInstanceState.Failed) or nameof(FlowInstanceState.Stopped) && EndedIn is null
                ? "a group that ended whose record keeps no place of its ending in the run's order"
            : null;

    /// <summary>
    /// Whether this is the record of a visit of the recovery: its place is a recovery's own and it names what raised it
    /// (<see cref="FlowScope.Placed.IsRecoveryVisit"/>) - never what the record says of its own kind (<see cref="Group"/>).
    /// The one test of it every reader of a run's records asks of a record, as the engine asks it of an instance.
    /// </summary>
    /// <param name="place">The declared step the record is an instance of; null where it names none, which is no visit of the recovery.</param>
    internal bool IsRecoveryVisit(FlowScope.Placed? place) => place?.IsRecoveryVisit(RaisedBy is not null) == true;

    /// <summary>Which record does not stand in its run's definition, and why, whichever of the run's files holds it: what a refusal of it and a report's note say.</summary>
    /// <param name="path">The file that holds the record.</param>
    /// <param name="instance">The instance, as a person reads it.</param>
    /// <param name="why">Why it does not, as <see cref="PlaceProblem"/> says it.</param>
    internal static string MisplacedIn(string path, string instance, string why) => $"'{path}', the record of '{instance}', {why}";

    /// <summary>The refusal of a record that does not stand in its run's definition (<see cref="PlaceProblem"/>).</summary>
    /// <param name="said">Which record, and why, as <see cref="MisplacedIn"/> says it.</param>
    internal static HarnessException Misplaced(string said)
        => new(HarnessExit.Refused, $"{said}. The run's records and its definition do not agree, and a record is never guessed at; nothing was changed.");

    /// <summary>
    /// What is wrong with this record as one of its run's (<see cref="Problem()"/>), then with where it says its instances
    /// stand among the run's (<paramref name="ids"/>), which only a reader that holds every record of the run can tell: what
    /// only an item's own record says - whose work items it carries on or may - said by one that is no item's, or naming one
    /// that is none; whose place it took said by an iteration's or an item's, or naming no earlier visit of it. Null when
    /// nothing is.
    /// </summary>
    /// <param name="ids">The run's instances, as its records hold them (<see cref="FlowInstanceTree.Of"/>).</param>
    public string? Problem(FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(ids);

        return Problem()
            ?? (!ids.Reads(Instance) ? $"'{Instance}' names no instance its run holds"
                : CarriesOn is not null && ids.ItemOrNone(Instance) != Instance ? "it says whose work item it carries on, and only an item's own record does"
                : CarriesOn is not null && (!ids.Reads(CarriesOn) || ids.ItemOrNone(CarriesOn) != CarriesOn) ? $"it carries on the work item of '{CarriesOn}', which is no item's instance"
                : MayCarryOn is not null && ids.ItemOrNone(Instance) != Instance ? "it says whose work items it may carry on, and only an item's own record does"
                : MayCarryOn?.FirstOrDefault(may => !ids.Reads(may) || ids.ItemOrNone(may) != may) is { } none ? $"it may carry on the work item of '{none}', which is no item's instance"
                : Keeping is not null && FlowAffectedTestsFile.ItemProblem(Keeping, ids) is { } keeping ? $"the affected tests it keeps: {keeping}"
                : InPlaceOf is not null && ids.LoopOf(Instance) is not null ? "it says whose place it took, and only a group's visit does"
                : InPlaceOf is not null && InPlaceOf != Instance && (!ids.Reads(InPlaceOf) || !ids.IsLaterVisit(Instance, InPlaceOf)) ? $"it took the place of '{InPlaceOf}', which is no earlier visit of it"
                : null);
    }

    /// <summary>
    /// What is wrong with <paramref name="steps"/> as a write of the run that is not a step's own record puts them - its state
    /// written whole (<see cref="FlowFile.StepsProblem"/>), a line of its log of steps (<see cref="FlowStepsLine.Problem(FlowInstanceTree)"/>):
    /// one says the question its attempt asks (<see cref="Asking"/>), or the affected tests it keeps that the run's record of
    /// them lacks (<see cref="Keeping"/>), which only the step's own record says. The one owner of
    /// that rule, so each refuses it before anything is written; null where none says one. One look at each step.
    /// </summary>
    /// <param name="steps">The steps the write puts.</param>
    internal static string? AskingAmong(IReadOnlyCollection<FlowStepRecord> steps)
        => Work.Each(steps).FirstOrDefault(step => step.Asking is not null) is { } asking
            ? $"its steps hold '{asking.Instance}' saying the question its attempt asks, which only the step's own record says"
            : Work.Each(steps).FirstOrDefault(step => step.Keeping is not null) is { } keeping
                ? $"its steps hold '{keeping.Instance}' saying the affected tests it keeps, which only the step's own record says"
                : null;
}

/// <summary>
/// What failed a group's visit by itself (<see cref="FlowStepRecord.Failing"/>): the code and the words the visit ends
/// failed with once what is at work in it has ended.
/// </summary>
/// <param name="Exit">The code it ends with.</param>
/// <param name="Error">Why, in the words it ends with; null where the code alone says it.</param>
public sealed record FlowGroupFailing(int Exit, string? Error);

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

    /// <summary>The iterations <see cref="AddedBy"/> names that a later update has taken back: granted before the count began, and granted no more. One look at each id it names and each update.</summary>
    private int TakenBackOf(IEnumerable<FlowUpdateEntry> updates)
    {
        if (AddedBy is not { Count: > 0 } named)
        {
            return 0;
        }

        var added = Work.Each(named).ToHashSet(StringComparer.Ordinal);

        return Work.Each(updates).Count(update => update.AddedWithdrawnBy is not null && added.Contains(update.Id));
    }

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
/// counts it: a step's failure, by the scope it stands in and its place in the definition; or an issue, by the scope its
/// triage stands in and the issue's own words, its title and where it is, whichever step reported it and whatever visit
/// of it this is. Decided as the visit is made, from the visits made before it, and kept in its own record
/// (<see cref="FlowStepRecord.Thread"/>), so every session reads the thread the session that made it chose, whatever a
/// duplicate or a join that ended since says of the issues an earlier visit fixed.
/// </summary>
/// <param name="Scope">The id of the scope the failed step or the triage stands in; empty at the flow's root.</param>
/// <param name="Step">A failure's in a record a release up to 0.7.2 wrote: the failed step's dotted path, which names it in place of <see cref="Place"/>; null for every other.</param>
/// <param name="Title">An issue's: its title, as its triage holds it; null for a failure's.</param>
/// <param name="Where">An issue's: where it is, as its triage holds it; null for a failure's.</param>
public sealed record FlowRecoveryThread(string Scope, string? Step = null, string? Title = null, string? Where = null)
{
    /// <summary>A failure's: the number of the failed step in the run's definition (<see cref="FlowScope.Tree.All"/>); null for an issue's, and in a record a release up to 0.7.2 wrote.</summary>
    public int? Place { get; init; }

    /// <summary>The thread of the failure of <paramref name="step"/> in the scope <paramref name="scope"/>.</summary>
    /// <param name="scope">The scope's id.</param>
    /// <param name="step">The declared step that failed.</param>
    public static FlowRecoveryThread OfFailure(string scope, FlowScope.Placed step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return new(scope) { Place = step.Index };
    }

    /// <summary>
    /// The thread of <paramref name="issue"/>, by its own words as the one reading of an issue's identity has them
    /// (<see cref="FlowPreExistingReport.Key"/>), taken in the scope <paramref name="scope"/>.
    /// </summary>
    /// <param name="scope">The scope's id.</param>
    /// <param name="issue">The issue, as its triage holds it.</param>
    public static FlowRecoveryThread OfIssue(string scope, FlowPreExistingReport issue)
    {
        ArgumentNullException.ThrowIfNull(issue);

        var (title, where) = issue.Key();
        return new(scope, Title: title, Where: where);
    }

    /// <summary>
    /// An issue by its title and where it is, as one text: a NUL before each, which no step's path nor its number holds,
    /// so it never names a step. The one spelling of an issue as a text a thread takes (<see cref="Taken"/>).
    /// </summary>
    /// <param name="title">The issue's title.</param>
    /// <param name="where">Where it is.</param>
    private static string IssueText(string title, string where) => $"\0{title}\0{where}";

    /// <summary>
    /// What the thread takes, as one text: the step's number for a failure, the issue's words for an issue (<see cref="IssueText"/>).
    /// Only compared with another's of the same run, never shown nor recorded: <see cref="Name"/> is what names the thread.
    /// </summary>
    public string Taken() => Place is { } place ? place.ToString(CultureInfo.InvariantCulture) : Step ?? IssueText(Title ?? string.Empty, Where ?? string.Empty);

    /// <summary>
    /// The thread's name among its run's: the digest of the scope it stands in and what it takes (<see cref="Taken"/>) - what
    /// the claim of a diagnostician's agent, which the run's records say (<see cref="FlowStepOwnTree"/>), and the work a check
    /// within a visit checks (<see cref="FlowCheck.Work"/>) name it by. The same in every session, for the visit's record keeps
    /// what it is made of; one length whatever the scope's depth and the issue's words, and never a step's key within a text,
    /// which names a step in a record only where it is the whole value.
    /// </summary>
    public string Name() => FileContentHash.OfText($"{Scope}\0{Taken()}");

    /// <summary>
    /// This thread as the engine holds one: a failure's that names its step by its path, as a release up to 0.7.2 wrote it,
    /// names it by its place, so the two compare as the one thread they are. Null where the step it names is none of the
    /// definition's.
    /// </summary>
    /// <param name="tree">The definition's placed steps.</param>
    /// <param name="why">Why it names no step of the definition, after the words that say whose record it is; null where it names one, or an issue.</param>
    public FlowRecoveryThread? PlacedIn(FlowScope.Tree tree, out string? why)
    {
        ArgumentNullException.ThrowIfNull(tree);

        if (Step is not null)
        {
            return tree.PlaceOf(Step, null, out why) is { } placed ? OfFailure(Scope, placed) : null;
        }

        why = null;
        return Place is { } failed && tree.PlaceAt(failed, out why) is null ? null : this;
    }

    /// <summary>What is wrong with this record; null when nothing is: it names a failure's step, or an issue's title and where it is, and never both.</summary>
    public string? Problem()
        => (Step is not null || Place is not null) && (Title is not null || Where is not null) ? "it names both a step and an issue"
            : Step is not null && Place is not null ? "it names its step twice, by its path and by its place"
            : Place is not null ? FlowScope.PlaceProblem(Place)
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
/// was answered accept: the loop ends with its leftover said) or <c>asks</c> (the loop stands on its bound's question, or,
/// where that question was withdrawn for a plan update, on the step deciding anew).
/// </param>
public sealed record FlowLoopDecision(string At, string To)
{
    /// <summary>The rest of the iteration runs, and its end makes the next iteration with no second reading.</summary>
    public const string GoesOn = "goesOn";

    /// <summary>The until read true: the loop ends where it decided.</summary>
    public const string Ends = "ends";

    /// <summary>The loop ends where it decided with its until still false, its leftover said.</summary>
    public const string EndsLeaving = "endsLeaving";

    /// <summary>
    /// The loop stands on its bound's question, which says what follows - or, where that question was withdrawn for a plan
    /// update, on its deciding step deciding anew, the question asked again where it does not.
    /// </summary>
    public const string Asks = "asks";

    /// <summary>Every decision a record may hold, in the order the engine reads them.</summary>
    public static readonly IReadOnlyList<string> Outcomes = [GoesOn, Ends, EndsLeaving, Asks];

    /// <summary>Whether the decision ends the loop where it was read.</summary>
    [JsonIgnore]
    public bool EndsTheLoop => To is Ends or EndsLeaving;

    /// <summary>What is wrong with the decision; null when nothing is.</summary>
    public string? Problem()
        => !FlowInstanceId.IsId(At) ? $"'{At}' is not an instance id"
            : !Outcomes.Contains(To, StringComparer.Ordinal) ? $"'{To}' is none of {string.Join(", ", Outcomes)}"
            : null;
}

/// <summary>
/// One telling of a step by a plan update or a note (<see cref="FlowNote"/>), as its own record holds it: which, when it was told, and the way it
/// reached it - <c>a message</c> into the conversation it was in, <c>the answer</c> it was given with, or <c>a
/// prompt</c> of an attempt that began after.
/// </summary>
/// <param name="Update">The update's id, or the note's.</param>
/// <param name="At">When the step was told.</param>
/// <param name="How">The way it reached it.</param>
public sealed record FlowStepTold(
    string Update,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    string How)
{
    /// <summary>The line of the step's log of tellings that adds this telling after those before (<see cref="FlowStepToldLine"/>).</summary>
    public FlowStepToldLine Line() => new(Update, At, How) { Attempt = Attempt };

    /// <summary>The attempt whose conversation a note was posted into, which a resume looks at where a crash cut it off; null for an update's telling.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Attempt { get; init; }

    /// <summary>How a message into the conversation the step was in is said.</summary>
    public const string ByMessage = "a message";

    /// <summary>How a telling given with the answer the step waited on is said.</summary>
    public const string WithTheAnswer = "the answer";

    /// <summary>How a telling read in the prompt of an attempt that began after is said.</summary>
    public const string InAPrompt = "a prompt";
}

/// <summary>
/// One line of a step's own log of its tellings by plan updates (<see cref="OrchestratorLayout.StepToldFileName"/>): a
/// telling of <paramref name="Update"/> added after those before, that reached the step by <paramref name="How"/>, or -
/// where <paramref name="Was"/> names a way - the first telling of it that stands and reached the step that way taken out
/// at <paramref name="At"/>, <paramref name="How"/> null. A line is one or the other, never both: no line changes a
/// telling into another. Written once, as the telling is made or taken out; read by <see cref="FlowStepTellings.Fold"/>,
/// the one reader of what the lines come to.
/// </summary>
/// <param name="Update">The update's id, or the note's.</param>
/// <param name="At">When the step was told, or the telling taken out.</param>
/// <param name="How">The way it reached it (<see cref="FlowStepTold"/>); null for a telling taken out.</param>
/// <param name="Was">The way the telling taken out had reached it; null for a telling added.</param>
public sealed record FlowStepToldLine(
    string Update,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    string? How,
    string? Was = null)
{
    /// <summary>The attempt a note was posted to (<see cref="FlowStepTold.Attempt"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Attempt { get; init; }

    /// <summary>What is wrong with the line, said of it; null where nothing is.</summary>
    public string? Problem()
        => !FlowUpdateIds.IsId(Update) && !FlowNote.IsId(Update) ? $"'{Update}' is not an update's id, nor a note's"
            : How is not null && string.IsNullOrWhiteSpace(How) ? "it names no way the telling reached the step"
            : How is null && Was is null ? "it adds a telling that reached the step no way"
            : Was is not null && string.IsNullOrWhiteSpace(Was) ? "it takes out a telling that reached the step no way"
            : How is not null && Was is not null ? "it both adds a telling and takes one out"
            : null;
}

/// <summary>How much of a step's log of tellings its record holds: how many lines, and the byte the last of them ends at.</summary>
/// <param name="Lines">How many lines the log holds up to <paramref name="Bytes"/>.</param>
/// <param name="Bytes">The byte the last line the record holds ends at; lines after it are none of the record's.</param>
public sealed record FlowStepToldKept(int Lines, long Bytes)
{
    /// <summary>What is wrong with it, said of it: a count or a byte below 1, which no log of a step told anything holds; null where nothing is.</summary>
    public string? Problem()
        => Lines < 1 || Bytes < 1
            ? string.Create(CultureInfo.InvariantCulture, $"it names {Lines} line(s) ending at byte {Bytes}, and a step told anything holds one at least")
            : null;
}

/// <summary>The handoff a step's record names: who wrote it and why, for the file is its own record beside the step's.</summary>
/// <param name="By">Who wrote it: <c>agent</c> or <c>engine</c>.</param>
/// <param name="Why">Why the engine wrote it, where it did; null where the agent answered.</param>
public sealed record FlowHandoffRecord(string By, string? Why = null)
{
    /// <summary>
    /// How a handoff the engine wrote begins, its first line saying so: the one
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

/// <summary>
/// A redirect the run owes and has not made yet, as a line of the run's step log says it (<see cref="FlowRedirectsTurn"/>) -
/// and as <c>flow.json</c> holds it in a state of <see cref="FlowState.WholeSchema"/>: written before the first reset, made
/// once, and never changed but in the question it asks.
/// </summary>
/// <param name="Handler">The handler that named it, by its instance id.</param>
/// <param name="Target">The step the run goes to, by its name.</param>
/// <param name="Steps">
/// What the redirect resets, in the order it was computed: each by the id of its first visit, drawn or not and whichever visit
/// stands there now, so what a redirect names is fixed as it is decided and never said again. One a release up to 0.7.2 wrote
/// names each by the visit that stood there then: either says the step of which scope.
/// </param>
/// <param name="Question">The question it asks before it goes, where it would leave an agent open and none answered yet; null otherwise.</param>
/// <param name="SentBack">
/// The step a visit of the recovery sends back with it, by its instance id - what it put right runs again - which it
/// resets nothing for where an earlier redirect has left that step by the time it is made, for the step runs again by that
/// one; null for every other redirect, and for one a record a release up to 0.7.2 wrote, which named none and is made as
/// it was decided.
/// </param>
public sealed record FlowRedirectRecord(string Handler, string Target, IReadOnlyList<string> Steps, string? Question = null, string? SentBack = null) : IRecordEntry
{
    /// <summary>
    /// The number the run decided it by, from 1, one past the greatest of those it owed: which redirect a line of the run's
    /// step log speaks of. Null in one a release up to 0.7.2 wrote, which is numbered by its place as it is read
    /// (<see cref="Held"/>).
    /// </summary>
    public long? N { get; init; }

    /// <summary>
    /// In a run this build began, whose instances are keys, the link of each step it resets, in the order of
    /// <see cref="Steps"/>: a step it resets may not be drawn, and no step record then says which step of which scope its key
    /// names (<see cref="FlowInstanceTree.Of"/>). Null in a run an earlier release began, whose ids are their spellings.
    /// </summary>
    public IReadOnlyList<FlowInstanceLink>? Links { get; init; }

    /// <inheritdoc/>
    string IRecordEntry.Id => IdOf(N ?? 0);

    /// <inheritdoc/>
    bool IRecordEntry.IsWrittenAs(IRecordEntry other)
        => other is FlowRedirectRecord redirect && string.Equals(Question, redirect.Question, StringComparison.Ordinal) && SaysTheSameAs(redirect);

    /// <summary>Whether <paramref name="other"/> is this redirect in all but the question it asks, which is all that ever changes of one.</summary>
    /// <param name="other">Another record.</param>
    internal bool SaysTheSameAs(FlowRedirectRecord other)
        => (N, Handler, Target, SentBack) == (other.N, other.Handler, other.Target, other.SentBack)
            && (ReferenceEquals(Steps, other.Steps) || Work.Each(Steps).SequenceEqual(other.Steps, StringComparer.Ordinal))
            && (ReferenceEquals(Links, other.Links) || Work.Each(Links ?? []).SequenceEqual(other.Links ?? []));

    /// <summary>The id the redirect of number <paramref name="n"/> is held by among those a run owes.</summary>
    internal static string IdOf(long n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// <paramref name="redirects"/> as they are held, each by its number, in the order they were decided: one that says none, as
    /// a release up to 0.7.2 wrote it, is numbered one past the one before it.
    /// </summary>
    /// <param name="redirects">The redirects a run owes, in the order decided; null for none.</param>
    internal static RecordEntries<FlowRedirectRecord> Held(IReadOnlyList<FlowRedirectRecord>? redirects)
    {
        if (redirects is RecordEntries<FlowRedirectRecord> held)
        {
            return held;
        }

        var last = 0L;
        return RecordEntries<FlowRedirectRecord>.Over(Work.Each(redirects ?? []).Select(redirect =>
        {
            last = redirect.N ?? last + 1;
            return redirect.N is null ? redirect with { N = last } : redirect;
        }));
    }

    /// <summary>
    /// For each step one of <paramref name="redirects"/> is owed by that names a question withdrawn, by the step's id: that
    /// question. A redirect and its question are one fact, and from 0.7.0 on the run's records lose the redirect before its
    /// question is withdrawn, wherever it is dropped; the pair is what an older release left, which withdrew the question
    /// first (<see cref="FlowStepRecord.OnlyOlderReleasesWrote"/>). Read in one walk of each, linear in them.
    /// </summary>
    /// <param name="redirects">The redirects the run owes.</param>
    /// <param name="questions">The run's questions.</param>
    internal static IReadOnlyDictionary<string, string> AskedWithdrawn(IReadOnlyList<FlowRedirectRecord> redirects, IReadOnlyList<FlowQuestionEntry> questions)
    {
        ArgumentNullException.ThrowIfNull(redirects);
        ArgumentNullException.ThrowIfNull(questions);

        var asked = new Dictionary<string, string>(StringComparer.Ordinal);

        if (redirects.Count == 0)
        {
            return asked;
        }

        var withdrawn = Work.Each(questions).Where(question => question.State == "withdrawn").Select(question => question.Id).ToHashSet(StringComparer.Ordinal);

        foreach (var owed in Work.Each(redirects))
        {
            if (owed.Question is { } question && withdrawn.Contains(question))
            {
                asked[owed.Handler] = question;
            }
        }

        return asked;
    }

    /// <summary>
    /// For each step one of <paramref name="redirects"/> is owed by that names no question, by the step's id: the newest
    /// question of open agents that step asked which no owed redirect names and which is still in play - open, or answered
    /// with a <c>no</c> a record of <paramref name="steps"/> still waits on, which a resume carries out at its start. One
    /// answered <c>yes</c> is no such shape: that answer is carried out by the redirect asking no more, which the state
    /// says though the record of the step that asked could not be written after it. The pair is what a release older than 0.7.0 left where its process ended between a redirect's first ask, written alone,
    /// and the write after that named it; from 0.7.0 on the redirect names its question in the question's own write
    /// (<see cref="FlowStepRecord.OnlyOlderReleasesWrote"/> reads which step is in such a shape). Read in one walk of each of
    /// the three, linear in them.
    /// </summary>
    /// <param name="redirects">The redirects the run owes.</param>
    /// <param name="questions">The run's questions, in the order raised.</param>
    /// <param name="steps">The run's records.</param>
    internal static IReadOnlyDictionary<string, string> AskedUnnamed(IReadOnlyList<FlowRedirectRecord> redirects, IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowStepRecord> steps)
    {
        ArgumentNullException.ThrowIfNull(redirects);
        ArgumentNullException.ThrowIfNull(questions);
        ArgumentNullException.ThrowIfNull(steps);

        var named = new HashSet<string>(StringComparer.Ordinal);
        var namingNone = new HashSet<string>(StringComparer.Ordinal);

        foreach (var owed in Work.Each(redirects))
        {
            _ = owed.Question is { } question ? named.Add(question) : namingNone.Add(owed.Handler);
        }

        var asked = new Dictionary<string, string>(StringComparer.Ordinal);

        if (namingNone.Count == 0)
        {
            return asked;
        }

        var waitedOn = Work.Each(steps).Select(step => step.Question).OfType<string>().ToHashSet(StringComparer.Ordinal);

        foreach (var question in Work.Each(questions))
        {
            if (question is { Kind: "openAgents", RaisedBy.Step: { } step }
                && namingNone.Contains(step)
                && !named.Contains(question.Id)
                && (question.State == "open" || (question.State == "answered" && question.Answers is [.., { Answer: FlowQuestions.No }] && waitedOn.Contains(question.Id))))
            {
                asked[step] = question.Id;
            }
        }

        return asked;
    }

    /// <summary>
    /// What is wrong with this record as one of its run's (<see cref="Problem()"/>), then with the instances it names, which
    /// only a reader that holds every record of the run can tell: each is one the run's records hold - a step it resets
    /// by this record's own link of it (<see cref="Links"/>) - for a resume makes the redirect from what they name. Null
    /// when nothing is.
    /// </summary>
    /// <param name="ids">The run's instances, as its records hold them (<see cref="FlowInstanceTree.Of"/>).</param>
    public string? Problem(FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(ids);

        return Problem()
            ?? (!ids.Reads(Handler) ? $"its handler '{Handler}' names no instance its run holds"
                : Steps.FirstOrDefault(id => !ids.Reads(id)) is { } reset ? $"it resets '{reset}', which names no instance its run holds"
                : SentBack is not null && !ids.Reads(SentBack) ? $"it sends back '{SentBack}', which names no instance its run holds"
                : null);
    }

    /// <summary>What is wrong with this record; null when nothing is.</summary>
    public string? Problem()
        => !FlowInstanceId.IsId(Handler) ? $"'{Handler}' is not an instance id"
            : string.IsNullOrWhiteSpace(Target) ? "it names no step to go to"
            : N < 1 ? string.Create(CultureInfo.InvariantCulture, $"it is numbered {N}, and the first is 1")
            : Steps.Any(id => !FlowInstanceId.IsId(id)) ? "it resets an instance its id does not name"
            : Question is not null && !FlowQuestionIds.IsWellFormed(Question) ? $"'{Question}' is not a question's id"
            : SentBack is not null && !FlowInstanceId.IsId(SentBack) ? $"'{SentBack}', the step it sends back, is not an instance id"
            : Links?.Select(link => (link.Instance, Wrong: FlowInstanceLink.Problem(link.Instance, link.Parent, link.Mark))).FirstOrDefault(link => link.Wrong is not null) is { Wrong: { } wrong } damaged ? $"its link of '{damaged.Instance}': {wrong}"
            : null;
}

/// <summary>
/// A run's few facts, as <c>flow.json</c> holds them: what the run is, how it stands, what it spent, what is asked of its
/// engine, and how far its step log goes (<see cref="Log"/>) - everything of its state but its inputs, its steps, the redirects
/// it owes and what starts next, which <see cref="FlowFile"/> adds. Read alone (<see cref="OrchestrationStore.ReadFlowState"/>) by what names no
/// step of the run - its claim, a pause and a stop, what is taken back of one, and the look whether it is unfinished - and by
/// every write of the session's records, which says the steps that changed in a line of their log; changed alone
/// (<see cref="OrchestrationStore.Rewrite"/>) by whatever changes no step.
/// </summary>
/// <param name="Schema">The file's schema: <see cref="CurrentSchema"/>, or <see cref="WholeSchema"/> in a run an earlier release wrote last.</param>
/// <param name="Run">The run's name.</param>
/// <param name="Definition">The definition's name.</param>
/// <param name="DefinitionDigest">The SHA-256 of the definition as it ran, frozen in <c>definition.json</c>.</param>
/// <param name="Status">How the run stands: one of <see cref="FlowRunStatus"/>'s names, exactly.</param>
/// <param name="Spent">What the run's reasoning has spent against its budget: usd, tokens and minutes, and why the dollars are not known past usd where a part's cost could not be counted.</param>
/// <param name="BudgetGranted">How many times the budget was answered <c>more</c>.</param>
/// <param name="StartedAt">When the run began: what a resume carries on with, for <c>workflow.json</c> is written for a person and never read by one.</param>
/// <param name="StartCommit">The commit the run started from; null where it started beside the tree's history.</param>
/// <param name="Branch">The branch the run started on.</param>
/// <param name="Pause">The safe pause the run is under or was ended by: cause, all, at, completedAt; null where none.</param>
/// <param name="Hold">
/// The plan update the run is held for, and when it was taken; null where none is under way, and where the step that plans
/// the one that is is still to be raised. While it holds, nothing is started outside what it covers: the scope the update is
/// planned in, and every other iteration of the loop that scope is one of.
/// </param>
/// <param name="InputCopies">
/// True where the run keeps a copy of each file its own inputs of the kind <c>file</c> named, made as it was created -
/// every run this build makes - which its steps read for those inputs in every session (<see cref="FlowInputs.AsRead"/>);
/// one left out by a run given such a file is one only a release older than 0.7.2 wrote, whose take-up is refused
/// (<see cref="FlowInputs.OnlyOlderReleasesWrote"/>).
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
/// ended before its own writes said what its engine did (<see cref="FlowRunOwner.Release"/>). A reader of a live engine's run takes nothing else this file says of what its engine is doing for that engine's
/// while it is true - a stop the session before it ended with, the pause it was left under, which stays the run's record
/// of where it stood - and names the start's own step for a question owing its recommendation: the start seeks it and
/// takes an answer then (<see cref="OrchestratorService.EngineOf(OrchestrationStore, FlowRunOwner, OrchestratorLayout)"/>,
/// <see cref="FlowAnswerRules.NextStepOf"/>). Like <see cref="StoppingSince"/>, it is read only beside an owner found live
/// before this file was read and still the same after: one a crash left says nothing of a run no engine holds.
/// </param>
/// <param name="Handed">
/// The pause or the stop a claim of the run took from <c>stop.json</c> for the session it began, or the session's engine's
/// poll took while it ran, and the owner it was handed to (<see cref="FlowHanded"/>) - one that stands, which no engine has
/// acted on: written by the claim with <see cref="Starting"/>, or by the poll, before <c>stop.json</c> is removed, and by
/// every write the session makes until its engine acts on it - marked as stood on while a start stands on it
/// (<see cref="FlowHanded.StoodOn"/>), and taken out by the write that ends that start, or by the one after it that says the
/// stop applied or the pause begun (<see cref="FlowRequestsHeld.WentOn"/>), the copy
/// <c>stop.json</c> may still hold of it then kept apart (<see cref="Acted"/>); standing as it stood where that start never
/// went on (<see cref="IFlowRecords.Unstand"/>); closed where the run ends done
/// (<see cref="Closed"/>); taken back by <c>stop-orchestrator --now</c> with the engine it ends (<see cref="TakenBack"/>);
/// and kept by the session's release, so one a session left, by any end, is taken up by the run's
/// next claim. Read beside whether its owner stands: handed to a live session, which acts on it, or left by one that ended.
/// Left out where none is handed.
/// </param>
/// <param name="Closed">
/// The pauses and the stops asked after the run's last step - handed on, or in <c>stop.json</c> - that its done end closed,
/// for there was nothing left to pause or stop (<see cref="FlowStopAsked.Closed"/>), joined, each by its identity
/// (<see cref="Closing"/>): taken out and written here by the done end and the session's last poll, and by every reader that
/// takes one out of <c>stop.json</c> over the done run - the run's next claim, the asker's take-back,
/// <c>stop-orchestrator --now</c> - and carried by every session of the run after it, the run's history of them beside
/// whatever status a later session writes (a session over the done run closes what it takes too, never pausing or stopping
/// the run by a request, <see cref="IFlowRecords.Hand"/>), which only grows: every write of the state joins what the state
/// on disk held of it, read in the run's own section (<see cref="With"/>, <see cref="Over"/>), so one another command closed
/// while a session runs is never written out by the session's next write; so the asker's wait, a later claim, and
/// every pause, stop or answer refused over the done run that says what is asked of it - no engine to ask, what is asked
/// there unread, nothing to answer (<c>FlowService.NothingAsked</c>) - say what became of it. The run's state is the one
/// record of what became of a request - taken, handed on, acted on, closed or taken back by <c>stop-orchestrator --now</c>:
/// no event of the run's log records one. Left
/// out where none was.
/// </param>
/// <param name="Acted">
/// The copy <c>stop.json</c> may still hold of requests no engine is asked any more - acted on, or closed by the done end
/// (<see cref="FlowActed"/>) - whatever the file holds within it asking nothing (<see cref="AsksNothing"/>). Left out where the
/// file is known to hold none.
/// </param>
/// <param name="TakenBack">
/// The pauses and the stops <c>stop-orchestrator --now</c> took back with the engine it ended - asked in <c>stop.json</c>, or
/// handed on to the ended engine's session, which never acted on them - joined, each by its identity
/// (<see cref="FlowRequestsHeld.TakingBack"/>): the record of what became of them, carried by every session of the run after
/// it and only growing, as <see cref="Closed"/> does, so a person whose wait for one sees its engine gone is told it was
/// taken back by <c>--now</c>, never that an engine took it (<see cref="FlowAskedFate.EndedNow"/>). Left out where none was. Where the run holds no state yet, <c>--now</c>
/// takes nothing back, for nothing could record it here: the request stays in <c>stop.json</c>, each asker's wait on it
/// taking its own part back (<see cref="FlowStopAsked.Unrecorded"/>).
/// </param>
/// <param name="Log">
/// The log the run's inputs and steps are in, and how much of it is the run's (<see cref="FlowStepsAt"/>): what makes a change
/// of them the run's, for the log's line is on the disk before this names its end. Null in a state of
/// <see cref="WholeSchema"/>, which holds them itself, and in one a session or a reader holds in memory that is not written yet.
/// </param>
public record FlowState(
    int Schema,
    string Run,
    string Definition,
    string DefinitionDigest,
    string Status,
    FlowBudgetRecord Spent,
    int BudgetGranted,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset StartedAt,
    string? StartCommit = null,
    string? Branch = null,
    FlowPauseRecord? Pause = null,
    FlowHoldRecord? Hold = null,
    bool? InputCopies = null,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset? StoppingSince = null,
    bool? Starting = null,
    FlowHanded? Handed = null,
    FlowStopFile? Closed = null,
    FlowActed? Acted = null,
    FlowStopFile? TakenBack = null,
    FlowStepsAt? Log = null)
{
    /// <summary>The schema this build writes: the facts alone, and the log that holds the run's inputs and steps (<see cref="Log"/>).</summary>
    public const int CurrentSchema = 2;

    /// <summary>
    /// The file a run's steps stand in, for what names it to a person, as the run's facts say it - never which files are there,
    /// for a resume of a run an earlier release wrote last makes the log before the facts name it, and one cut off between the
    /// two leaves a log that holds no step of the run's: the one document that holds the whole state, where they name no log;
    /// the log otherwise, and where they are gone or do not read.
    /// </summary>
    /// <param name="layout">The run.</param>
    /// <param name="state">The run's facts; null where they are gone or do not read.</param>
    public static string StepsIn(OrchestratorLayout layout, FlowState? state)
    {
        ArgumentNullException.ThrowIfNull(layout);

        return state is { Log: null } ? layout.FlowFile : layout.StepsFile;
    }

    /// <summary>
    /// The schema a release up to 0.7.2 wrote: the whole state as one document (<see cref="FlowFile"/>), read for ever, and
    /// written over as it was read until a session takes the run up, which turns it (<see cref="OrchestrationStore.WriteFlowOver"/>).
    /// </summary>
    public const int WholeSchema = 1;

    /// <summary>
    /// What this state holds of the requests asked of the run's engine - handed on, acted on, closed, taken back by
    /// <c>stop-orchestrator --now</c> - and whether the run ended done, as the one owner of the rule over them holds it
    /// (<see cref="FlowRequestsHeld"/>), which this state's own members read: the one read of the run's status for it.
    /// </summary>
    [JsonIgnore]
    public FlowRequestsHeld Requests => new(Handed, Acted, Closed, TakenBack) { Done = Status == nameof(FlowRunStatus.Done) };

    /// <summary>
    /// This state holding <paramref name="requests"/> in the place of what it held of the requests asked of the run's engine
    /// - the request handed on and the copy of ones acted on as they say, and the run's history of them, which only grows,
    /// joined with what this state held of it (<see cref="FlowRequestsHeld.Over"/>): what the records of a session or a
    /// command hold is written over the state as it stands, never writing out of it a request another command closed or took
    /// back since. This state where nothing changes.
    /// </summary>
    /// <param name="requests">What the state is to hold of the requests.</param>
    public virtual FlowState With(FlowRequestsHeld requests)
    {
        ArgumentNullException.ThrowIfNull(requests);

        var written = requests.Over(Requests);
        return (written.Handed, written.Acted, written.Closed, written.TakenBack) == (Handed, Acted, Closed, TakenBack)
            ? this
            : this with { Handed = written.Handed, Acted = written.Acted, Closed = written.Closed, TakenBack = written.TakenBack };
    }

    /// <summary>
    /// This state, as a session's records hold it (<see cref="OrchestrationStore.WriteFlowChange"/>) or a resume's
    /// reconciliation made it (<see cref="OrchestrationStore.WriteFlowOver"/>), written over <paramref name="stood"/>, the state
    /// as it stands on disk - read in the run's own section, as every write of it is: the run's history of the requests asked
    /// of its engine joined with what <paramref name="stood"/> held of it (<see cref="With"/>), so a request another command closed or took back
    /// since the session last wrote the state is kept; everything else as this state says it. This state where the run held
    /// none, or nothing changes.
    /// </summary>
    /// <param name="stood">The state as it stands on disk; null where the run holds none.</param>
    public virtual FlowState Over(FlowState? stood) => stood is null ? this : With(Requests.Over(stood.Requests));

    /// <summary>
    /// What <paramref name="found"/>, read in <c>stop.json</c>, is to the run, by identity, as the one owner of the rule
    /// decides it from the records and whether the run ended done (<see cref="FlowRequestsHeld.Weigh"/>): the copy of
    /// requests closed, taken back, acted on or handed on - or asked anew, which over a run that ended done is closed by
    /// whoever takes it, for a done run is never paused or stopped by a request (<see cref="FlowAskedFate.Closed"/>). Null
    /// where the file holds nothing.
    /// </summary>
    /// <param name="found">What <c>stop.json</c> holds; null where nothing.</param>
    public FlowAskedFate? Weigh(FlowStopFile? found) => Requests.Weigh(found);

    /// <summary>
    /// Whether <paramref name="found"/>, what <c>stop.json</c> holds, asks nothing of any engine any more
    /// (<see cref="Weigh"/>, <see cref="FlowRequestsHeld.AsksNothing"/>): closed, or to be closed by whoever takes it over a run
    /// that ended done, taken back by <c>stop-orchestrator --now</c>, or the copy of requests the engine acted on that the
    /// file could not lose. A command's ask weighs what it finds by <see cref="Holds"/>, never by this: a copy the state holds
    /// is written over, anything else joined.
    /// </summary>
    /// <param name="found">What <c>stop.json</c> holds; null where nothing.</param>
    public bool AsksNothing(FlowStopFile? found) => FlowRequestsHeld.AsksNothing(Weigh(found));

    /// <summary>
    /// Whether <paramref name="found"/>, what <c>stop.json</c> holds, holds no request this state does not hold already, by
    /// identity (<see cref="FlowRequestsHeld.Holds"/>) - the copy of the request handed on, of requests acted on, of ones
    /// closed, or of ones <c>stop-orchestrator --now</c> took back: never joined with a request asked anew, nor taken a second time - the rule a command's ask weighs what it
    /// finds by (<c>OrchestrationStore.AskStopFile</c>).
    /// </summary>
    /// <param name="found">What <c>stop.json</c> holds; null where nothing.</param>
    public bool Holds(FlowStopFile? found) => Requests.Holds(found);

    /// <summary>This state with <paramref name="closed"/> closed (<see cref="FlowRequestsHeld.Closing"/>); the state as it is where nothing changes.</summary>
    /// <param name="closed">The request closed; null where none is.</param>
    public FlowState Closing(FlowStopFile? closed) => With(Requests.Closing(closed));

    /// <summary>This state once <c>stop.json</c> is known to hold <paramref name="found"/> (<see cref="FlowRequestsHeld.Seen"/>); the state as it is where nothing changes.</summary>
    /// <param name="found">What <c>stop.json</c> holds now; null where nothing.</param>
    public FlowState Seen(FlowStopFile? found) => With(Requests.Seen(found));

    /// <summary>What is wrong with these facts; null when nothing is.</summary>
    public virtual string? Problem()
        => new SchemaAlone(Schema).Problem(WholeSchema, CurrentSchema) is { } schema ? schema
            : Schema == WholeSchema && Log is not null ? "its schema is 1, whose state holds the run's steps itself, and it names a log of them"
            : Schema == CurrentSchema && Log is null ? "it names no log of the run's steps"
            : Log?.Problem() is { } log ? $"the log of the run's steps it names: {log}"
            : string.IsNullOrWhiteSpace(Run) ? "it names no run"
            : string.IsNullOrWhiteSpace(Definition) ? "it names no definition"
            : string.IsNullOrWhiteSpace(DefinitionDigest) ? "it names no digest of its definition"
            : !FlowRecordNames.Is<FlowRunStatus>(Status) ? $"'{Status}' is not a run status"
            : BudgetGranted < 0 ? "the budget was granted more a negative number of times"
            : Spent.ReserveMetAt is < 0 ? "its budget's reserve was met at a negative grant"
            : Spent.ReserveMetAt is { } met && met > BudgetGranted ? $"its budget's reserve was met at grant {met.ToString(CultureInfo.InvariantCulture)}, past the {BudgetGranted.ToString(CultureInfo.InvariantCulture)} it was granted"
            : Pause?.Problem() is { } pause ? $"its pause: {pause}"
            : Hold?.Problem() is { } hold ? $"its hold: {hold}"
            : Requests.Problem();
}

/// <summary>
/// The log a run's inputs and steps are in (<see cref="FlowStepsLog"/>), as the run's facts name it: how many of its bytes are
/// the run's. What stands after them - a line appended whose facts were never written, or half of one - is no part of the
/// run: no reader looks at it, and the next session cuts it.
/// </summary>
/// <param name="File">The log's file, in the run's directory: <c>steps.jsonl</c>.</param>
/// <param name="Through">How many bytes of it are the run's, which its last line ends at.</param>
public sealed record FlowStepsAt(string File, long Through)
{
    /// <summary>What is wrong with it; null when nothing is.</summary>
    public string? Problem()
        => File != OrchestratorLayout.StepsFileName ? $"it is '{File}', and this build reads '{OrchestratorLayout.StepsFileName}'"
            : Through < 1 ? $"it is said to end at byte {Through.ToString(CultureInfo.InvariantCulture)}, and its first line says the run's inputs"
            : null;
}

/// <summary>
/// The run's state whole: its facts (<see cref="FlowState"/>), the inputs it was started with, every step instance with its
/// state, and under <c>next</c> the steps that would start now, in the order they would start. Read so by a resume and the
/// session's end, by the commands that say the run's steps - <c>list-orchestrator</c>, the run's report, an ask and an analysis
/// of it, an amendment, and a pause's answer - and by the facts the run's advisor is told and the manifest of its output logs.
/// The runners of its own steps read none of it: what a step looks at of the others it is handed as the engine holds it
/// (<see cref="FlowStepRun.Held"/>). Whatever else reads the run reads its facts alone. On the disk the facts are <c>flow.json</c> and the rest is the log beside it, made one again as it is read
/// (<see cref="OrchestrationStore.ReadFlow"/>); a state of <see cref="FlowState.WholeSchema"/>, which an earlier release wrote,
/// is this as one document.
/// </summary>
/// <param name="Schema">As <see cref="FlowState.Schema"/>.</param>
/// <param name="Run">As <see cref="FlowState.Run"/>.</param>
/// <param name="Definition">As <see cref="FlowState.Definition"/>.</param>
/// <param name="DefinitionDigest">As <see cref="FlowState.DefinitionDigest"/>.</param>
/// <param name="Inputs">The values the run was started with, by input name.</param>
/// <param name="Status">As <see cref="FlowState.Status"/>.</param>
/// <param name="Spent">As <see cref="FlowState.Spent"/>.</param>
/// <param name="BudgetGranted">As <see cref="FlowState.BudgetGranted"/>.</param>
/// <param name="Steps">Every step instance, in the order the run made them.</param>
/// <param name="Next">
/// The steps that would start now, in the order they would start. Written nowhere: a fact of the steps
/// (<see cref="FlowAdmissionOrder.Next"/>), worked out as they are read; as it was written in a state of
/// <see cref="FlowState.WholeSchema"/>.
/// </param>
/// <param name="StartedAt">As <see cref="FlowState.StartedAt"/>.</param>
/// <param name="StartCommit">As <see cref="FlowState.StartCommit"/>.</param>
/// <param name="Branch">As <see cref="FlowState.Branch"/>.</param>
/// <param name="Pause">As <see cref="FlowState.Pause"/>.</param>
/// <param name="Redirects">
/// Every redirect the run owes and has not made yet, in the order they were decided - each made in its turn - each
/// written before its first reset; null where none is owed.
/// </param>
/// <param name="Hold">As <see cref="FlowState.Hold"/>.</param>
/// <param name="InputCopies">As <see cref="FlowState.InputCopies"/>.</param>
/// <param name="StoppingSince">As <see cref="FlowState.StoppingSince"/>.</param>
/// <param name="Starting">As <see cref="FlowState.Starting"/>.</param>
/// <param name="Handed">As <see cref="FlowState.Handed"/>.</param>
/// <param name="Closed">As <see cref="FlowState.Closed"/>.</param>
/// <param name="Acted">As <see cref="FlowState.Acted"/>.</param>
/// <param name="TakenBack">As <see cref="FlowState.TakenBack"/>.</param>
/// <param name="Log">As <see cref="FlowState.Log"/>.</param>
public sealed record FlowFile(
    int Schema,
    string Run,
    string Definition,
    string DefinitionDigest,
    [property: JsonPropertyOrder(1)] IReadOnlyDictionary<string, string> Inputs,
    string Status,
    FlowBudgetRecord Spent,
    int BudgetGranted,
    [property: JsonPropertyOrder(1)] IReadOnlyList<FlowStepRecord> Steps,
    [property: JsonPropertyOrder(1)] IReadOnlyList<string> Next,
    DateTimeOffset StartedAt,
    string? StartCommit = null,
    string? Branch = null,
    FlowPauseRecord? Pause = null,
    IReadOnlyList<FlowRedirectRecord>? Redirects = null,
    FlowHoldRecord? Hold = null,
    bool? InputCopies = null,
    DateTimeOffset? StoppingSince = null,
    bool? Starting = null,
    FlowHanded? Handed = null,
    FlowStopFile? Closed = null,
    FlowActed? Acted = null,
    FlowStopFile? TakenBack = null,
    FlowStepsAt? Log = null)
    : FlowState(Schema, Run, Definition, DefinitionDigest, Status, Spent, BudgetGranted, StartedAt, StartCommit, Branch, Pause, Hold, InputCopies, StoppingSince, Starting, Handed, Closed, Acted, TakenBack, Log)
{
    /// <summary>
    /// Where the values its records carry on came from, by the numbers they name them by (<see cref="FlowOrigin"/>), as the
    /// run's step log says them - those no record names any more among them: what a line of the log is made of, never a member
    /// of the document an earlier release wrote.
    /// </summary>
    internal IReadOnlyDictionary<long, FlowOriginKept> Origins { get; init; } = System.Collections.Immutable.ImmutableDictionary<long, FlowOriginKept>.Empty;

    /// <summary>The run's state whole, of its facts and what its steps' log holds.</summary>
    /// <param name="facts">The facts.</param>
    /// <param name="inputs">The values the run was started with, by input name.</param>
    /// <param name="steps">Every step instance, in the order the run made them.</param>
    /// <param name="next">The steps that would start now, in the order they would start.</param>
    /// <param name="redirects">The redirects the run owes, in the order decided; null or empty where it owes none.</param>
    public static FlowFile Of(FlowState facts, IReadOnlyDictionary<string, string> inputs, IReadOnlyList<FlowStepRecord> steps, IReadOnlyList<string> next, IReadOnlyList<FlowRedirectRecord>? redirects)
    {
        ArgumentNullException.ThrowIfNull(facts);

        return new FlowFile(
            facts.Schema,
            facts.Run,
            facts.Definition,
            facts.DefinitionDigest,
            inputs,
            facts.Status,
            facts.Spent,
            facts.BudgetGranted,
            steps,
            next,
            facts.StartedAt,
            facts.StartCommit,
            facts.Branch,
            facts.Pause,
            redirects is [_, ..] ? redirects : null,
            facts.Hold,
            facts.InputCopies,
            facts.StoppingSince,
            facts.Starting,
            facts.Handed,
            facts.Closed,
            facts.Acted,
            facts.TakenBack,
            facts.Log);
    }

    /// <summary>The facts of this state alone, as <c>flow.json</c> holds them.</summary>
    public FlowState Facts()
        => new(Schema, Run, Definition, DefinitionDigest, Status, Spent, BudgetGranted, StartedAt, StartCommit, Branch, Pause, Hold, InputCopies, StoppingSince, Starting, Handed, Closed, Acted, TakenBack, Log);

    /// <summary>
    /// The steps the file holds running that are no group's own record nor an agent's, each by its whole spelling as every listing
    /// names an instance (<see cref="FlowInstanceTree.Spelt"/>): once a pause is complete, the machine steps it left to
    /// finish, which the engine stays to record. A reason step it holds running then is none of them: its agent had answered
    /// as the pause was taken, so it was asked for no handoff, and the engine reads its answer next
    /// (<c>FlowCoordinator.LeftToItsAnswer</c>). The one rule <c>pause-orchestrator</c> and <c>list-orchestrator</c>
    /// both read. The file's instances are read once, so the list is linear in the file.
    /// </summary>
    public IReadOnlyList<string> MachineStepsRunning()
    {
        var running = Steps.Where(step => !step.Group && step.Type != "reason" && step.State == nameof(FlowInstanceState.Running)).ToList();

        if (running.Count == 0)
        {
            return [];
        }

        var ids = FlowInstanceTree.Of(this);
        return [.. running.Select(step => ids.Spelt(step.Instance))];
    }

    /// <inheritdoc/>
    public override FlowFile With(FlowRequestsHeld requests) => (FlowFile)base.With(requests);

    /// <inheritdoc/>
    public override FlowFile Over(FlowState? stood) => (FlowFile)base.Over(stood);

    /// <summary>
    /// What is wrong with this state; null when nothing is: its facts first, then its steps
    /// (<see cref="StepsProblem(Lazy{FlowInstanceTree})"/>), then the redirects it owes with the instances they name
    /// (<see cref="RedirectsProblem"/>), the run's instances read once for both.
    /// </summary>
    public override string? Problem()
    {
        var ids = Instances();

        return base.Problem() ?? StepsProblem(ids) ?? RedirectsProblem(ids);
    }

    /// <summary>What is wrong with the redirects it owes (<see cref="FlowRedirectRecord.Problem(FlowInstanceTree)"/>); null when nothing is.</summary>
    /// <param name="ids">The run's instances (<see cref="Instances"/>).</param>
    internal string? RedirectsProblem(Lazy<FlowInstanceTree> ids)
        => Redirects?.Select(redirect => redirect.Problem(ids.Value)).FirstOrDefault(problem => problem is not null) is { } redirect ? $"its redirects: {redirect}" : null;

    /// <summary>The run's instances, as the state holds them, read once for all that asks of them, and only where something does.</summary>
    internal Lazy<FlowInstanceTree> Instances() => new(() => FlowInstanceTree.Of(this), LazyThreadSafetyMode.None);

    /// <summary>
    /// What is wrong with its steps; null when nothing is: each step's own shape, then where its instance stands among the
    /// run's (<see cref="FlowStepRecord.Problem(FlowInstanceTree)"/>), then what only the whole of them tells.
    /// </summary>
    /// <param name="ids">The run's instances (<see cref="Instances"/>), held once every step's own shape is a record's.</param>
    internal string? StepsProblem(Lazy<FlowInstanceTree> ids)
    {
        if ((Steps.Select(step => step.Problem()).FirstOrDefault(problem => problem is not null)
            ?? Steps.Select(step => step.Problem(ids.Value)).FirstOrDefault(problem => problem is not null)) is { } problem)
        {
            return $"its steps hold one that is not a record: {problem}";
        }

        // The question a step's attempt asks is its own record's alone: the run's index of its steps and its log of them never
        // say it (FlowStepRecord.AskingAmong).
        if (FlowStepRecord.AskingAmong(Steps) is { } asking)
        {
            return asking;
        }

        // The steps read into one set, so what next names is sought in it: linear in the steps and in what starts next.
        var held = new HashSet<string>(StringComparer.Ordinal);

        return Work.Each(Steps).Any(step => !held.Add(step.Instance)) ? "it holds an instance twice"
            : Work.Each(Next).Any(id => !held.Contains(id)) ? "next names an instance the file does not hold"
            : null;
    }
}

/// <summary>
/// The plan update a run is held for, as <c>flow.json</c> holds it: from the moment the step that plans the update was
/// raised - as the update was taken, save where the group that step is in was to run again first - until its plan stands or
/// its planning was given up, nothing is started outside the scope the update is planned in and every other iteration of the
/// loop that scope is one of.
/// </summary>
/// <param name="Update">The update's id, as <c>updates.jsonl</c> holds it.</param>
/// <param name="At">When the update was taken.</param>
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
            : Handoffs.Any(id => !FlowInstanceId.IsId(id)) ? "a handoff names no instance"
            : null;
}

/// <summary>
/// The run's status, <c>workflow.json</c>: for a person and a client to read - the run's own status, times and progress, and
/// what it waits on - of one size whatever the run and its definition. Its plan, every place of the definition with what its
/// instances together say, is a log of its own, <c>workflow-plan.jsonl</c> (<see cref="WorkflowPlan"/>), written by what turned
/// of it. It says nothing a resume reads and holds no prompt, no output, no path outside the run and no secret. A step's
/// instances are listed by <c>dssharness list-orchestrator &lt;run&gt; --steps</c>.
/// </summary>
/// <param name="Schema">The file's schema; 3.</param>
/// <param name="Run">The run's name.</param>
/// <param name="Workflow">The workflow's name.</param>
/// <param name="Status">How the run stands: one of <see cref="FlowRunStatus"/>'s names, exactly, as a client switches on them.</param>
/// <param name="StartedAt">When the run began.</param>
/// <param name="UpdatedAt">When this status was written.</param>
/// <param name="FinishedAt">When the run ended; written null while it runs.</param>
/// <param name="Progress">Every instance of the run by its state, and their total.</param>
/// <param name="WaitingOn">What the run waits on: the safe pause, and how many questions are open - their ids are in <c>questions.jsonl</c>; written null where it waits on nothing.</param>
public sealed record WorkflowStatus(
    int Schema,
    string Run,
    string Workflow,
    string Status,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset StartedAt,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset UpdatedAt,
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? FinishedAt,
    WorkflowProgress Progress,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] IReadOnlyList<string>? WaitingOn)
{
    /// <summary>
    /// The schema this build writes and reads: 3, the run's own alone, its plan in a log of its own (<see cref="WorkflowPlan"/>).
    /// No release wrote 2, which held the plan whole and was written again at each pass; a release up to 0.7.2 wrote 1, every
    /// step with each of its instances. No build reads either: nothing but a person and a client reads the file, and a run such
    /// a release began is given this form by the first pass that takes it up.
    /// </summary>
    public const int CurrentSchema = 3;

    /// <summary>What is wrong with this status; null when nothing is.</summary>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(CurrentSchema)
            ?? (string.IsNullOrWhiteSpace(Run) ? "it names no run"
            : string.IsNullOrWhiteSpace(Workflow) ? "it names no workflow"
            : !FlowRecordNames.Is<FlowRunStatus>(Status) ? $"'{Status}' is not a run status"
            : Progress.Problem());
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
/// <param name="Recovering">How many failed instances the recovery works on now: each that a visit of a recovery at work (<see cref="FlowInstance.IsAtWork"/>) was raised for, wherever it stands.</param>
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
    /// <summary>How many instances stand in <paramref name="state"/>.</summary>
    /// <param name="state">The state.</param>
    internal int Of(FlowInstanceState state) => state switch
    {
        FlowInstanceState.NotStarted => NotStarted,
        FlowInstanceState.Running => Running,
        FlowInstanceState.Paused => Paused,
        FlowInstanceState.Done => Done,
        FlowInstanceState.Failed => Failed,
        FlowInstanceState.Skipped => Skipped,
        FlowInstanceState.Stopped => Stopped,
        FlowInstanceState.NotRun => NotRun,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "a step stands in no state the engine names"),
    };

    /// <summary>What is wrong with this progress; null when nothing is.</summary>
    public string? Problem()
        => Steps < 0 || NotStarted < 0 || Running < 0 || Recovering < 0 || Paused < 0 || Done < 0 || Failed < 0 || Skipped < 0 || Stopped < 0 || NotRun < 0
            ? "a count of instances is negative"
            : null;
}

/// <summary>
/// The run's plan, <c>workflow-plan.jsonl</c>: every place of the definition, in the order of their numbers
/// (<see cref="FlowScope.Placed.Index"/>), each with what its instances together say - never an instance - from the moment the
/// run is created. Kept as a log of what turned: its first line says whose it is, the next puts every place, and each line after
/// it puts, whole, the entry of each place whose counts turned since the line before (<see cref="WorkflowPlanChange"/>) - so a
/// pass of the engine costs what it turned, never the definition's size, and a reader takes each place's last entry
/// (<see cref="With"/>), the one reading of the log every reader goes through (<see cref="OrchestrationStore.ReadWorkflowPlan"/>).
/// Written by the run's status writer alone (<see cref="WorkflowStatusWriter"/>), as each pass ends; read by no engine - so
/// where its log does not read as one, its writer makes it again whole of the plan it holds, told so with why, never ending
/// a session over it (<see cref="OrchestrationStore.WriteWorkflowPlan"/>).
/// </summary>
/// <param name="Run">The run's name.</param>
/// <param name="UpdatedAt">When its last change was written; the least time there is where none was.</param>
/// <param name="Steps">Every place of the definition put, in the order of their numbers: an entry's number in it is its place's.</param>
public sealed record WorkflowPlan(
    string Run,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset UpdatedAt,
    IReadOnlyList<WorkflowPlanStep> Steps) : IOwnedRecord<WorkflowPlan, WorkflowPlanChange>
{
    /// <summary>The schema the log's first line says.</summary>
    static int ILoggedRecord<WorkflowPlan, WorkflowPlanChange>.LogSchema => 1;

    /// <summary>What is wrong with this plan read whole; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Run) ? "it names no run" : Whole()?.Problem(Begun(Run));

    /// <summary>The plan of a run before any place is put.</summary>
    /// <param name="run">The run's name.</param>
    public static WorkflowPlan Begun(string run) => new(run, default, RecordEntries<WorkflowPlanStep>.None());

    /// <summary>The plan with <paramref name="line"/> taken in: each entry it puts in the place of the one of its place, or after the last.</summary>
    /// <param name="line">The change, which may follow what the plan holds (<see cref="WorkflowPlanChange.Problem"/>).</param>
    public WorkflowPlan With(WorkflowPlanChange line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return this with { UpdatedAt = line.At, Steps = RecordEntries<WorkflowPlanStep>.Over(Steps).With([], line.Put) };
    }

    /// <summary>
    /// The plan with each of <paramref name="put"/> in the place of the entry of its place, written <paramref name="at"/>: at
    /// the cost of the entries put, however many the plan holds.
    /// </summary>
    /// <param name="put">The entries of the places that turned.</param>
    /// <param name="at">When they turned.</param>
    public WorkflowPlan Put(IReadOnlyList<WorkflowPlanStep> put, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(put);
        return this with { UpdatedAt = at, Steps = RecordEntries<WorkflowPlanStep>.Over(Steps).With([], put) };
    }

    /// <summary>Every entry of the plan as one change; null where it holds none.</summary>
    public WorkflowPlanChange? Whole() => Steps.Count == 0 ? null : new(UpdatedAt, Steps);

    /// <summary>The entries put in <paramref name="before"/>'s place since, as one change; null where none was.</summary>
    /// <param name="before">The plan before.</param>
    public WorkflowPlanChange? Since(WorkflowPlan before)
    {
        ArgumentNullException.ThrowIfNull(before);
        return RecordEntries<WorkflowPlanStep>.Over(Steps).PutSince(RecordEntries<WorkflowPlanStep>.Over(before.Steps)) is { Count: > 0 } put ? new(UpdatedAt, put) : null;
    }
}

/// <summary>One change of the run's plan, as a line of <c>workflow-plan.jsonl</c> holds it: the entry of each place that turned, whole.</summary>
/// <param name="At">When it was written.</param>
/// <param name="Put">The entry of each place that turned since the line before, or of every place where the plan held none.</param>
public sealed record WorkflowPlanChange(
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    IReadOnlyList<WorkflowPlanStep> Put) : ILoggedLine<WorkflowPlan>
{
    /// <summary>
    /// Why this change may not follow what <paramref name="file"/> holds, said of the plan as its subject; null where it may:
    /// each entry right by itself, put once, at a place the plan holds or the next after them all - so an entry's number in
    /// the plan is its place's.
    /// </summary>
    /// <param name="file">The plan as the changes before this one left it.</param>
    public string? Problem(WorkflowPlan file)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (Put.Count == 0)
        {
            return "it makes and changes nothing";
        }

        var next = file.Steps.Count;
        var put = new HashSet<int>();

        foreach (var step in Put)
        {
            if (step.Problem() is { } problem)
            {
                return problem;
            }

            if (step.Place > next || !put.Add(step.Place))
            {
                return $"the plan's entry {step.Place.ToString(CultureInfo.InvariantCulture)} is put out of the order of the places, or twice";
            }

            next = Math.Max(next, step.Place + 1);
        }

        return null;
    }
}

/// <summary>
/// One place of the definition in the run's plan (<see cref="WorkflowPlan"/>), under its number (<see cref="FlowScope.Placed.Index"/>,
/// the number every step record and event names it by): what its instances together say - never one of them.
/// </summary>
/// <param name="Place">The place's number, from 0: the entry's own in the plan.</param>
/// <param name="Name">The step's own name; <see cref="FlowScope.Recovery"/> for a recovery's own place.</param>
/// <param name="Parent">How many entries before this one the place it is declared in stands, as <c>definition.json</c> says it (<see cref="FrozenStep.Parent"/>); written null - left out - at the flow's top level and for the flow's own recovery.</param>
/// <param name="In"><see cref="FlowScope.Recovery"/> where the entry is the recovery of the place it is declared in, or of the flow; null - left out - for every other.</param>
/// <param name="Status">What the run shows for the step: one of <see cref="StepStatuses"/>, exactly - of the states its instances stand in, the one that ranks highest, and NotStarted where it has none.</param>
/// <param name="StartedAt">The first start any of its instances ever had; written null until one started.</param>
/// <param name="FinishedAt">The last finish any of them had, once every one there is has finished; written null before.</param>
/// <param name="Seconds">What its finished instances took together so far, in whole seconds; 0 where none has finished.</param>
/// <param name="Instances">How many of its instances stand in each state.</param>
public sealed record WorkflowPlanStep(
    int Place,
    string Name,
    int? Parent,
    string? In,
    string Status,
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? StartedAt,
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? FinishedAt,
    long Seconds,
    WorkflowInstances Instances) : IRecordEntry
{
    /// <summary>What a step shows where a failed instance of it is one the recovery works on now: the one status a client sees that is no instance state of the engine's.</summary>
    public const string Recovering = "Recovering";

    /// <summary>The step statuses, as a client switches on them: every instance state of the engine's (<see cref="FlowInstanceState"/>), and <see cref="Recovering"/>.</summary>
    public static readonly IReadOnlyList<string> StepStatuses = [.. Enum.GetNames<FlowInstanceState>(), Recovering];

    /// <summary>The entry's id in the plan: its place's number.</summary>
    string IRecordEntry.Id => Place.ToString(CultureInfo.InvariantCulture);

    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
    {
        var said = $"the plan's entry {Place.ToString(CultureInfo.InvariantCulture)}";

        return Place < 0 ? $"{said} is at no place, for a place's number is 0 or more"
            : string.IsNullOrWhiteSpace(Name) ? $"{said} names no step"
            : Parent is { } back && (back < 1 || back > Place) ? $"{said} names its parent {back.ToString(CultureInfo.InvariantCulture)} entries before it, where no step stands"
            : In is not null && In != FlowScope.Recovery ? $"{said} is in '{In}', which is no place a step is in"
            : !StepStatuses.Contains(Status, StringComparer.Ordinal) ? $"{said}: '{Status}' is not a step status"
            : Seconds < 0 ? $"{said} took {Seconds.ToString(CultureInfo.InvariantCulture)} seconds"
            : Instances.Problem() is { } instances ? $"{said}: {instances}"
            : null;
    }
}

/// <summary>How many instances of a step stand in each state, as the run's plan says them (<see cref="WorkflowPlan"/>): a count of none left out.</summary>
/// <param name="NotStarted">How many have not begun.</param>
/// <param name="Running">How many are running, or between two attempts of one visit.</param>
/// <param name="Recovering">How many of the failed ones a visit of the recovery is at work on now, as <see cref="WorkflowProgress.Recovering"/> counts them.</param>
/// <param name="Paused">How many wait on a question.</param>
/// <param name="Done">How many ended as asked.</param>
/// <param name="Failed">How many ended failed, those the recovery works on among them.</param>
/// <param name="Skipped">How many the flow decided not to run.</param>
/// <param name="Stopped">How many a stop ended where they stood.</param>
/// <param name="NotRun">How many were never reached.</param>
public sealed record WorkflowInstances(
    int? NotStarted = null,
    int? Running = null,
    int? Recovering = null,
    int? Paused = null,
    int? Done = null,
    int? Failed = null,
    int? Skipped = null,
    int? Stopped = null,
    int? NotRun = null)
{
    /// <summary>What is wrong with these counts; null when nothing is.</summary>
    public string? Problem()
        => new[] { NotStarted, Running, Recovering, Paused, Done, Failed, Skipped, Stopped, NotRun }.Any(count => count is < 1) ? "a count of its instances is not one or more, where a count of none is left out"
            : (Recovering ?? 0) > (Failed ?? 0) ? "more of its instances are recovering than failed"
            : null;
}

/// <summary>
/// The run's list of issues it found and left: each proven on the base commit, with a title and a description, so it is
/// shown to the user in the end. Created empty with the run; an entry added at each triage answer <c>list</c>. Kept as a
/// log of its changes, <c>pre-existing-issues.jsonl</c> (<see cref="PreExistingIssuesChange"/>); an earlier release kept
/// this record whole, in <c>pre-existing-issues.json</c>.
/// </summary>
/// <param name="Schema">The record's schema whole, 1, which a document of an earlier release says; a log of its changes says its own.</param>
/// <param name="Run">The run's name.</param>
/// <param name="UpdatedAt">When its last change was written; the least time there is where none was.</param>
/// <param name="Issues">Each issue found, in the order they were added.</param>
public sealed record PreExistingIssuesFile(
    int Schema,
    string Run,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset UpdatedAt,
    IReadOnlyList<PreExistingIssue> Issues) : IOwnedRecord<PreExistingIssuesFile, PreExistingIssuesChange>
{
    /// <summary>The issues by the number their ids say.</summary>
    internal static readonly NumberedEntries<PreExistingIssue> ById = new(PreExistingIssue.IdPrefix);

    /// <summary>What is wrong with this record read whole; null when nothing is.</summary>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(1)
            ?? (string.IsNullOrWhiteSpace(Run) ? "it names no run"
            : Whole()?.Problem(Begun(Run)));

    /// <summary>The schema the log of its changes says.</summary>
    static int ILoggedRecord<PreExistingIssuesFile, PreExistingIssuesChange>.LogSchema => 2;

    /// <summary>The list of a run before any issue.</summary>
    /// <param name="run">The run's name.</param>
    public static PreExistingIssuesFile Begun(string run) => new(1, run, default, []);

    /// <summary>The list with <paramref name="line"/> taken in: each issue it names over the one of its id, or after the last.</summary>
    /// <param name="line">The change, which may follow what the list holds (<see cref="PreExistingIssuesChange.Problem"/>).</param>
    public PreExistingIssuesFile With(PreExistingIssuesChange line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return this with { UpdatedAt = line.At, Issues = ById.With(Issues, line.Put) };
    }

    /// <summary>Every issue of the list as one change; null where it holds none.</summary>
    public PreExistingIssuesChange? Whole() => Issues.Count == 0 ? null : new(UpdatedAt, Issues);

    /// <summary>The issues added to <paramref name="before"/>, or changed, since, as one change; null where none was.</summary>
    /// <param name="before">The list before.</param>
    public PreExistingIssuesChange? Since(PreExistingIssuesFile before)
    {
        ArgumentNullException.ThrowIfNull(before);
        return ById.Since(before.Issues, Issues) is { Count: > 0 } put ? new(UpdatedAt, put) : null;
    }
}

/// <summary>An entry a skipped test step took out of the run's record of affected tests (<see cref="FlowStepRecord.TookOut"/>).</summary>
/// <param name="Key">The key the entry stood under.</param>
/// <param name="In">Where in the run's own order it was taken out: every entry kept there before it is gone, and one kept after it stands (<see cref="FlowAffectedTests.KeptIn"/>).</param>
public sealed record FlowTookOut(string Key, long In)
{
    /// <summary>What is wrong with it; null when nothing is.</summary>
    internal string? Problem()
        => string.IsNullOrWhiteSpace(Key) ? "it says it took an entry out of the run's affected tests, and names no key"
            : In < 1 ? $"it says it took out the affected tests under '{Key}' at {In.ToString(CultureInfo.InvariantCulture)} in the run's order, which counts from 1"
            : null;
}

/// <summary>One change of the run's list of issues it found and left, as a line of <c>pre-existing-issues.jsonl</c> holds it.</summary>
/// <param name="At">When it was written.</param>
/// <param name="Put">Each issue added, whole.</param>
public sealed record PreExistingIssuesChange(
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    IReadOnlyList<PreExistingIssue> Put) : ILoggedLine<PreExistingIssuesFile>
{
    /// <summary>Why this change may not follow what <paramref name="file"/> holds, said of the list as its subject; null where it may: each issue right by itself, and numbered where it stands.</summary>
    /// <param name="file">The list as the changes before this one left it.</param>
    public string? Problem(PreExistingIssuesFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return Put.Count == 0 ? "it makes and changes nothing"
            : Put.Select(issue => issue.Problem()).FirstOrDefault(problem => problem is not null) is { } problem ? problem
            : PreExistingIssuesFile.ById.OutOfOrder(file.Issues, Put) is not null ? "ids are pe-<n>, in the order added"
            : null;
    }
}

/// <summary>
/// The run's record of affected tests: the test units each test step that keeps them ran, kept as a log of its changes,
/// <c>affected-tests.jsonl</c> (<see cref="FlowAffectedChange"/>), so a pause, a stop or a crash after a write loses none;
/// an earlier release kept this record whole, in <c>affected-tests.json</c>. Created empty with the run. A step
/// that keeps its filter's units (<c>affected</c>) keeps them under the key it names before its legs run - joined to what
/// the key kept before, never smaller, and kept for a work item a plan update takes back, whose undo is still its change;
/// taken out only where a step of its own owner that fills the key is skipped by its <c>when</c>; and refused under a key
/// another owner's entry holds (<see cref="FlowAffectedTests.IsOf"/>) - and they are names for every leg. A step whose units are its work item's changes'
/// (<c>filterFrom: changes</c> or <c>both</c>) keeps under its item what each leg chose, merged and never shrunk: a leg run
/// whole stays whole (<see cref="FlowAffectedTests.Legs"/>). <c>run.affectedTests</c> reads every name kept; a step that
/// runs the run's work items together (<c>filterFrom: items</c>) reads them leg by leg (<see cref="Together"/>). A record
/// of schema 1 - what releases 0.6.21 to 0.7.2 wrote - is read by what it says, which is not who gave each unit it kept: none of
/// them is carried to a runner, and each leg runs whole at such a step, and at one whose filter reads
/// <c>run.affectedTests</c> (<see cref="AsWritten"/>, <see cref="Unsourced"/>) - and such a step that keeps its units keeps
/// what it read as not known with them (<see cref="FlowAffectedTests.Unknown"/>), so the gate runs each leg whole for it too,
/// as it does for a step that keeps its units and was given no filter (<see cref="FlowAffectedTests.Unfiltered"/>).
/// </summary>
/// <param name="Schema">The record's schema whole: <see cref="CurrentSchema"/>, or 1 as a document of an earlier release says it; a log of its changes says its own.</param>
/// <param name="Run">The run's name.</param>
/// <param name="UpdatedAt">When its last change was written; the least time there is where none was.</param>
/// <param name="Entries">Each entry, in the order each was first written.</param>
public sealed record FlowAffectedTestsFile(
    int Schema,
    string Run,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset UpdatedAt,
    IReadOnlyList<FlowAffectedTests> Entries) : IOwnedRecord<FlowAffectedTestsFile, FlowAffectedChange>
{
    /// <summary>The schema this build holds the record as; it reads 1 as well, each unit of it one of no known giver (<see cref="AsWritten"/>).</summary>
    public const int CurrentSchema = 2;

    /// <summary>The schema the log of its changes says.</summary>
    static int ILoggedRecord<FlowAffectedTestsFile, FlowAffectedChange>.LogSchema => 3;

    /// <summary>The record of a run that kept none yet.</summary>
    /// <param name="run">The run's name.</param>
    public static FlowAffectedTestsFile Begun(string run) => new(CurrentSchema, run, default, []);

    /// <summary>
    /// The record with <paramref name="line"/> taken in: without the entry of each key it takes out, each entry it names over
    /// the one of its key, or after the last, and each why it says after the last.
    /// </summary>
    /// <param name="line">The change, which may follow what the record holds (<see cref="FlowAffectedChange.Problem"/>).</param>
    public FlowAffectedTestsFile With(FlowAffectedChange line)
    {
        ArgumentNullException.ThrowIfNull(line);

        return this with
        {
            UpdatedAt = line.At,
            Entries = RecordEntries<FlowAffectedTests>.Over(Entries).With(line.Drop ?? [], line.Put ?? []),
            UnknownsSaid = line.UnknownsSaid is { } said ? FlowAffectedSaid.Over(UnknownsSaid).With(said) : UnknownsSaid,
            BeganSchema1 = BeganSchema1 || line.BeganSchema1,
        };
    }

    /// <summary>All the record holds as one change; null where it holds nothing.</summary>
    public FlowAffectedChange? Whole() => Change([], Entries, UnknownsSaid, BeganSchema1);

    /// <summary>What was kept, taken out and said since <paramref name="before"/>, as one change; null where nothing was.</summary>
    /// <param name="before">The record before.</param>
    public FlowAffectedChange? Since(FlowAffectedTestsFile before)
    {
        ArgumentNullException.ThrowIfNull(before);

        var (drop, put) = RecordEntries<FlowAffectedTests>.Over(Entries).Since(RecordEntries<FlowAffectedTests>.Over(before.Entries));

        return Change(drop, put, FlowAffectedSaid.Over(UnknownsSaid).Since(FlowAffectedSaid.Over(before.UnknownsSaid)), BeganSchema1 && !before.BeganSchema1);
    }

    private FlowAffectedChange? Change(IReadOnlyList<string> drop, IReadOnlyList<FlowAffectedTests> put, IReadOnlyList<string> said, bool beganSchema1)
        => drop.Count + put.Count + said.Count == 0 && !beganSchema1 ? null
            : new(UpdatedAt, put.Count == 0 ? null : put, drop.Count == 0 ? null : drop, said.Count == 0 ? null : said) { BeganSchema1 = beganSchema1 };

    /// <summary>
    /// It as its writer kept it, the one reading of a record by its schema, never guessed entry by entry: of
    /// <see cref="CurrentSchema"/>, as it is; of schema 1, what releases 0.6.21 to 0.7.2 wrote, each entry's units as units of no known
    /// giver (<see cref="FlowAffectedTests.Unsourced"/>) - that release kept a step's filter written out as a list, a
    /// person's, among its units, beside the names an expression yielded, an agent's, and said nothing of who gave each - so
    /// none is read as either: no runner is given one as its filter, for an agent's text never reaches a runner as its
    /// syntax, and none is looked up in a listing as a name, for a person's pattern would then select fewer; none reaches
    /// <c>run.affectedTests</c>, and a step that runs the run's work items together, or whose filter reads
    /// <c>run.affectedTests</c>, runs each leg whole for such an entry, saying why (<see cref="Unsourced"/>) - more tests,
    /// never fewer. That release said no owner of an entry either, though it kept each for the step its <c>by</c> names: read
    /// so, each is of the work item that step is of, as the run's record of its steps says it (<paramref name="items"/>,
    /// <see cref="FlowItems.ItemOf"/>), or of none - the one reading of an earlier release's entry's owner
    /// (<see cref="FlowAffectedTests.Item"/>), so a later step of that item joins it and another owner's never does. Read so,
    /// it is a record of <see cref="CurrentSchema"/>, written back as one, marked as of a run that release began
    /// (<see cref="BeganSchema1"/>) - as is one of <see cref="CurrentSchema"/> any entry of which holds such units. Either
    /// way it says every why its entries say which tests they select is not known among those it has said
    /// (<see cref="UnknownsSaid"/>), each once: a record of <see cref="CurrentSchema"/> that is marked where it must be and
    /// says each already is returned as it is, itself - but that each entry of a run that names its instances by keys is held
    /// among them, so what it says names an instance by its spelling (<see cref="FlowAffectedTests.Among"/>). Linear in what
    /// it holds.
    /// </summary>
    /// <param name="items">The run's work items, as its record of its steps names them (<see cref="FlowItems.Of(FlowFile)"/>): read of a record of schema 1, for the work item of each entry, and of one whose run names its instances by keys, for what each entry says of them (<see cref="FlowItems.Ids"/>).</param>
    public FlowAffectedTestsFile AsWritten(FlowItems items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var read = Schema == 1 ? this with { Schema = CurrentSchema, BeganSchema1 = true, Entries = [.. Entries.Select(entry => entry with { Units = [], Unsourced = entry.Units, Item = items.ItemOf(entry.By) })] }
            : BeganSchema1 || !Entries.Any(entry => entry.Unsourced.Count > 0) ? this
            : this with { BeganSchema1 = true };

        // What an entry says names its work item by its spelling, so each is held among the run's instances before any why
        // of it is said; where every id is its own spelling, each is that already.
        if (items.Ids.Keyed && read.Entries.Count > 0)
        {
            read = read with { Entries = [.. read.Entries.Select(entry => entry.Among(items.Ids))] };
        }

        var said = FlowAffectedSaid.Over(read.UnknownsSaid).Saying(read.Entries);

        return said.Count == read.UnknownsSaid.Count ? read : read with { UnknownsSaid = said };
    }

    /// <summary>
    /// Every why the run's record has said which tests an entry selects is not known (<see cref="UnknownsOf"/>), each once in
    /// the order first said, for the run's whole life (<see cref="FlowAffectedSaid"/>): each written as it is first said and
    /// none ever taken out, so a value of <c>run.affectedTests</c> a step kept - a use's output, a block's list - that says one is read as
    /// one whose tests are not known (<see cref="Read"/>) though the entry that said it is removed since, or says it no
    /// more; a why the record never said is refused. None in a record of schema 1, which says none of them: read so, it says
    /// its entries' (<see cref="AsWritten"/>).
    /// </summary>
    public IReadOnlyList<string> UnknownsSaid { get; init; } = [];

    /// <summary>
    /// Whether the run began on a record of schema 1 - an earlier release's: 0.6.21, 0.6.22, 0.6.23, 0.7.0, 0.7.1 and 0.7.2
    /// each wrote it - the lasting mark of it, for the run's whole life. Such a release writes its record in schema 1 from
    /// the run's start, and only this release writes another, so a record of schema 1 is one such a release began -
    /// and the first time this release reads one (<see cref="AsWritten"/>) it keeps the mark, written with its first change
    /// of it, though every entry that holds a unit of no known giver (<see cref="FlowAffectedTests.Unsourced"/>) is removed
    /// later: so a value that release made, whose texts no entry holds as units of no known giver - any may be a unit it
    /// kept - is still read as one whose tests are not
    /// known (<see cref="FlowAffected072.Holds"/>, <see cref="Read"/>), never as an agent's names. A run whose record cannot
    /// tell is none: the run's record is made with it and a resume refuses a run that holds none. Left out where false;
    /// never in a record of schema 1, which that release wrote.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BeganSchema1 { get; init; }

    /// <summary>
    /// What is wrong with the work item an entry of <paramref name="entries"/> says it is of among the run's instances
    /// (<see cref="FlowAffectedTests.ItemProblem"/>), which no reader of the record alone can tell; null when nothing is.
    /// </summary>
    /// <param name="entries">The entries read, or put.</param>
    /// <param name="ids">The run's instances, as its records hold them (<see cref="FlowItems.Ids"/>).</param>
    internal static string? ItemProblem(IReadOnlyList<FlowAffectedTests> entries, FlowInstanceTree ids)
        => Work.Each(entries).Select(entry => entry.ItemProblem(ids)).FirstOrDefault(problem => problem is not null);

    /// <summary>What is wrong with <paramref name="entries"/>, each by its shape and as entries of one record of affected tests; null when nothing is.</summary>
    /// <param name="entries">The entries, as a step's own record keeps them (<see cref="FlowStepRecord.Keeping"/>).</param>
    internal static string? EntriesProblem(IReadOnlyList<FlowAffectedTests> entries)
        => (Begun("run") with { Entries = entries, UnknownsSaid = FlowAffectedSaid.Over([]).Saying(entries) }).Problem();

    /// <summary>What is wrong with this record read whole, its entries each by its shape; null when nothing is.</summary>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(1, CurrentSchema)
            ?? (string.IsNullOrWhiteSpace(Run) ? "it names no run"
            : Schema == 1 && BeganSchema1 ? $"its schema is 1, and it says what only a record of schema {CurrentSchema.ToString(CultureInfo.InvariantCulture)} says: that a release from 0.6.21 to 0.7.2 began the run"
            : UnknownsSaid is null ? "it says what it keeps and not the whys it has said which tests an entry selects is not known"
            : Schema == 1 && UnknownsSaid.Count > 0 ? $"its schema is 1, and it says what only a record of schema {CurrentSchema.ToString(CultureInfo.InvariantCulture)} says: the whys it has said which tests an entry selects is not known"
            : Whole()?.Problem(Begun(Run)) is { } problem ? problem
            : Schema == 1 && Entries.FirstOrDefault(entry => entry.Item is not null || entry.KeptIn != 0 || entry.Legs is not null || entry.Unasked || entry.Named.Count > 0 || entry.Filters.Count > 0 || entry.Unsourced.Count > 0 || entry.Unknown.Count > 0 || entry.Unfiltered is not null || entry.Untested.Count > 0 || entry.Nowhere.Count > 0 || entry.Ran.Count > 0 || entry.Reported.Count > 0 || entry.Unplaced.Count > 0) is { } later
                ? $"its schema is 1, and its entry '{later.Key}' says what only a record of schema {CurrentSchema.ToString(CultureInfo.InvariantCulture)} says"
            : null);

    /// <summary>The member a filter as a person wrote it is held under in <c>run.affectedTests</c> (<see cref="ValueOf"/>).</summary>
    public const string FilterMember = "filter";

    /// <summary>
    /// The member <c>run.affectedTests</c> says, of an entry, why which tests it selects is not known under
    /// (<see cref="ValueOf"/>, <see cref="UnknownsOf"/>).
    /// </summary>
    public const string UnknownMember = "unknown";

    /// <summary>
    /// Why which tests the units of no known giver <paramref name="entry"/> holds (<see cref="FlowAffectedTests.Unsourced"/>)
    /// select is not known, as <c>run.affectedTests</c> says it under <see cref="UnknownMember"/>: the one wording of it, which
    /// <see cref="Read"/> matches against the record.
    /// </summary>
    /// <param name="entry">An entry that holds units of no known giver.</param>
    public static string UnknownOf(FlowAffectedTests entry)
        => $"{FlowAffectedTests.UnsourcedSaid($"{(entry ?? throw new ArgumentNullException(nameof(entry))).Said}'s")}, so which tests they select is not known";

    /// <summary>
    /// Why which tests <paramref name="entry"/> selects is not known, each as <c>run.affectedTests</c> says it under
    /// <see cref="UnknownMember"/>, in order: its units of no known giver (<see cref="UnknownOf"/>), then each reason its
    /// step ran every test of its legs (<see cref="FlowAffectedTests.RanWholeBecause"/>, <see cref="FlowAffectedWholeReason.UnknownOf"/>) -
    /// given no filter, or what its filter read not known - the one list of it, which the value says
    /// (<see cref="ValueOf"/>), the run's record keeps as said (<see cref="FlowAffectedSaid"/>), a step's filter is held to
    /// (<see cref="Read"/>) and a step that read it says after the entries alone where none of them says it
    /// (<see cref="Unsourced"/>). None where what it selects is known.
    /// </summary>
    /// <param name="entry">An entry of the run's record of affected tests.</param>
    public static IEnumerable<string> UnknownsOf(FlowAffectedTests entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (entry.Unsourced.Count > 0)
        {
            yield return UnknownOf(entry);
        }

        foreach (var reason in entry.RanWholeBecause)
        {
            yield return reason.UnknownOf(entry);
        }
    }

    /// <summary>
    /// Why which tests a value a run a release from 0.6.21 to 0.7.2 began holds select is not known where no entry of the record holds what
    /// it holds as units of no known giver: a text of it may be a unit that release kept - an entry it replaced whole on a
    /// later visit of its key, or one either release removed where its step was skipped, held it - or a name this release
    /// made, which no reading can tell apart. As a value the resume reads says it under <see cref="UnknownMember"/>
    /// (<see cref="FlowAffected072.Read"/>), and as a step's filter reads any object of that shape the record does not say
    /// in such a run (<see cref="Read"/>): the one wording of it, true of either, which a step whose filter reads it says
    /// after the entries as it runs every leg whole (<see cref="FlowAffectedTogether.Unknown"/>).
    /// </summary>
    public static string UnknownOfGone
        => $"{FlowAffectedTests.UnsourcedSaid("the run's")}; a value made from them may hold one no entry of the run's record holds as a unit of no known giver, so which tests they select is not known";

    /// <summary>
    /// Every unit any of <paramref name="entries"/> keeps, each entry's in turn - the names every leg is given, the filters a
    /// person wrote, then the names of each leg's choice of a work item's - each once, in their order (what a leg of a step's
    /// filter's units listed of them is those names and filters, already there): what <c>run.affectedTests</c> reads,
    /// each kept with who gave it. A name - an agent's, or a unit a leg's listing held - is its text, found in each leg's
    /// listing by a step's filter that reads it; a filter as a person wrote it in the flow configuration is an object that
    /// holds it under <see cref="FilterMember"/>, given its runner as written by a step's filter that reads it
    /// (<see cref="Read"/>) - so a person's pattern is never looked up as a name, and an agent's name never reaches a runner as
    /// its filter. A leg an item ran whole is not in it, which a step that runs the run's work items together reads leg by
    /// leg (<see cref="Together"/>), and nor is a unit of no known giver a record of a release from 0.6.21 to 0.7.2 kept
    /// (<see cref="FlowAffectedTests.Unsourced"/>), which is neither a name nor a person's filter: in its place, where its
    /// entry stands, an object says why which tests they select is not known (<see cref="UnknownMember"/>) - and so it says,
    /// where an entry stands, that its step was given no filter and ran every test of its legs
    /// (<see cref="FlowAffectedTests.Unfiltered"/>) and each why the filter that kept it read was not known
    /// (<see cref="FlowAffectedTests.Unknown"/>), each why once (<see cref="UnknownsOf"/>) - so the value says when it is not known, through whatever expression reads it - a step whose filter
    /// yields one runs every leg whole (<see cref="Read"/>, <see cref="Unsourced"/>), a template's text says it, and the
    /// check refuses any other expression that decides what runs and reads it.
    /// </summary>
    /// <param name="entries">The entries of a record of affected tests, in their order.</param>
    public static JsonArray ValueOf(IEnumerable<FlowAffectedTests> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var names = new HashSet<string>(StringComparer.Ordinal);
        var filters = new HashSet<string>(StringComparer.Ordinal);
        var unknown = new HashSet<string>(StringComparer.Ordinal);
        var value = new JsonArray();

        foreach (var entry in entries)
        {
            foreach (var name in entry.Everywhere.Where(names.Add))
            {
                value.Add(name);
            }

            foreach (var filter in entry.Filters.Where(filters.Add))
            {
                value.Add(new JsonObject { [FilterMember] = filter });
            }

            foreach (var name in (entry.Chosen ? entry.Legs ?? [] : []).SelectMany(leg => leg.Names).Where(names.Add))
            {
                value.Add(name);
            }

            // Why what it selects is not known - its units, its step given no filter, what its filter read: each once.
            foreach (var why in UnknownsOf(entry).Where(unknown.Add))
            {
                value.Add(UnknownObject(why));
            }
        }

        return value;
    }

    /// <summary>
    /// The object that says, under <see cref="UnknownMember"/> alone, why which tests units of no known giver select is not
    /// known, for a value a resume reads (<see cref="FlowAffected072.Read"/>): <paramref name="entry"/>'s
    /// (<see cref="UnknownOf"/>), or, where no entry holds them, the one saying so (<see cref="UnknownOfGone"/>) - built by
    /// the one builder of it (<see cref="UnknownObject"/>).
    /// </summary>
    /// <param name="entry">The entry that holds them; <see langword="null"/> where none does.</param>
    public static JsonObject UnknownObjectOf(FlowAffectedTests? entry)
        => UnknownObject(entry is null ? UnknownOfGone : UnknownOf(entry));

    /// <summary>
    /// The object that says, under <see cref="UnknownMember"/> alone, <paramref name="why"/> which tests a value holds is not
    /// known - the one builder of it, for <c>run.affectedTests</c> (<see cref="ValueOf"/>) and for a value a resume reads
    /// (<see cref="FlowAffected072.Read"/>). <see cref="UnknownIn"/> recognises it.
    /// </summary>
    /// <param name="why">Why it is not known, in the words the run's record says it in.</param>
    public static JsonObject UnknownObject(string why) => new() { [UnknownMember] = why };

    /// <summary>
    /// What <paramref name="item"/> says is not known where it is an object of <see cref="UnknownObject"/>'s shape - one
    /// member, <see cref="UnknownMember"/>, holding a text - the one recogniser of it, for a step's filter
    /// (<see cref="Read"/>) and for a value a resume reads (<see cref="FlowAffected072.Read"/>); else <see langword="null"/>.
    /// </summary>
    /// <param name="item">An item of a value; <see langword="null"/> for a null one.</param>
    public static string? UnknownIn(JsonNode? item)
        => item is JsonObject { Count: 1 } one && one[UnknownMember] is JsonValue why && why.GetValueKind() == JsonValueKind.String ? why.GetValue<string>() : null;

    /// <summary>
    /// The schema of one item of <see cref="ValueOf"/>: a name, as text; a filter as a person wrote it, a closed object
    /// that holds it under <see cref="FilterMember"/>; or why which tests units of no known giver select is not known, a
    /// closed object that holds it under <see cref="UnknownMember"/>.
    /// </summary>
    public static JsonObject ValueItemSchema()
        => new()
        {
            ["anyOf"] = new JsonArray(
                new JsonObject { ["type"] = "string" },
                new JsonObject
                {
                    ["type"] = "object",
                    ["additionalProperties"] = false,
                    ["required"] = new JsonArray(FilterMember),
                    ["properties"] = new JsonObject { [FilterMember] = new JsonObject { ["type"] = "string" } },
                },
                new JsonObject
                {
                    ["type"] = "object",
                    ["additionalProperties"] = false,
                    ["required"] = new JsonArray(UnknownMember),
                    ["properties"] = new JsonObject { [UnknownMember] = new JsonObject { ["type"] = "string" } },
                }),
        };

    /// <summary>
    /// Every filter a person wrote out as a list in the flow configuration - each step's, in the flow, in every workflow it
    /// uses and in each recovery (<see cref="FlowScope.Declared"/>) - each once: the only filters a value a step's filter
    /// reads may give its runner as written (<see cref="Read"/>). Read of the configuration, never of the run's record, so a
    /// person's filter a value kept - a use's input, a block's list - is a person's still where the entry that held it is
    /// removed since. One step for each step and each filter it writes out.
    /// </summary>
    /// <param name="definition">The run's workflow, as it was read.</param>
    public static IReadOnlySet<string> WrittenIn(WorkflowDefinition definition)
        => FlowScope.Declared(definition).SelectMany(declared => declared.Step.Filter?.Written ?? []).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// What a test step's filter, an expression, yielded, split by who gave each of it: its texts are names, an agent's -
    /// found in each leg's listing, never given a runner as text - and each object of <see cref="ValueOf"/>'s shape a filter
    /// as a person wrote it, given its runner as written, but only one a person wrote out as a list in the flow configuration
    /// (<paramref name="written"/>, <see cref="WrittenIn"/>) - wherever the value was kept, and though the entry of the run's
    /// record that held it is removed since: one that holds any other text was made by no person, and an agent's
    /// text never becomes a runner's filter; and each object that says why which tests units of no known giver select is not
    /// known (<see cref="UnknownMember"/>), only one the run's record has said (<paramref name="said"/>,
    /// <see cref="UnknownsSaid"/>, <see cref="UnknownsOf"/>) - of an entry's units of no known giver, its step given no
    /// filter, or what the filter that kept it read - though the entry that said it is removed since, or says it no more,
    /// for the value says what is not known still - or, where the run is one
    /// a release from 0.6.21 to 0.7.2 began (<paramref name="beganSchema1"/>), that a value may hold units that release kept which no entry holds
    /// as units of no known giver (<see cref="UnknownOfGone"/>) - and, in such a run, any other object of that shape
    /// (<see cref="UnknownIn"/>) as that one: that release may have written it - where the step reads any, every leg runs
    /// whole (<see cref="Unsourced"/>), never refused. Why it is read as none
    /// of them, where it is not: a list of anything else, a filter no person wrote, or, in a run this release began, an
    /// unknown the record never said. None of any where it read nothing or null.
    /// </summary>
    /// <param name="value">What the expression yielded, as JSON; <see langword="null"/> where it read nothing or null.</param>
    /// <param name="expression">The expression, as the step writes it.</param>
    /// <param name="said">Every why the run's record of affected tests has said which tests an entry selects is not known (<see cref="FlowAffectedSaid"/>).</param>
    /// <param name="written">Every filter a person wrote out as a list in the flow configuration (<see cref="WrittenIn"/>).</param>
    /// <param name="beganSchema1">Whether a release from 0.6.21 to 0.7.2 began the run (<see cref="BeganSchema1"/>).</param>
    /// <param name="names">The names it yielded, in their order.</param>
    /// <param name="filters">The filters as a person wrote them it yielded, in their order.</param>
    /// <param name="unknown">Why which tests it reads is not known, each it yielded, once, in the order first yielded.</param>
    public static string? Read(JsonNode? value, string expression, FlowAffectedSaid said, IReadOnlySet<string> written, bool beganSchema1, out IReadOnlyList<string> names, out IReadOnlyList<string> filters, out IReadOnlyList<string> unknown)
    {
        ArgumentNullException.ThrowIfNull(said);
        ArgumentNullException.ThrowIfNull(written);

        names = [];
        filters = [];
        unknown = [];

        if (value is null)
        {
            return null;
        }

        if (value is not JsonArray list)
        {
            return $"'{expression}' yields no list of names or of filters as a person wrote them";
        }

        var read = new List<string>();
        var held = new List<string>();
        var unknowns = new List<string>();

        foreach (var item in list)
        {
            if (item is JsonValue text && text.GetValueKind() == JsonValueKind.String)
            {
                read.Add(text.GetValue<string>());
            }
            else if (item is JsonObject { Count: 1 } one && one[FilterMember] is JsonValue filter && filter.GetValueKind() == JsonValueKind.String)
            {
                var given = filter.GetValue<string>();

                if (!written.Contains(given))
                {
                    return $"'{expression}' yields the filter '{given}', which no person wrote in the flow configuration: a filter is given its runner as written only where a person wrote it out as a step's list, and never where an agent's value made it";
                }

                held.Add(given);
            }
            else if (UnknownIn(item) is { } given)
            {
                if (said.Says(given))
                {
                    // What the record said, of an entry that may be removed since or say it no more: not known still.
                    unknowns.Add(given);
                }
                else if (beganSchema1)
                {
                    // In a run a release from 0.6.21 to 0.7.2 began, a value the resume read may say what that release
                    // kept, which no record of this release said: read so, never refused, in the words the record can
                    // stand behind.
                    unknowns.Add(UnknownOfGone);
                }
                else
                {
                    return $"'{expression}' yields that '{given}', which the run's record of affected tests never said: only the record says which of its units no one knows the giver of";
                }
            }
            else
            {
                return $"'{expression}' yields no list of names or of filters as a person wrote them: an item of it is neither a text nor an object that holds, alone, a filter under '{FilterMember}' or why what it selects is not known under '{UnknownMember}'";
            }
        }

        names = read;
        filters = held;

        // Each why once: two objects a value holds may say one, and the text no entry holds may stand for many.
        unknown = [.. unknowns.Distinct(StringComparer.Ordinal)];
        return null;
    }

    /// <summary>
    /// What a step that runs the run's work items together runs, leg by leg: the one owner of how the entries of the record
    /// join. Every leg is given every entry's names for every leg (<see cref="FlowAffectedTests.Everywhere"/>), every entry's
    /// filters as a person wrote them (<see cref="FlowAffectedTests.Filters"/>) and the units of its listing each entry chose
    /// on it, each visit's joined; a leg any entry ran whole runs whole, and so does one an
    /// entry that chose leg by leg holds no choice for now - its step's leg ended before it chose, or never ran, or the
    /// newest visit of its steps owes it one (<see cref="Testing.Affected.AffectedLeg.Owed"/>) - and every leg, where an
    /// entry holds units of no known giver (<see cref="FlowAffectedTests.Unsourced"/>), or says its step ran every test of
    /// its legs - it was given no filter, or what its filter read is not known (<see cref="FlowAffectedTests.RanWhole"/>) -
    /// for what that entry needs there is not known: the union of a whole leg with anything is the whole leg, more tests and never fewer. Each such leg says
    /// which entries leave it whole, and why.
    /// </summary>
    /// <param name="entries">The entries of a record of affected tests, in their order.</param>
    public static FlowAffectedTogether Together(IEnumerable<FlowAffectedTests> entries)
        => new([.. entries ?? throw new ArgumentNullException(nameof(entries))]);

    /// <summary>
    /// What a test step whose filter yields that which tests it reads is not known (<see cref="Read"/>, as
    /// <c>run.affectedTests</c> says it) runs where <paramref name="entries"/> hold units of no known giver - a run a release from 0.6.21 to 0.7.2 began, whose gate read them
    /// so (<see cref="FlowAffectedTests.Unsourced"/>): every leg whole, each such entry said once in the record's order, in
    /// the words a step that runs the run's work items together says it (<see cref="FlowAffectedTogether.Of"/>) - for what
    /// they name is in no value it reads (<see cref="ValueOf"/>), and a step given less, or skipped as naming no test, would
    /// run fewer than that release did - and each other why it yields, said after them (<see cref="FlowAffectedTogether.Unknown"/>):
    /// that it may hold units that release kept which no entry holds as such (<see cref="UnknownOfGone"/>), or a why the
    /// record says of an entry (<see cref="UnknownsOf"/>) - every leg whole
    /// for them, whatever entry holds such units now. <see langword="null"/> where none holds such units and it
    /// yields no unknown: what it reads is every unit kept. One step for each entry and each why.
    /// </summary>
    /// <param name="entries">The entries of a record of affected tests, in their order.</param>
    /// <param name="unknown">Why which tests the step's filter reads is not known, each it yielded, once (<see cref="Read"/>).</param>
    public static FlowAffectedTogether? Unsourced(IEnumerable<FlowAffectedTests> entries, IReadOnlyCollection<string> unknown)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(unknown);

        var held = Work.Each(entries).Where(entry => entry.Unsourced.Count > 0).ToList();

        // A why an entry said among the entries says is not said again after them.
        var heldSaid = held.SelectMany(UnknownsOf).ToHashSet(StringComparer.Ordinal);

        return held.Count > 0 || unknown.Count > 0
            ? new(held) { Unknown = [.. Work.Each(unknown).Where(why => !heldSaid.Contains(why))] }
            : null;
    }
}

/// <summary>One change of the run's record of affected tests, as a line of <c>affected-tests.jsonl</c> holds it.</summary>
/// <param name="At">When it was written.</param>
/// <param name="Put">Each entry kept or joined, whole, in the order the record holds them; null where none was.</param>
/// <param name="Drop">The key of each entry taken out, before any is put; null where none was.</param>
/// <param name="UnknownsSaid">Each why which tests an entry selects is not known said first here, in the order said (<see cref="FlowAffectedTestsFile.UnknownsSaid"/>); null where none was.</param>
public sealed record FlowAffectedChange(
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    IReadOnlyList<FlowAffectedTests>? Put = null,
    IReadOnlyList<string>? Drop = null,
    IReadOnlyList<string>? UnknownsSaid = null) : ILoggedLine<FlowAffectedTestsFile>
{
    /// <summary>Whether it marks the run as one a release from 0.6.21 to 0.7.2 began, for good (<see cref="FlowAffectedTestsFile.BeganSchema1"/>). Left out where false.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BeganSchema1 { get; init; }

    /// <summary>
    /// Why this change may not follow what <paramref name="file"/> holds, said of the record as its subject; null where it
    /// may: each entry right by itself and its key's only one, each key taken out one that holds an entry, and each why said
    /// for the first time.
    /// </summary>
    /// <param name="file">The record as the changes before this one left it.</param>
    public string? Problem(FlowAffectedTestsFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        IReadOnlyList<FlowAffectedTests> put = Put ?? [];
        IReadOnlyList<string> drop = Drop ?? [];
        IReadOnlyList<string> whys = UnknownsSaid ?? [];
        var said = FlowAffectedSaid.Over(file.UnknownsSaid);

        return put.Count + drop.Count + whys.Count == 0 && !(BeganSchema1 && !file.BeganSchema1) ? "it makes and changes nothing"
            : whys.Any(string.IsNullOrWhiteSpace) ? "it says it has said why which tests an entry selects is not known, and why is empty, or spaces alone"
            : whys.Any(said.Says) || Twice(whys) is not null ? "it says twice a why it has said which tests an entry selects is not known"
            : put.Select(entry => entry.Problem()).FirstOrDefault(problem => problem is not null) is { } problem ? problem
            : Twice(put.Select(entry => entry.Key)) is { } twice ? $"it holds the key '{twice}' twice, and a key holds one entry"
            : drop.Any(string.IsNullOrWhiteSpace) ? "it takes out an entry and names no key"
            : drop.FirstOrDefault(key => RecordEntries<FlowAffectedTests>.Of(file.Entries, key) is null) is { } none ? $"it takes out the key '{none}', which holds no entry"
            : Twice(drop) is { } gone ? $"it takes out the key '{gone}' twice"
            : null;
    }

    /// <summary>The first of <paramref name="texts"/> that stood before it; null where each stands once.</summary>
    private static string? Twice(IEnumerable<string> texts)
    {
        var met = new HashSet<string>(StringComparer.Ordinal);
        return texts.FirstOrDefault(text => !met.Add(text));
    }
}

/// <summary>
/// Every why the run's record of affected tests has said which tests an entry selects is not known
/// (<see cref="FlowAffectedTestsFile.UnknownsOf"/>), each once in the order first said, for the run's whole life, held by
/// value - the one owner of it: the engine says each entry's as it keeps it (<see cref="Saying"/>), the record keeps them
/// (<see cref="FlowAffectedTestsFile.UnknownsSaid"/>), a resume takes them up, and a step's filter is held to them
/// (<see cref="FlowAffectedTestsFile.Read"/>) - so a value <c>run.affectedTests</c> made, kept by a step, that says one is
/// read as one whose tests are not known though the entry that said it is removed since or says it no more, and every leg
/// runs whole for it, never fewer tests than the entry's step ran. None is ever taken out; each is taken in, and told of
/// since (<see cref="Since"/>), at a cost those said before never add to.
/// </summary>
public sealed class FlowAffectedSaid : IReadOnlyList<string>
{
    private readonly RecordEntries<Why> _whys;

    /// <summary>The whys <paramref name="whys"/> holds, each once, in their order: those a record says it has said.</summary>
    /// <param name="whys">Whys the run's record has said, in the order first said.</param>
    public FlowAffectedSaid(IEnumerable<string> whys)
        : this(Joined(RecordEntries<Why>.None(), whys))
    {
    }

    private FlowAffectedSaid(RecordEntries<Why> whys) => _whys = whys;

    /// <summary><paramref name="whys"/> held so already, or, where they are another list, the whys it holds.</summary>
    /// <param name="whys">Whys the run's record has said, in the order first said.</param>
    public static FlowAffectedSaid Over(IReadOnlyList<string> whys) => whys as FlowAffectedSaid ?? new(whys);

    /// <summary>Every why <paramref name="entries"/> say, each once, in their order (<see cref="Saying"/>).</summary>
    /// <param name="entries">The entries of a record of affected tests, in their order.</param>
    public static FlowAffectedSaid Of(IEnumerable<FlowAffectedTests> entries) => new FlowAffectedSaid([]).Saying(entries);

    /// <inheritdoc/>
    public int Count => _whys.Count;

    /// <inheritdoc/>
    public string this[int index] => _whys[index].Said;

    /// <summary>Whether <paramref name="why"/> was said.</summary>
    /// <param name="why">A why a value says, under <see cref="FlowAffectedTestsFile.UnknownMember"/>.</param>
    public bool Says(string why) => _whys.Of(why) is not null;

    /// <summary>
    /// These and every why <paramref name="entries"/> say (<see cref="FlowAffectedTestsFile.UnknownsOf"/>) that was not said,
    /// in their order; these themselves where each was. One step for each entry and each why it says.
    /// </summary>
    /// <param name="entries">Entries of a record of affected tests, in their order.</param>
    public FlowAffectedSaid Saying(IEnumerable<FlowAffectedTests> entries)
        => With(Work.Each(entries ?? throw new ArgumentNullException(nameof(entries))).SelectMany(FlowAffectedTestsFile.UnknownsOf));

    /// <summary>These and each of <paramref name="whys"/> that was not said, in their order; these themselves where each was.</summary>
    /// <param name="whys">The whys.</param>
    internal FlowAffectedSaid With(IEnumerable<string> whys)
        => Joined(_whys, whys) is var joined && ReferenceEquals(joined, _whys) ? this : new(joined);

    /// <summary>Each why said here and not in <paramref name="before"/>, in the order first said: told by what was said since, where these were made of those.</summary>
    /// <param name="before">The whys said before.</param>
    internal IReadOnlyList<string> Since(FlowAffectedSaid before) => [.. _whys.PutSince(before._whys).Select(why => why.Said)];

    /// <inheritdoc/>
    public IEnumerator<string> GetEnumerator() => _whys.Select(why => why.Said).GetEnumerator();

    /// <inheritdoc/>
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    private static RecordEntries<Why> Joined(RecordEntries<Why> said, IEnumerable<string> whys)
        => said.With([], (whys ?? throw new ArgumentNullException(nameof(whys))).Where(why => said.Of(why) is null).Distinct(StringComparer.Ordinal).Select(why => new Why(why)));

    /// <summary>One why, found by its own words.</summary>
    /// <param name="Said">The why.</param>
    private sealed record Why(string Said) : IRecordEntry
    {
        string IRecordEntry.Id => Said;
    }
}

/// <summary>
/// The run's record of affected tests as a resume reads it for the values a run a release from 0.6.21 to 0.7.2 began made from
/// <c>run.affectedTests</c> (<see cref="Read"/>): each unit of no known giver it holds (<see cref="FlowAffectedTests.Unsourced"/>),
/// by the first entry that holds it - read once where the run resumes, so each record the resume places asks whether it
/// holds any at once (<see cref="Holds"/>), and each value is read in work linear in that value, the record never read again
/// for it: a resume takes work linear in the run.
/// </summary>
public sealed class FlowAffected072
{
    /// <summary>Each unit of no known giver the record holds, by the first entry that holds it.</summary>
    private readonly Dictionary<string, FlowAffectedTests> _holders = new(StringComparer.Ordinal);

    /// <summary>Whether a release from 0.6.21 to 0.7.2 began the run (<see cref="FlowAffectedTestsFile.BeganSchema1"/>).</summary>
    private readonly bool _beganSchema1;

    /// <summary>Reads the record once: each entry, and each unit of no known giver it holds.</summary>
    /// <param name="entries">The entries of the run's record of affected tests, in their order, as the resume read them.</param>
    /// <param name="beganSchema1">Whether a release from 0.6.21 to 0.7.2 began the run, as the record says (<see cref="FlowAffectedTestsFile.BeganSchema1"/>).</param>
    public FlowAffected072(IReadOnlyList<FlowAffectedTests> entries, bool beganSchema1)
    {
        ArgumentNullException.ThrowIfNull(entries);
        _beganSchema1 = beganSchema1;

        foreach (var entry in Work.Each(entries))
        {
            foreach (var unit in Work.Each(entry.Unsourced))
            {
                _holders.TryAdd(unit, entry);
            }
        }
    }

    /// <summary>
    /// Whether a release from 0.6.21 to 0.7.2 began the run (<see cref="FlowAffectedTestsFile.BeganSchema1"/>), for its whole life - though no
    /// entry holds units of no known giver any longer: a record that holds such units is marked so as it is read
    /// (<see cref="FlowAffectedTestsFile.AsWritten"/>), so the mark alone tells. Where it is not, this release began the run
    /// and made every value it reads saying what is not known (<see cref="FlowAffectedTestsFile.ValueOf"/>), and no value is
    /// read again.
    /// </summary>
    public bool Holds => _beganSchema1;

    /// <summary>
    /// <paramref name="kept"/>, what a group's record kept - its use's inputs, or its output, an object - with each value in
    /// it that a run a release from 0.6.21 to 0.7.2 began made from <c>run.affectedTests</c>, wherever <paramref name="place"/> says one
    /// sits (<see cref="WorkflowValidator.AffectedKept"/>) - a member of it by its name, and inside that a member, each item,
    /// or the value itself a unit, at any depth - read as this release reads that record
    /// (<see cref="FlowAffectedTestsFile.ValueOf"/>). That release made each list
    /// of it a flat list of the units its record kept, saying nothing of who gave each: in such a list each unit an entry
    /// of no known giver holds is in its place that entry's object saying why which tests they select is not known
    /// (<see cref="FlowAffectedTestsFile.UnknownOf"/>), each entry once, where the first of its units stood, and a unit
    /// standing alone is its entry's object; each text no entry holds as a unit of no known giver may be a unit it kept
    /// then - that release replaced an entry whole on a later visit of its key, and both releases remove one where its step
    /// is skipped - or a name this release made, which no reading tells apart: the object saying so
    /// (<see cref="FlowAffectedTestsFile.UnknownOfGone"/>), once, where the first of them stood; anything else is kept as it
    /// is. While the record holds such units, every list this release makes from it says what is not known, so a list that
    /// says nothing of it was made by that release, or by this one after no entry held such units any longer: either may
    /// hold a unit that release kept. That is read for the run's whole life, the record marking the run as one that release
    /// began (<see cref="Holds"/>), though no entry holds such units any longer. So a filter that reads such a list - the value itself, or one a
    /// member of it holds - runs every leg whole, saying why (<see cref="FlowAffectedTestsFile.Read"/>), never given those
    /// units as an agent's names. A list that already says what is not known - this release made it - is kept as it is, and
    /// where the run is not one that release began the value is answered untouched. One walk along the places, a step for each
    /// member and each item it goes through, the value read in place.
    /// </summary>
    /// <param name="kept">What the group's record kept, an object, a copy the caller owns; null where it kept none.</param>
    /// <param name="place">The place of it, an object whose members hold the values made from <c>run.affectedTests</c>; null where none does.</param>
    /// <returns><paramref name="kept"/>, read in place.</returns>
    public JsonNode? Read(JsonNode? kept, WorkflowValidator.AffectedPlace? place)
    {
        if (kept is not JsonObject value || place is null || !Holds)
        {
            return kept;
        }

        var pending = new Stack<(JsonNode Value, WorkflowValidator.AffectedPlace Place)>([(value, place)]);

        while (pending.TryPop(out var at))
        {
            switch (at.Value)
            {
                case JsonObject inner:
                    ReadMembers(inner, at.Place, pending);
                    break;

                case JsonArray list when at.Place.Items is { } items:
                    ReadList(list, items, pending);
                    break;
            }
        }

        return kept;
    }

    /// <summary>
    /// Reads each member of <paramref name="value"/> in place at its place in <paramref name="place"/> (<see cref="Read"/>):
    /// one standing alone where a unit may is its object (<see cref="Told"/>); every other is read on at its place. One step
    /// for each member.
    /// </summary>
    private void ReadMembers(JsonObject value, WorkflowValidator.AffectedPlace place, Stack<(JsonNode Value, WorkflowValidator.AffectedPlace Place)> pending)
    {
        // The members as they stood: one read as its object is written over in the walk.
        foreach (var (name, member) in Work.Each(value).ToList())
        {
            if (member is null || place.Member(name) is not { } under)
            {
                continue;
            }

            if (Told(member, under) is { } told)
            {
                value[name] = told;
            }
            else
            {
                pending.Push((member, under));
            }
        }
    }

    /// <summary>
    /// Reads <paramref name="list"/> in place, each item at <paramref name="items"/> (<see cref="Read"/>): where an item may
    /// be a unit, each unit of no known giver it holds is its entry's object, each entry once, where the first of its units
    /// stood, and each text no entry holds as such, which may be a unit it kept, the object saying so, once, where the
    /// first of them stood (<see cref="FlowAffectedTestsFile.UnknownObjectOf"/>)
    /// - unless the list already says what is not known: this release made it, and it is kept as it is; every other item
    /// is read on at its place. One step for each item.
    /// </summary>
    private void ReadList(JsonArray list, WorkflowValidator.AffectedPlace items, Stack<(JsonNode Value, WorkflowValidator.AffectedPlace Place)> pending)
    {
        if (!items.Unit)
        {
            foreach (var item in Work.Each(list))
            {
                if (item is not null)
                {
                    pending.Push((item, items));
                }
            }

            return;
        }

        var was = Work.Each(list).ToList();

        // A list that already says what is not known, this release made: kept as it is. Only an object of that shape says it
        // (FlowAffectedTestsFile.UnknownIn): one that merely holds the member is read as any other item.
        if (was.Any(item => FlowAffectedTestsFile.UnknownIn(item) is not null))
        {
            return;
        }

        var told = new HashSet<FlowAffectedTests>(ReferenceEqualityComparer.Instance);
        var gone = false;
        list.Clear();

        foreach (var item in was)
        {
            if (item is JsonValue value && value.TryGetValue<string>(out var unit))
            {
                // A unit that release kept: its entry's object, each entry once; a text no entry holds as such, which may be
                // one, the object saying so, once.
                var holder = _holders.GetValueOrDefault(unit);

                if (holder is not null ? told.Add(holder) : !gone)
                {
                    gone |= holder is null;
                    list.Add(FlowAffectedTestsFile.UnknownObjectOf(holder));
                }

                continue;
            }

            list.Add(item);

            if (item is not null)
            {
                pending.Push((item, items));
            }
        }
    }

    /// <summary>
    /// <paramref name="value"/>'s object where it is a text standing alone at a place where a unit may
    /// (<see cref="WorkflowValidator.AffectedPlace.Unit"/>), which may be a unit a release from 0.6.21 to 0.7.2 kept: its entry's, or, where
    /// no entry holds it as such, the one saying it may be one (<see cref="FlowAffectedTestsFile.UnknownObjectOf"/>); else
    /// <see langword="null"/>.
    /// </summary>
    private JsonObject? Told(JsonNode value, WorkflowValidator.AffectedPlace place)
        => place.Unit && value is JsonValue alone && alone.TryGetValue<string>(out var unit) ? FlowAffectedTestsFile.UnknownObjectOf(_holders.GetValueOrDefault(unit)) : null;
}

/// <summary>
/// The run's record of affected tests read together, for a step that runs what its work items kept (<c>filterFrom:
/// items</c>): asked of each leg it runs (<see cref="Of"/>). Made by <see cref="FlowAffectedTestsFile.Together"/> - or,
/// of the entries that hold units of no known giver alone and what else the step's filter read as not known, each leg
/// whole for them, for a step whose filter yields what is not known (<see cref="FlowAffectedTestsFile.Unsourced"/>).
/// </summary>
/// <param name="Entries">The record's entries, in their order.</param>
public sealed record FlowAffectedTogether(IReadOnlyList<FlowAffectedTests> Entries)
{
    /// <summary>
    /// Why which tests the value a step's filter read holds is not known, each it read that no entry among
    /// <see cref="Entries"/> says (<see cref="FlowAffectedTestsFile.Read"/>) - that it may hold units an earlier release kept
    /// which no entry holds as such (<see cref="FlowAffectedTestsFile.UnknownOfGone"/>), or a why the run's record has said
    /// of an entry, one removed since among them (<see cref="FlowAffectedSaid"/>, <see cref="FlowAffectedTestsFile.UnknownsOf"/>):
    /// that its step ran every test of its legs, or what the filter that kept it read - each once: every leg runs whole for
    /// them too, each said after the entries (<see cref="Of"/>). Set by <see cref="FlowAffectedTestsFile.Unsourced"/> alone.
    /// </summary>
    public IReadOnlyList<string> Unknown { get; init; } = [];

    /// <summary>
    /// Whether no leg could run anything: no entry names a unit for every leg, holds one of no known giver, says its step
    /// ran every test of its legs (<see cref="FlowAffectedTests.RanWhole"/>), or chose leg by leg - so whatever legs the step
    /// runs, each would run none, and the step is skipped as a filter that reads no unit is.
    /// </summary>
    public bool HoldsNothing => Entries.All(entry => entry.Everywhere.Count == 0 && entry.Filters.Count == 0 && entry.Unsourced.Count == 0 && entry.RanWhole.Count == 0 && entry.Legs is null);

    /// <summary>
    /// What <paramref name="leg"/> runs: every test of it, where a work item's choice ran it whole or one that owes a choice
    /// leg by leg holds none for it now - its step's leg ended before it chose, was never one of the step's legs, or the
    /// newest visit of its steps owes it one - or where an entry holds units of no known giver, a record of a release from
    /// 0.6.21 to 0.7.2 (<see cref="FlowAffectedTests.Unsourced"/>), or says its step ran every test of its legs - it was
    /// given no filter, its filterWhen read false or it giving none, a work item's step whose units are its changes' among
    /// them, or what its filter read is not known (<see cref="FlowAffectedTests.RanWhole"/>) - for what it needs on any leg
    /// is not known then, saying which and why (<see cref="FlowAffectedTests.WholeOnSaid"/>), each entry once in the
    /// record's order, and after them each why the step's own filter read that no entry
    /// says (<see cref="Unknown"/>); a step's filter's units, kept under the key it filled, are given by their names and filters alone,
    /// whatever its legs listed of them (<see cref="FlowAffectedTests.Legs"/>); else the units of its listing each work
    /// item's choice holds on it - not those its runner listed for a name or under
    /// a filter as written, which come back as the names and the filters given every leg - every entry's names for every
    /// leg, and every entry's filters as a person wrote them, each once in that order: three lists, for a unit kept is found
    /// by its listing's key, a name given every leg as a unit's or a test's name, and a filter as written is given its runner
    /// to list what it selects, which the test service holds apart (<see cref="Testing.Affected.AffectedTests.Kept"/>). None
    /// where nothing was kept for it.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    public Testing.Affected.AffectedTogether Of(string leg)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);

        var whole = new List<string>();
        var units = new List<string>();
        var named = new List<string>();
        var filters = new List<string>();

        foreach (var entry in Entries)
        {
            named.AddRange(entry.Everywhere);
            filters.AddRange(entry.Filters);

            if (entry.Unsourced.Count > 0)
            {
                whole.Add($"{FlowAffectedTests.UnsourcedSaid($"{entry.Said}'s")}, so none is given its runner, and what it needs there is not known");
            }

            // Where the entry leaves the leg whole - its step ran every test of its legs, or its item's choice ran the leg
            // whole or holds none for it now - each why, said by the entry; else what its item's choice holds on it.
            var chosen = entry.ChoiceOf(leg);

            if (entry.WholeOnSaid(chosen) is [_, ..] at)
            {
                whole.AddRange(at);
            }
            else if (entry.Unsourced.Count == 0 && entry.Chosen && chosen is not null)
            {
                units.AddRange(chosen.Units.Where(unit => unit.Source is not (Testing.Affected.AffectedSources.Named or Testing.Affected.AffectedSources.Filter)).Select(unit => unit.Name));
            }
        }

        whole.AddRange(Unknown.Select(why => $"its filter read that {why}"));

        return whole.Count > 0
            ? new([], [], ReportText.Apart(whole))
            : new([.. units.Distinct(StringComparer.Ordinal)], [.. named.Distinct(StringComparer.Ordinal)], null) { Filters = [.. filters.Distinct(StringComparer.Ordinal)] };
    }
}

/// <summary>
/// One entry of the run's record of affected tests: a step's filter's units under the key it names, or a work item's
/// choice leg by leg under the item. Read as releases 0.6.21 to 0.7.2 wrote it - a key, units, who and when - with what a record of
/// schema 2 adds left at its default.
/// </summary>
/// <param name="Key">
/// What the entry is kept under: the key the step that kept its filter's units names - in the shipped flow, the work item's
/// name - or, for a work item's choice, the item (<see cref="Item"/>).
/// </param>
/// <param name="Units">
/// The names a step's filter read where it is an expression - an agent's - given to every leg and found in each one's
/// listing, each once, in the order its filter read them; none where it ran none or its filter is written out as a list
/// (<see cref="FlowAffectedTests.Filters"/>), none of a work item's choice, whose named units are <see cref="FlowAffectedTests.Named"/>,
/// and none once read from a record of a release from 0.6.21 to 0.7.2, whose units are of no known giver (<see cref="FlowAffectedTests.Unsourced"/>).
/// </param>
/// <param name="By">The instance that kept them last.</param>
/// <param name="At">When it kept them last.</param>
public sealed record FlowAffectedTests(
    string Key,
    IReadOnlyList<string> Units,
    string By,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At) : IRecordEntry
{
    /// <summary>Its record holds it once under its key.</summary>
    string IRecordEntry.Id => Key;

    /// <summary>
    /// The work item it is of - the instance that first carried it, so two items of one name never share a choice: the
    /// item whose choice it is, or the item of the step whose filter's units it keeps under the key that step filled - of
    /// an entry a record of a release from 0.6.21 to 0.7.2 kept, which says no owner, the item of the step its
    /// <see cref="By"/> names (<see cref="FlowAffectedTestsFile.AsWritten"/>); <see langword="null"/> for a step of no work
    /// item's. It says the item as it was when it was kept: whose units it holds is the item that one is one with as the
    /// run's steps read it now (<see cref="OwnerAmong"/>). An entry holds one owner's units (<see cref="IsOf"/>): no join
    /// takes another owner's in, so no two items ever share an entry, and the gate's red proof credits each with its own
    /// alone.
    /// </summary>
    public string? Item { get; init; }

    /// <summary>
    /// Whose units it holds as <paramref name="items"/> read the run's steps now: the work item its <see cref="Item"/> is one
    /// with (<see cref="FlowItems.ItemOf"/>) - where a later visit's item could not be told from earlier items, they are
    /// one item since, the instance the run made first standing for all of them, and so an entry one of them kept is that
    /// one item's; <see langword="null"/> for an entry of steps of no work item.
    /// </summary>
    /// <param name="items">The run's work items, as its steps read them now.</param>
    public string? OwnerAmong(FlowItems items)
    {
        ArgumentNullException.ThrowIfNull(items);

        return Item is { } item ? items.ItemOf(item) : null;
    }

    /// <summary>
    /// The instances of the run whose record holds it, which its work item and its key are said by (<see cref="Said"/>);
    /// <see langword="null"/> where every id is its own spelling: an entry no run holds yet - one a runner answered - or one
    /// of a run an earlier release began. Never written: the record keeps ids.
    /// </summary>
    internal FlowInstanceTree? Ids { get; private init; }

    /// <summary>
    /// It as an entry of the run <paramref name="ids"/> are the instances of, said by their spellings - as the run's record
    /// holds every entry it reads (<see cref="FlowAffectedTestsFile.AsWritten"/>) and is given (<see cref="FlowAffectedEntries.Put"/>).
    /// Itself where the run's ids are their own spellings.
    /// </summary>
    /// <param name="ids">The run's instances.</param>
    internal FlowAffectedTests Among(FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(ids);

        return !ids.Keyed || ReferenceEquals(Ids, ids) ? this : this with { Ids = ids };
    }

    /// <summary>
    /// How its key is said: the key a step filled, or, of one kept under an instance - a work item's choice, or the units a
    /// check of a step of no work item named - that instance by its spelling. An entry kept under an instance's key is said
    /// only once it is held among the run's instances (<see cref="Among"/>), which alone spell it.
    /// </summary>
    /// <exception cref="InvalidOperationException">It is kept under an instance's key, and no run's instances hold it.</exception>
    [JsonIgnore]
    public string KeySaid => Ids?.Said(Key)
        ?? (FlowInstanceId.IsKey(Key) ? throw new InvalidOperationException($"the entry '{Key}' is kept under an instance's key, and is said only among the instances of its run.") : Key);

    /// <summary>
    /// Whether it holds the units of a step of <paramref name="item"/> - a work item, or none - as <paramref name="items"/>
    /// read the run's steps now (<see cref="OwnerAmong"/>): the one rule that an entry holds one owner's units, which every
    /// join keeps - a later visit (<see cref="With"/>) and the units a check named (<see cref="Naming"/>) join only an entry
    /// of their own owner, the run's record keeps nothing under a key another owner's entry holds
    /// (<c>FlowCoordinator.Join</c>), a step its <c>when</c> skips takes out only an entry of its own owner, and the red
    /// proof tells another item's entries from its own. What reads an item's entries finds them by their owner instead
    /// (<see cref="FlowAffectedEntries.Of"/>).
    /// </summary>
    /// <param name="item">The work item a step is of, by any instance that carries it; <see langword="null"/> for a step of none.</param>
    /// <param name="items">The run's work items, as its steps read them now.</param>
    public bool IsOf(string? item, FlowItems items)
        => string.Equals(OwnerAmong(items), item is null ? null : items.ItemOf(item), StringComparison.Ordinal);

    /// <summary>Why units of <paramref name="owner"/> cannot join it: another owner's units are never joined to its (<see cref="IsOf"/>).</summary>
    /// <param name="owner">The work item of the units it was handed; <see langword="null"/> for a step of none.</param>
    /// <param name="items">The run's work items, as its steps read them now.</param>
    /// <param name="parameter">The parameter that handed them.</param>
    private ArgumentException Another(string? owner, FlowItems items, string parameter)
        => new($"the entry '{KeySaid}' holds the units of {(OwnerAmong(items) is { } own ? $"work item '{items.Ids.Said(own)}'" : "steps of no work item")}, and those of {(owner is null ? "a step of no work item" : $"work item '{items.Ids.Said(items.ItemOf(owner) ?? owner)}'")} are never joined to them", parameter);

    /// <summary>
    /// Whether it is a work item's choice, kept under the item itself (<see cref="Item"/>), rather than a step's filter's
    /// units kept under the key the step filled: the one owner of which of the two an entry is.
    /// </summary>
    [JsonIgnore]
    public bool Chosen => Item is { } item && string.Equals(Key, item, StringComparison.Ordinal);

    /// <summary>
    /// Where in the run's own order it was kept last, as it stands: a count, never a clock, which says seconds alone - so of
    /// two that stand under one key, the record's and one a step's own record holds because no write of the record did
    /// (<see cref="FlowStepRecord.Keeping"/>), or one a skip took out (<see cref="FlowStepRecord.TookOut"/>), which is the
    /// later is always known. 0 in an entry a release from 0.6.21 to 0.7.2 kept, which every other is later than; left out then.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long KeptIn { get; init; }

    /// <summary>The item's name as the step's <c>affected</c> filled it, for a reader; never a key. <see langword="null"/> where none was given.</summary>
    public string? Name { get; init; }

    /// <summary>
    /// The units named for the work item - by its plan, its builder, or a check - each once, in the order first named: given
    /// to every leg where the run's work items run together, beside each leg's choice, so a unit a check named after the
    /// item's last test step still runs.
    /// </summary>
    public IReadOnlyList<Testing.Affected.AffectedNamed> Named { get; init; } = [];

    /// <summary>
    /// The filter a person wrote out as a list in the flow configuration for the step that kept it - under
    /// <c>filterFrom: named</c>, or <c>both</c> for a work item's choice - each once, in the order written: given to every leg
    /// as written where the run's work items run together, its runner listing what it selects, and never found in a listing
    /// as a name. Never one a record of a release from 0.6.21 to 0.7.2 kept, which does not say who wrote it (<see cref="Unsourced"/>).
    /// </summary>
    public IReadOnlyList<string> Filters { get; init; } = [];

    /// <summary>
    /// The units a record of a release from 0.6.21 to 0.7.2 kept in it, each once in the order kept (<see cref="FlowAffectedTestsFile.AsWritten"/>):
    /// that release kept a step's filter written out as a list - a person's - among its units, beside the names its
    /// expression yielded - an agent's - and said nothing of who gave each, so none is read as either. None is given a runner,
    /// as its filter or as a name, none reaches <c>run.affectedTests</c>, and a step that runs the run's work items together,
    /// or whose filter reads <c>run.affectedTests</c>, runs every leg whole for the entry, for what it needs is not known
    /// (<see cref="FlowAffectedTogether.Of"/>, <see cref="FlowAffectedTestsFile.Unsourced"/>); kept, and never fewer, for a
    /// reader. None in an entry this build kept alone.
    /// </summary>
    public IReadOnlyList<string> Unsourced { get; init; } = [];

    /// <summary>
    /// Why which tests the filter of the step that kept it read is not known, each it read, once, in the order read
    /// (<see cref="FlowAffectedTestsFile.Read"/>): that step ran every leg whole for them, and so does a step that runs the
    /// run's work items together for the entry, saying why (<see cref="FlowAffectedTogether.Of"/>), and
    /// <c>run.affectedTests</c> says each again where the entry stands (<see cref="FlowAffectedTestsFile.ValueOf"/>) - kept
    /// with the entry, so every reader of the record reads it as the step ran it, though the entry whose units it read is
    /// removed later. None where its filter read what it selects.
    /// </summary>
    public IReadOnlyList<string> Unknown { get; init; } = [];

    /// <summary>
    /// Why the step that kept it was given no filter, so it ran every test of its legs - of a step that keeps its filter's
    /// units under the key it filled, its filterWhen read false (<see cref="FilterWhenFalse"/>), or it gives none, its
    /// filterFrom filled to named (<see cref="NoFilter"/>); of a work item's choice, its step whose units are the item's
    /// changes' had its filterWhen read false (<see cref="FilterWhenFalse"/>), and asked nothing of them: kept with the entry
    /// before anything of the step runs, so the gate runs every leg whole for it as it ran (<see cref="RanWhole"/>). Null
    /// where its filter was read, or its item's changes asked.
    /// </summary>
    public string? Unfiltered { get; init; }

    /// <summary>Why a step was given no filter, and asked nothing of its item's changes, where its filterWhen read false (<see cref="Unfiltered"/>).</summary>
    public const string FilterWhenFalse = "its filterWhen read false";

    /// <summary>Why a step that keeps its filter's units was given no filter where it gives none (<see cref="Unfiltered"/>).</summary>
    public const string NoFilter = "it gives no filter";

    /// <summary>
    /// Why the step that kept it ran every test of its legs, each once in order: it was given no filter
    /// (<see cref="Unfiltered"/>), then each why what its filter read is not known (<see cref="Unknown"/>) - the one list of
    /// them, which every reader words from: as a clause of the entry (<see cref="RanWhole"/>), and as
    /// <c>run.affectedTests</c> says it (<see cref="FlowAffectedTestsFile.UnknownsOf"/>). None where its step ran what its
    /// filter gave it, or what its item's changes chose.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<FlowAffectedWholeReason> RanWholeBecause
        => [.. Unfiltered is { } why ? [new FlowAffectedWholeReason(why, FilterRead: false)] : (IEnumerable<FlowAffectedWholeReason>)[], .. Unknown.Select(read => new FlowAffectedWholeReason(read, FilterRead: true))];

    /// <summary>
    /// Why the step that kept it ran every test of its legs, each once in order, as a clause of it
    /// (<see cref="RanWholeBecause"/>, <see cref="FlowAffectedWholeReason.Clause"/>) - the one reading of whether it did,
    /// which every reader of it asks: a step that runs the run's work items together runs every leg whole for it, saying
    /// each (<see cref="FlowAffectedTogether.Of"/>, <see cref="FlowAffectedTogether.HoldsNothing"/>), its text says each
    /// (<see cref="Told"/>), and the gate's red proof reads it as having selected every test of each leg its step ran whole -
    /// kept as that leg's choice (<see cref="Legs"/>) - and its selection of a test of any other leg as not known. None where
    /// its step ran what its filter gave it, or what its item's changes chose.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string> RanWhole => [.. RanWholeBecause.Select(reason => reason.Clause)];

    /// <summary>
    /// Its choice of <paramref name="leg"/>, as its legs keep it (<see cref="Legs"/>); <see langword="null"/> where it keeps
    /// none - what <see cref="WholeOn"/> is asked of.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    public Testing.Affected.AffectedLeg? ChoiceOf(string leg) => Legs?.FirstOrDefault(chosen => string.Equals(chosen.Leg, leg, StringComparison.Ordinal));

    /// <summary>
    /// Why the run's gate runs a leg whole for it, each a clause said after its own name (<see cref="WholeOnSaid"/>), given
    /// its choice of that leg (<paramref name="chosen"/>, <see cref="ChoiceOf"/>): its step ran every test of its legs
    /// (<see cref="RanWhole"/>) - given no filter, or what its filter read not known - so what it needs on any leg is not
    /// known; else, of its work item's choice leg by leg (<see cref="Chosen"/>), that it keeps none on the leg - its step's
    /// leg ended before it chose, or was never one of its legs - ran the leg whole, or owes the leg a choice for its newest
    /// changes (<see cref="Testing.Affected.AffectedLeg.Owed"/>). None where it chose units of the leg, keeps units of no
    /// known giver - said apart, of the whole record (<see cref="Unsourced"/>) - or keeps a step's filter's units, given by
    /// their names and filters alone. The one rule of it, which the gate reads (<see cref="FlowAffectedTogether.Of"/>) and
    /// the red proof of any step reads too: a test of a leg it leaves whole that it did not select is one whether it
    /// selected is not known, for this reason (<c>RedProof</c>). Each clause names the leg, so it reads the same wherever it
    /// is said.
    /// </summary>
    /// <param name="chosen">Its choice of the leg; <see langword="null"/> where it keeps none.</param>
    public IReadOnlyList<string> WholeOn(Testing.Affected.AffectedLeg? chosen)
    {
        if (RanWhole is [_, ..] whole)
        {
            return [.. whole.Select(why => $"ran every test of its legs: {why}")];
        }

        if (Unsourced.Count > 0 || !Chosen || Legs is null)
        {
            return [];
        }

        return chosen is null ? ["kept no choice of units on the leg, so what it needs there is not known"]
            : chosen.Whole ? [$"ran the leg whole: {chosen.WholeBecause}"]
            : chosen.Owed ? ["owes the leg a choice for its newest changes, so what it needs there now is not known"]
            : [];
    }

    /// <summary>
    /// Why the run's gate runs a leg whole for it (<see cref="WholeOn"/>), each clause said after its own name
    /// (<see cref="Said"/>): the one wording of it, the gate's line's (<see cref="FlowAffectedTogether.Of"/>) and a red
    /// proof's (<c>RedProof</c>) alike.
    /// </summary>
    /// <param name="chosen">Its choice of the leg; <see langword="null"/> where it keeps none.</param>
    public IReadOnlyList<string> WholeOnSaid(Testing.Affected.AffectedLeg? chosen) => [.. WholeOn(chosen).Select(why => $"{Said} {why}")];

    /// <summary>
    /// Why units of no known giver (<see cref="Unsourced"/>) are read as neither a person's filter nor an agent's names - the
    /// one wording of it, whatever reads it.
    /// </summary>
    /// <param name="whose">Whose units they are, as a possessive: <c>its</c>, or an entry's or a work item's said so.</param>
    public static string UnsourcedSaid(string whose)
        => $"a release from 0.6.21 to 0.7.2 kept {whose} units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded";

    /// <summary>
    /// What each leg of the item's test steps chose, merged visit by visit and never shrunk - a unit once chosen stays, and a
    /// leg once run whole stays whole - each leg once, in the order first chosen, one the newest visit owes a choice marked so
    /// (<see cref="Testing.Affected.AffectedLeg.Owed"/>) until a later answer chooses on it; <c>[]</c> where the item's step
    /// chose on no leg yet - kept so as its step starts, so one that ends before it answers leaves every leg owed. Of a
    /// step's filter's units kept under the key it filled, the same shape: what each leg's listing held of the names its
    /// expression read and of a filter as a person wrote it beside them, as each line kept it, and each leg its step ran
    /// whole as that leg's whole choice (<see cref="RanWhole"/>), so the gate reads what it selected as it reads a choice; a
    /// reader that gives the run's work items together takes such an entry by the names
    /// and the filters it gives every leg, which come back to each leg's listing (<see cref="FlowAffectedTogether.Of"/>).
    /// <see langword="null"/> where no leg owes a choice: a step's filter's units no leg listed - a filter as a person wrote
    /// it, given its runner as written - or none yet; an item whose changes reach nothing on any leg; and an item no step
    /// has asked of yet (<see cref="Unasked"/>).
    /// </summary>
    public IReadOnlyList<Testing.Affected.AffectedLeg>? Legs { get; init; }

    /// <summary>
    /// Whether it is a work item's entry no test step of the item has asked of its changes yet: made to keep the units a check
    /// named for it (<c>KeepNamed</c>) - under <c>filterFrom: named</c>, or before the item's step asks - so it says nothing
    /// of what its changes reach. The item's first ask makes it false.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unasked { get; init; }

    /// <summary>Each change of the item the graph read in full that reaches no test, with what it reached, as its newest ask said: what the checks judge.</summary>
    public IReadOnlyList<Testing.Affected.AffectedUntested> Untested { get; init; } = [];

    /// <summary>
    /// The units named for the item that no leg's listing holds, as a unit's name or a test's - named, and run nowhere - in
    /// the order named: the record and the run's report say each, never the legs' notes alone.
    /// </summary>
    public IReadOnlyList<string> Nowhere { get; init; } = [];

    /// <summary>
    /// How each unit the item's test steps chose came out in the newest of them that ran it - or each leg, where one ran it
    /// whole - with each test of it its run named red and what that step's proof made of it, the newest last: what the gate
    /// reads as the item's own result of a test it selected (<see cref="RanOf"/>). A step of the item given its filter's
    /// units keeps how each came out on each leg in the entry it keeps them in, under the key it filled. Merged by leg and
    /// unit, the newest's kept and never fewer. None in a record of schema 1, which releases 0.6.21 to 0.7.2 wrote.
    /// </summary>
    public IReadOnlyList<FlowAffectedRan> Ran { get; init; } = [];

    /// <summary>
    /// What the reports of each leg's run in the item's test steps said of each test - once for the leg's run, whatever
    /// number of units it ran, the leg run whole, or the leg run under a filter as a person wrote it, by the place its
    /// results share (<see cref="FlowAffectedReported.Order"/>): how a test of a unit that came out passed came out itself,
    /// and what such a filter selected (<see cref="RanOf"/>, <see cref="FlowAffectedResults.UnderFilter"/>). Each kept while a
    /// result of its run is. None in a record no release kept them in.
    /// </summary>
    public IReadOnlyList<FlowAffectedReported> Reported { get; init; } = [];

    /// <summary>
    /// Each test a leg's run in the item's test steps named red that no unit it ran holds, with what that step's proof made
    /// of it - once for the leg's run, by the place its results share (<see cref="FlowAffectedUnplaced.Order"/>), never
    /// copied into each unit's result: every result of that run reads each as one its run named red
    /// (<see cref="RanOf"/>, <see cref="FlowAffectedResults.PassedOn"/>). Each kept while a result of its run is. None in a
    /// record no release kept them in.
    /// </summary>
    public IReadOnlyList<FlowAffectedUnplaced> Unplaced { get; init; } = [];

    /// <summary>Every unit it gives every leg: its filter's units, then those named for its item, each once.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Everywhere => [.. Units.Concat(Named.Select(named => named.Unit)).Distinct(StringComparer.Ordinal)];

    /// <summary>How a leg's line names it: the work item, by its name where it has one, or the key a step kept units under.</summary>
    [JsonIgnore]
    public string Said => Chosen ? ItemSaid(KeySaid, Name) : $"'{KeySaid}'";

    /// <summary>
    /// Its work item's name as a step of the item filled its <c>affected</c>, for a reader: its choice's <see cref="Name"/>,
    /// or the key a step of the item kept its filter's units under, which is that fill; <see langword="null"/> for a step
    /// of no work item's, and where none was given.
    /// </summary>
    [JsonIgnore]
    public string? ItemName => Chosen ? Name : Item is null ? null : Key;

    /// <summary>How a work item is said: by its name where it has one, and the instance that first carried it.</summary>
    /// <param name="item">The item's instance, by its spelling (<see cref="FlowInstanceTree.Spelt"/>).</param>
    /// <param name="name">Its name; null where it has none.</param>
    public static string ItemSaid(string item, string? name) => name is { Length: > 0 } ? $"work item '{name}' ({item})" : $"work item '{item}'";

    /// <summary>
    /// The units a check named for the work item of which some leg's runner listed a unit that only the name chose - no
    /// change did - each once in the order named, and whether such a unit came out red in any run of the item's: what failed is a
    /// test the codebase graph missed (<see cref="Missed"/>), and any other ran besides what it chose (<see cref="Besides"/>), for that a
    /// check named a test says nothing of whether it comes to the change. Held like with like: the name to the unit of the leg's listing it was found in
    /// (<see cref="Testing.Affected.AffectedLeg.NamedUnits"/>), and that to what chose it. A name no listing holds ran
    /// nowhere, and is no miss; one of which
    /// that is not known is said nowhere here. None where no leg chose yet, a leg ran whole, or the newest visit owes a
    /// leg a choice, for what the graph chose there is not known. Linear: each leg's units and names read once.
    /// </summary>
    [JsonIgnore]
    private IReadOnlyList<(string Unit, bool Red)> NamedAlone
    {
        get
        {
            if (Legs is not [_, ..] legs || legs.Any(leg => leg.Whole || leg.Owed))
            {
                return [];
            }

            var alone = new Dictionary<string, bool>(StringComparer.Ordinal);
            var red = Ran.Where(ran => ran.Unit is not null && ran.WasRed).Select(ran => (ran.Leg, Unit: ran.Unit!)).ToHashSet();

            foreach (var leg in legs)
            {
                var byNameAlone = leg.Units.Where(unit => unit.Source == Testing.Affected.AffectedSources.Named).Select(unit => unit.Name).ToHashSet(StringComparer.Ordinal);

                foreach (var named in leg.NamedUnits)
                {
                    var chose = named.Chose.Where(byNameAlone.Contains).ToList();

                    if (chose.Count > 0)
                    {
                        alone[named.Unit] = alone.GetValueOrDefault(named.Unit) || chose.Any(unit => red.Contains((leg.Leg, unit)));
                    }
                }
            }

            return [.. Named.Where(named => named.By == Testing.Affected.AffectedNamers.Check).Select(named => named.Unit).Distinct(StringComparer.Ordinal).Where(alone.ContainsKey).Select(unit => (unit, alone[unit]))];
        }
    }

    /// <summary>The units a check named, no change chose, and a run of the item's named red: what the codebase graph missed (<see cref="NamedAlone"/>).</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Missed => [.. NamedAlone.Where(named => named.Red).Select(named => named.Unit)];

    /// <summary>The units a check named, no change chose, and no run of the item's named red: run besides what the codebase graph chose (<see cref="NamedAlone"/>).</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Besides => [.. NamedAlone.Where(named => !named.Red).Select(named => named.Unit)];

    /// <summary>
    /// What it says, whole, for a reader of the run - a review of its work item, the self-audit: the units it gives every
    /// leg, and those named for its item with who named each; why its step ran every test of its legs
    /// (<see cref="RanWhole"/>); what each leg chose (<see cref="Testing.Affected.AffectedLeg.Describe"/>)
    /// with each doubt and why, or that its item owes a choice there or none at all; each change the graph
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

        if (Filters.Count > 0)
        {
            said.Add($"given every leg as a person wrote its filter: {string.Join(", ", Filters)}");
        }

        if (Unsourced.Count > 0)
        {
            said.Add($"{UnsourcedSaid("its")}, so none is given a runner, and every leg runs whole at the gate: {string.Join(", ", Unsourced)}");
        }

        if (RanWhole is [_, ..] whole)
        {
            said.Add($"its step ran every test of its legs, and every leg runs whole at the gate: {Output.ReportText.Clauses(whole)}");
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
                said.Add("no leg owes it a choice: its changes reach no test");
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
            }

            // What could not be told chooses no test on any leg: each said once, whichever legs keep it.
            said.AddRange((Legs ?? []).SelectMany(leg => leg.Doubts).Where(doubt => !doubt.Unbounded).Select(doubt => doubt.Kind == Codebase.GraphAffectedDoubts.Lacking ? doubt.Why : $"chose no test for {doubt.Said}").Distinct(StringComparer.Ordinal));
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
    /// what the later visit knows. Every unit and every name stays, and every why its filter read was not known
    /// (<see cref="Unknown"/>), each once in the order first kept, and why a visit was given no filter, the newest's
    /// (<see cref="Unfiltered"/>); each leg the later
    /// visit chose on is joined to the newest choice (<see cref="Joined(Testing.Affected.AffectedLeg, Testing.Affected.AffectedLeg)"/>),
    /// and owes nothing; each leg it did not choose on - it owes every leg as its step starts (<c>[]</c>), and a leg that
    /// ended before it chose is missing from its answer - keeps what earlier visits chose, for the record, and is owed
    /// (<see cref="Testing.Affected.AffectedLeg.Owed"/>): the item's changes grew since, and what they need there is not
    /// known, so the run's gate runs it whole until a later answer chooses on it. Where the later visit owes no leg a
    /// choice - its item's changes reach nothing, asked of every change the item made - no leg is owed, and an entry that
    /// holds no leg's choice yet owes none either, for nothing chosen is lost. Whether it was ever asked is the asked one's;
    /// what is untested, and what ran nowhere, are the newest's; who kept it and when, the newest's; whose units it holds,
    /// its own, as <paramref name="items"/> read the run's steps now, for a later visit of another owner's is refused
    /// (<see cref="IsOf"/>), and the item said as the later visit said it. Linear in its legs.
    /// </summary>
    /// <param name="later">The same entry as a later visit of its own owner keeps it.</param>
    /// <param name="items">The run's work items, as its steps read them now.</param>
    /// <exception cref="ArgumentException"><paramref name="later"/> holds another owner's units.</exception>
    public FlowAffectedTests With(FlowAffectedTests later, FlowItems items)
    {
        ArgumentNullException.ThrowIfNull(later);
        ArgumentNullException.ThrowIfNull(items);

        if (!IsOf(later.Item, items))
        {
            throw Another(later.Item, items, nameof(later));
        }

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

        // Each result by its leg and its unit, the later visit's read once; and what an earlier run's reports said, and the red
        // tests it named that no unit of it holds, kept while a result of that run is.
        var ranLater = later.Ran.Select(ran => (ran.Leg, ran.Unit, ran.Filtered)).ToHashSet();
        var wasRed = Ran.Where(earlier => earlier.WasRed).Select(earlier => (earlier.Leg, earlier.Unit, earlier.Filtered)).ToHashSet();
        var ranEarlier = Ran.Where(earlier => !ranLater.Contains((earlier.Leg, earlier.Unit, earlier.Filtered))).ToList();
        var runsKept = ranEarlier.Select(ran => (ran.Leg, ran.Order)).ToHashSet();

        return later with
        {
            Units = [.. Units.Concat(later.Units).Distinct(StringComparer.Ordinal)],
            Filters = [.. Filters.Concat(later.Filters).Distinct(StringComparer.Ordinal)],
            Unsourced = [.. Unsourced.Concat(later.Unsourced).Distinct(StringComparer.Ordinal)],
            Unknown = [.. Unknown.Concat(later.Unknown).Distinct(StringComparer.Ordinal)],
            Unfiltered = later.Unfiltered ?? Unfiltered,
            Name = later.Name ?? Name,
            Named = NamedWith(later.Named),
            Legs = legs,
            Ran = [.. ranEarlier, .. later.Ran.Select(ran => wasRed.Contains((ran.Leg, ran.Unit, ran.Filtered)) ? ran with { RedBefore = true } : ran)],
            Reported = [.. Reported.Where(earlier => runsKept.Contains((earlier.Leg, earlier.Order))), .. later.Reported],
            Unplaced = [.. Unplaced.Where(earlier => runsKept.Contains((earlier.Leg, earlier.Order))), .. later.Unplaced],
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
    public FlowAffectedResults Results => new(Ran, Reported, Unplaced);

    /// <summary>
    /// It with <paramref name="named"/> - units a check named for its work item - joined to the units named for it, each once
    /// in the order first named, and nothing else of it changed: a check chooses no leg's units and says nothing of what the
    /// item's changes reach, so what each leg chose, what is owed, what is untested and what ran nowhere stay as they are.
    /// Who kept it and when, the check's. Only units a check of its own owner named join it, as <paramref name="items"/>
    /// read the run's steps now (<see cref="IsOf"/>).
    /// </summary>
    /// <param name="named">The units the check named.</param>
    /// <param name="item">The work item the check's step is of; <see langword="null"/> for a step of none.</param>
    /// <param name="by">The instance that named them.</param>
    /// <param name="at">When.</param>
    /// <param name="items">The run's work items, as its steps read them now.</param>
    /// <exception cref="ArgumentException"><paramref name="item"/> is another owner than its own.</exception>
    public FlowAffectedTests Naming(IReadOnlyList<Testing.Affected.AffectedNamed> named, string? item, string by, DateTimeOffset at, FlowItems items)
    {
        ArgumentNullException.ThrowIfNull(named);
        ArgumentException.ThrowIfNullOrWhiteSpace(by);
        ArgumentNullException.ThrowIfNull(items);

        if (!IsOf(item, items))
        {
            throw Another(item, items, nameof(item));
        }

        return this with { Named = NamedWith(named), By = by, At = at };
    }

    /// <summary>The units named for its item with <paramref name="later"/> joined in: each once, in the order first named.</summary>
    private IReadOnlyList<Testing.Affected.AffectedNamed> NamedWith(IReadOnlyList<Testing.Affected.AffectedNamed> later)
        => [.. Named.Concat(later).DistinctBy(named => named.Unit, StringComparer.Ordinal)];

    /// <summary>
    /// One leg's choice of an earlier visit joined to a later one's, never smaller: whole where either ran it whole - why
    /// the newest whole one ran it so, the union of a whole leg with anything being the whole leg - and otherwise every unit
    /// either chose, each once, the newest's own account of each it chose; its doubts each once; what each name named for
    /// the item chose, each name the newest's; the filters as a person wrote them either listed under, each once; owed no
    /// more, for the later one chose; what was listed, and the rest, the newest's.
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
            NamedUnits = [.. later.NamedUnits.Concat(earlier.NamedUnits).DistinctBy(named => named.Unit, StringComparer.Ordinal)],
            Filters = [.. later.Filters.Concat(earlier.Filters).Distinct(StringComparer.Ordinal)],
            Owed = false,
        };
    }

    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Key) ? "an entry names no key"
            : Units is null || Named is null || Filters is null || Unsourced is null || Unknown is null || Untested is null || Nowhere is null || Ran is null ? $"the entry '{Key}' says what it keeps and not every list it is made of"
            : Units.Any(string.IsNullOrWhiteSpace) ? $"the entry '{Key}' holds a unit that is empty, or spaces alone"
            : Filters.Any(string.IsNullOrWhiteSpace) ? $"the entry '{Key}' holds a filter that is empty, or spaces alone"
            : Unsourced.Any(string.IsNullOrWhiteSpace) ? $"the entry '{Key}' holds a unit a release from 0.6.21 to 0.7.2 kept that is empty, or spaces alone"
            : Units.Distinct(StringComparer.Ordinal).Count() != Units.Count ? $"the entry '{Key}' holds a unit twice"
            : Unsourced.Distinct(StringComparer.Ordinal).Count() != Unsourced.Count ? $"the entry '{Key}' holds a unit a release from 0.6.21 to 0.7.2 kept twice"
            : Unknown.Any(string.IsNullOrWhiteSpace) ? $"the entry '{Key}' says its filter read what is not known, and why is empty, or spaces alone"
            : Unknown.Distinct(StringComparer.Ordinal).Count() != Unknown.Count ? $"the entry '{Key}' says twice why what its filter read is not known"
            : Unfiltered is { } unfiltered && string.IsNullOrWhiteSpace(unfiltered) ? $"the entry '{Key}' says its step was given no filter, and why is empty, or spaces alone"
            : !FlowInstanceId.IsId(By) ? $"the entry '{Key}' names '{By}', which is not an instance id"
            : KeptIn < 0 ? $"the entry '{Key}' says it was kept {KeptIn.ToString(CultureInfo.InvariantCulture)} in the run's order, which counts from 1"
            : Item is not null && !FlowInstanceId.IsId(Item) ? $"the entry '{Key}' is of the work item '{Item}', which is not an instance id"
            : Named.Select(named => named is null ? $"the entry '{Key}' names a unit it says nothing of" : named.Problem()).FirstOrDefault(problem => problem is not null) is { } named ? named
            : Named.GroupBy(one => one.Unit, StringComparer.Ordinal).FirstOrDefault(twice => twice.Count() > 1) is { } same ? $"the entry '{Key}' names the unit '{same.Key}' twice"
            : Legs?.Select(leg => leg is null ? $"the entry '{Key}' holds a leg's choice it says nothing of" : leg.Problem()).FirstOrDefault(problem => problem is not null) is { } leg ? $"the entry '{Key}': {leg}"
            : Legs?.GroupBy(one => one.Leg, StringComparer.Ordinal).FirstOrDefault(twice => twice.Count() > 1) is { } legTwice ? $"the entry '{Key}' holds leg '{legTwice.Key}''s choice twice"
            : Nowhere.Any(string.IsNullOrWhiteSpace) ? $"the entry '{Key}' says a unit that is empty ran nowhere"
            : Ran.Select(ran => ran is null ? $"the entry '{Key}' holds a result it says nothing of" : ran.Problem()).FirstOrDefault(problem => problem is not null) is { } ran ? $"the entry '{Key}': {ran}"
            : Ran.GroupBy(one => (one.Leg, one.Unit, one.Filtered)).FirstOrDefault(twice => twice.Count() > 1) is { } ranTwice ? $"the entry '{Key}' holds the result of {ranTwice.First().Told} twice"
            : Reported is null ? $"the entry '{Key}' says what it keeps and not every list it is made of"
            : Reported.Select(reported => reported is null ? "it holds what a run's reports said, saying nothing of it" : reported.Problem()).FirstOrDefault(problem => problem is not null) is { } said ? $"the entry '{Key}': {said}"
            : Reported.GroupBy(one => (one.Leg, one.Order)).FirstOrDefault(twice => twice.Count() > 1) is { } saidTwice ? $"the entry '{Key}' holds what the reports of leg '{saidTwice.Key.Leg}''s run in place {saidTwice.Key.Order} said twice"
            : Unplaced is null ? $"the entry '{Key}' says what it keeps and not every list it is made of"
            : Unplaced.Select(unplaced => unplaced is null ? "it holds the red tests a run named that no unit of it holds, saying nothing of them" : unplaced.Problem()).FirstOrDefault(problem => problem is not null) is { } unplacedWrong ? $"the entry '{Key}': {unplacedWrong}"
            : Unplaced.GroupBy(one => (one.Leg, one.Order)).FirstOrDefault(twice => twice.Count() > 1) is { } unplacedTwice ? $"the entry '{Key}' holds the red tests leg '{unplacedTwice.Key.Leg}''s run in place {unplacedTwice.Key.Order} named that no unit of it holds twice"
            : null;

    /// <summary>
    /// What is wrong with the work item this entry, right by itself (<see cref="Problem()"/>), says it is of, which only a
    /// reader that holds the run's instances can tell (<paramref name="ids"/>): one no instance of the run, or no item's own
    /// instance. Null when nothing is.
    /// </summary>
    /// <param name="ids">The run's instances, as its records hold them (<see cref="FlowItems.Ids"/>).</param>
    public string? ItemProblem(FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(ids);

        return Item is not null && (!ids.Reads(Item) || ids.ItemOrNone(Item) != Item) ? $"the entry '{Key}' is of the work item '{Item}', which is not an item's own instance" : null;
    }
}

/// <summary>
/// One reason the step that kept an entry ran every test of its legs (<see cref="FlowAffectedTests.RanWholeBecause"/>):
/// <see cref="Why"/> it was given no filter (<see cref="FlowAffectedTests.Unfiltered"/>), or, where
/// <see cref="FilterRead"/>, why what its filter read is not known (<see cref="FlowAffectedTests.Unknown"/>) - each worded
/// from it alone: as a clause of the entry (<see cref="Clause"/>), and as <c>run.affectedTests</c> says it
/// (<see cref="UnknownOf"/>).
/// </summary>
/// <param name="Why">Why, as the entry keeps it.</param>
/// <param name="FilterRead">Whether its filter read it; else the step was given no filter for it.</param>
public sealed record FlowAffectedWholeReason(string Why, bool FilterRead)
{
    /// <summary>It as a clause of the entry (<see cref="FlowAffectedTests.RanWhole"/>).</summary>
    public string Clause => FilterRead ? $"its filter read that {Why}" : Why;

    /// <summary>
    /// It as <c>run.affectedTests</c> says it of <paramref name="entry"/> under
    /// <see cref="FlowAffectedTestsFile.UnknownMember"/> (<see cref="FlowAffectedTestsFile.UnknownsOf"/>): what its filter
    /// read, as it read it; else that its step ran every test of its legs, naming the entry, so a step whose filter reads
    /// it says it as it read it.
    /// </summary>
    /// <param name="entry">The entry it is a reason of.</param>
    public string UnknownOf(FlowAffectedTests entry)
        => FilterRead ? Why : $"the step that kept {(entry ?? throw new ArgumentNullException(nameof(entry))).Said} ran every test of its legs - {Why} - so which of them it needs is not known";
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
    /// Whether it is how the leg came out run under a filter as a person wrote it, given its runner as written - a step's own
    /// filter under <c>filterFrom: named</c> - and not of a unit or of the leg whole: no listing says what that filter
    /// selected, so it tells of the tests its run reported, as every run's reports are kept beside its results
    /// (<see cref="FlowAffectedTests.Reported"/>), and of the leg itself as its one red test, never of a unit, and never as
    /// the leg run whole (<see cref="FlowAffectedResults.RanOf"/>). Left out where false.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Filtered { get; init; }

    /// <summary>Whether an earlier run of the item's, which this result took the place of, was red as <see cref="WasRed"/> counts it. Left out where false.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RedBefore { get; init; }

    /// <summary>
    /// Whether this run or an earlier one of the item's named a test of it red that may be the item's to answer for: not where the
    /// proof found every one of them red without its change, or coming out now one way and now another.
    /// </summary>
    [JsonIgnore]
    public bool WasRed => RedBefore
        || (Came == Testing.Affected.AgainOutcomes.Red && (Red.Count == 0 || Red.Any(red => red.Verdict is not (FlowProofVerdicts.Before or FlowProofVerdicts.Changing))));

    /// <summary>How it is said: of a unit, of the leg run whole, or of the leg run under a filter as a person wrote it.</summary>
    [JsonIgnore]
    public string Told => Filtered ? $"leg '{Leg}' run under a filter as a person wrote it" : Said(Leg, Unit);

    /// <summary>
    /// How <paramref name="line"/> - the line of a leg a work item's test step <paramref name="by"/> ran under a filter as a
    /// person wrote it, given its runner as written - came out: one result of the leg under that filter (<see cref="Filtered"/>),
    /// with each test its run named red - the leg itself, where it was the one red test - and what <paramref name="proof"/>
    /// made of it; every test its run reported is kept beside it as every run's is (<see cref="FlowAffectedReported.Of"/>).
    /// Never a result of a unit, for no listing says which units the filter selected, nor one keyed by the filter's text.
    /// </summary>
    /// <param name="line">The leg's line.</param>
    /// <param name="proof">The step's proof of its red legs; null where it made none.</param>
    /// <param name="by">The step.</param>
    public static FlowAffectedRan UnderFilter(Execution.LedgerLine line, FlowProof? proof, string by)
        => Of(line, null, proof, by).Ran[0] with { Filtered = true };

    /// <summary>
    /// Its place in the run's record's own order, from 1: after every result the record held when the engine kept it, every
    /// result one step kept at once sharing it - a place whose results were taken out of the record with their entry may be
    /// given again after a resume (<see cref="FlowAffectedEntries.NextOrder"/>), so no two the record holds that were kept
    /// apart ever share one. So the newest of a work item's own results, whichever entry keeps
    /// them, is the one of the greatest place, whatever any clock said (<see cref="FlowAffectedResult.Order"/>); when it was
    /// kept (<see cref="At"/>) is for a reader alone.
    /// </summary>
    public long Order { get; init; }

    /// <summary>
    /// What <paramref name="line"/> - the line of a leg a work item's test step <paramref name="by"/> ran - ran of what the
    /// leg chose, each unit or the leg whole, how each came out, and each test its run named red that no unit it ran holds
    /// (<see cref="Of(Execution.LedgerLine, IReadOnlyList{string}, FlowProof, string)"/>); nothing where the leg chose nothing.
    /// </summary>
    /// <param name="line">The leg's line.</param>
    /// <param name="proof">The step's proof of its red legs; null where it made none.</param>
    /// <param name="by">The step.</param>
    public static (IReadOnlyList<FlowAffectedRan> Ran, FlowAffectedUnplaced? Unplaced) Of(Execution.LedgerLine line, FlowProof? proof, string by)
    {
        ArgumentNullException.ThrowIfNull(line);

        return line.Affected is not { } chosen ? ([], null) : Of(line, chosen.Whole ? null : [.. chosen.Units.Select(unit => unit.Name)], proof, by);
    }

    /// <summary>
    /// What <paramref name="line"/> - the line of a leg a work item's test step <paramref name="by"/> ran - ran of
    /// <paramref name="units"/>, each unit, or the leg whole where they are none, and how each came out, each test of it its
    /// run named red with what <paramref name="proof"/> made of it, where the proof ended. A unit no test its run named red
    /// is held in passed where every one of them is held in one of the units - else which of them its red tests are of is
    /// not known, and it is unreported - as the units a leg was given by name, in its runner's filter's language, may not
    /// be those its red tests are named in. Each test its run named red that none of the units holds - its listing held it
    /// in no unit, or in one the run did not run - is kept once for the run (<see cref="FlowAffectedUnplaced"/>), never
    /// copied into each unit's result, and every result of the run reads it as one the run named red
    /// (<see cref="FlowAffectedResults"/>); none where every one is held in a unit, or the leg ran whole. The one owner of how
    /// a leg's line says what its units came to.
    /// </summary>
    /// <param name="line">The leg's line.</param>
    /// <param name="units">The units it ran, those it chose; <see langword="null"/> where it ran the leg whole.</param>
    /// <param name="proof">The step's proof of its red legs; null where it made none.</param>
    /// <param name="by">The step.</param>
    public static (IReadOnlyList<FlowAffectedRan> Ran, FlowAffectedUnplaced? Unplaced) Of(Execution.LedgerLine line, IReadOnlyList<string>? units, FlowProof? proof, string by)
    {
        ArgumentNullException.ThrowIfNull(line);

        var proved = proof is { Ended: true } ? proof.Legs.FirstOrDefault(leg => string.Equals(leg.Leg, line.Leg, StringComparison.Ordinal)) : null;
        var named = line.Red is { Named: true } red ? red.Tests.DistinctBy(test => test.Name, StringComparer.Ordinal).ToList() : null;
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
            return ([new FlowAffectedRan(line.Leg, null, came, [.. itself, .. (named ?? []).Select(test => Proved(test.Name))], by, default)], null);
        }

        // Each red test by the unit that holds it among those it ran, read once; and each no unit it ran holds, kept once
        // for the run.
        var ran = units.ToHashSet(StringComparer.Ordinal);
        var heldIn = (named ?? []).Where(test => test.Unit is { } unit && ran.Contains(unit)).ToLookup(test => test.Unit!, StringComparer.Ordinal);
        IReadOnlyList<FlowAffectedRanTest> unplaced = [.. (named ?? []).Where(test => test.Unit is not { } unit || !ran.Contains(unit)).Select(test => Proved(test.Name))];

        IReadOnlyList<FlowAffectedRan> results =
        [
            .. units.Distinct(StringComparer.Ordinal).Select(unit =>
            {
                var held = heldIn[unit].ToList();

                return new FlowAffectedRan(
                    line.Leg,
                    unit,
                    named is null ? came : held.Count > 0 ? Testing.Affected.AgainOutcomes.Red : unplaced.Count == 0 ? Testing.Affected.AgainOutcomes.Passed : Testing.Affected.AgainOutcomes.Unreported,
                    [.. itself, .. held.Select(test => Proved(test.Name))],
                    by,
                    default);
            }),
        ];

        return (results, unplaced.Count > 0 ? new FlowAffectedUnplaced(line.Leg, unplaced) : null);
    }

    /// <summary>How a result of <paramref name="leg"/> - of <paramref name="unit"/>, or the leg whole - is said.</summary>
    /// <param name="leg">The leg.</param>
    /// <param name="unit">The unit; null for the leg whole.</param>
    public static string Said(string leg, string? unit) => unit is null ? $"leg '{leg}' run whole" : $"unit '{unit}' on leg '{leg}'";

    /// <summary>What is wrong with this result; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Leg) ? "a result names no leg"
            : Unit is not null && string.IsNullOrWhiteSpace(Unit) ? $"a result of leg '{Leg}' names a unit that is empty, or spaces alone"
            : Filtered && Unit is not null ? $"the result of leg '{Leg}' run under a filter as a person wrote it names the unit '{Unit}', and no listing says which units that filter selected"
            : !Outcomes.Contains(Came, StringComparer.Ordinal) ? $"the result of {Told} says it came out '{Came}', which is none of {string.Join(", ", Outcomes)}"
            : Red is null || Red.Any(red => red is null || string.IsNullOrWhiteSpace(red.Test)) ? $"the result of {Told} names a red test it says nothing of"
            : Red.FirstOrDefault(red => red.Verdict is { } verdict && !FlowProofVerdicts.All.Contains(verdict, StringComparer.Ordinal)) is { } unproved ? $"the result of {Told} says its test '{unproved.Test}' was proved '{unproved.Verdict}', which is none of {string.Join(", ", FlowProofVerdicts.All)}"
            : !FlowInstanceId.IsId(By) ? $"the result of {Told} names '{By}', which is not an instance id"
            : Order < 1 ? $"the result of {Told} holds no place in the record's order: {Order}"
            : null;
}

/// <summary>How a test came out in the newest of a work item's own test steps that ran it (<see cref="FlowAffectedResults.RanOf"/>).</summary>
/// <param name="Came">
/// How it came out (<see cref="FlowAffectedRan.Outcomes"/>): red only where that step's run named it red; skipped where that
/// run's reports said it did not run (<see cref="Testing.LegReported.Skipped"/>, as <see cref="FlowAffectedReported"/> keeps
/// it); unknown where its run passed, or came out red naming others red, and what its reports said does not say it ran
/// (<see cref="FlowProofOutcomes.Unknown"/>).
/// </param>
/// <param name="Verdict">What that step's proof made of it, where it was red there and the proof ended; null otherwise.</param>
/// <param name="By">That step.</param>
/// <param name="Order">
/// That result's place in the run's record's own order (<see cref="FlowAffectedRan.Order"/>): the newest of an item's results
/// kept in more than one entry is the one of the greatest, never the one a clock calls latest.
/// </param>
public sealed record FlowAffectedResult(string Came, string? Verdict, string By, long Order)
{
    /// <summary>Why how the test itself came out is not known, where it is not (<see cref="FlowProofOutcomes.Unknown"/>); null otherwise.</summary>
    public string? Why { get; init; }
}

/// <summary>
/// What the reports of one leg's run in a work item's test step said of each test, as its line keeps them
/// (<see cref="Execution.LedgerLine.Reported"/>): kept once for that run - whatever number of units it ran, the leg run
/// whole, or the leg run under a filter as a person wrote it - beside its results (<see cref="FlowAffectedTests.Reported"/>):
/// the one shape of a run's outcome of each test, so a test of a unit that came out passed is judged by its own outcome,
/// never by its unit's, and what such a filter selected is what its run reported (<see cref="FlowAffectedResults"/>).
/// </summary>
/// <param name="Leg">The leg, as the configuration names it.</param>
/// <param name="Reported">
/// What its reports said of each test, as its line keeps it: every test they named, those of them that did not run - each
/// one of those named, as its one constructor holds it - and why they may not name every test it ran.
/// </param>
public sealed record FlowAffectedReported(string Leg, Testing.LegReported Reported)
{
    /// <summary>The place in the record's own order the results of the same run hold (<see cref="FlowAffectedRan.Order"/>): the run it is of.</summary>
    public long Order { get; init; }

    /// <summary>What <paramref name="line"/>'s reports said of each test, where its line keeps it; null where it keeps none.</summary>
    /// <param name="line">The line of a leg a work item's test step ran.</param>
    public static FlowAffectedReported? Of(Execution.LedgerLine line)
    {
        ArgumentNullException.ThrowIfNull(line);

        return line.Reported is { } reported ? new FlowAffectedReported(line.Leg, reported with { Listed = null, Filtered = false }) : null;
    }

    /// <summary>What is wrong with it; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Leg) ? "what a run's reports said names no leg"
            : Reported is null ? $"what the reports of leg '{Leg}''s run said says nothing of them"
            : Reported.Tests.Any(string.IsNullOrWhiteSpace) ? $"what the reports of leg '{Leg}''s run said holds a test that is empty, or spaces alone"
            : Reported.Unknown is not null && string.IsNullOrWhiteSpace(Reported.Unknown) ? $"what the reports of leg '{Leg}''s run said says why they may not name every test it ran in no words"
            : Order < 1 ? $"what the reports of leg '{Leg}''s run said holds no place in the record's order: {Order}"
            : null;
}

/// <summary>
/// Each test one leg's run in a work item's test step named red that no unit it ran holds - its listing held the test in
/// no unit, or in one the run did not run (<see cref="Testing.LegRedTest.Unit"/>) - with what the step's proof made of
/// it: kept once for that run, beside its results (<see cref="FlowAffectedTests.Unplaced"/>), never copied into each
/// unit's result, for which of its units holds it is not known. Every result of that run reads each as one its run named
/// red (<see cref="FlowAffectedResults"/>), so a test the run named red is never told passed by another unit's reports.
/// </summary>
/// <param name="Leg">The leg, as the configuration names it.</param>
/// <param name="Red">Each such test, once, as its run named it, with what the step's proof made of it.</param>
public sealed record FlowAffectedUnplaced(string Leg, IReadOnlyList<FlowAffectedRanTest> Red)
{
    /// <summary>The place in the record's own order the results of the same run hold (<see cref="FlowAffectedRan.Order"/>): the run it is of.</summary>
    public long Order { get; init; }

    /// <summary>What is wrong with it; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Leg) ? "the red tests a run named that no unit of it holds name no leg"
            : Red is null || Red.Count == 0 || Red.Any(red => red is null || string.IsNullOrWhiteSpace(red.Test)) ? $"the red tests leg '{Leg}''s run named that no unit of it holds name a test it says nothing of"
            : Red.FirstOrDefault(red => red.Verdict is { } verdict && !FlowProofVerdicts.All.Contains(verdict, StringComparer.Ordinal)) is { } unproved ? $"the red tests leg '{Leg}''s run named that no unit of it holds say '{unproved.Test}' was proved '{unproved.Verdict}', which is none of {string.Join(", ", FlowProofVerdicts.All)}"
            : Red.DistinctBy(red => red.Test, StringComparer.Ordinal).Count() != Red.Count ? $"the red tests leg '{Leg}''s run named that no unit of it holds name a test twice"
            : Order < 1 ? $"the red tests leg '{Leg}''s run named that no unit of it holds hold no place in the record's order: {Order}"
            : null;
}

/// <summary>
/// The results one entry of the run's record of affected tests keeps (<see cref="FlowAffectedTests.Ran"/>), read once, each
/// by its leg and its unit: the one owner of how a test came out in the item's own test steps, which each test asked of
/// looks up and never reads them all again.
/// </summary>
public sealed class FlowAffectedResults
{
    /// <summary>
    /// For each leg and unit - none for the leg run whole - the newest result of it, with its place among them: never one of the
    /// leg run under a filter as a person wrote it (<see cref="FlowAffectedRan.Filtered"/>), which tells of no unit.
    /// </summary>
    private readonly Dictionary<(string Leg, string? Unit), (FlowAffectedRan Ran, int At)> _newest = [];

    /// <summary>For each leg, each result of it run under a filter as a person wrote it (<see cref="FlowAffectedRan.Filtered"/>), with its place among them.</summary>
    private readonly Dictionary<string, List<(FlowAffectedRan Ran, int At)>> _filtered = new(StringComparer.Ordinal);

    /// <summary>Each leg's results, in the order kept.</summary>
    private readonly Dictionary<string, List<FlowAffectedRan>> _ofLeg = new(StringComparer.Ordinal);

    /// <summary>
    /// What the reports of each leg's run said of each test, by the leg and the place its results hold, read once: the one
    /// index of a run's outcome of each test, read for a run under a filter as a person wrote it and for every other alike.
    /// </summary>
    private readonly Dictionary<(string Leg, long Order), (HashSet<string> Tests, HashSet<string> Skipped, string? Unknown)> _reported = [];

    /// <summary>
    /// Each test each leg's run named red that no unit of it holds (<see cref="FlowAffectedUnplaced"/>), by the leg and the
    /// place its results hold, read once: every result of that run reads each as one its run named red.
    /// </summary>
    private readonly Dictionary<(string Leg, long Order), Dictionary<string, FlowAffectedRanTest>> _unplaced = [];

    /// <summary>
    /// For each leg, what its runs kept tell of each test's own outcome there (<see cref="PassedOn"/>), each run read once;
    /// made the first time a leg is asked of.
    /// </summary>
    private Dictionary<string, LegPassed>? _legPassed;

    /// <summary>
    /// The results <paramref name="ran"/> holds, the newest last, what each run's reports said of each test, and each test
    /// each run named red that no unit of it holds.
    /// </summary>
    /// <param name="ran">The results, as the entry keeps them.</param>
    /// <param name="reported">What the reports of each leg's run said of each test (<see cref="FlowAffectedTests.Reported"/>); none where no run kept it.</param>
    /// <param name="unplaced">Each test each leg's run named red that no unit of it holds (<see cref="FlowAffectedTests.Unplaced"/>); none where no run named one.</param>
    public FlowAffectedResults(IReadOnlyList<FlowAffectedRan> ran, IReadOnlyList<FlowAffectedReported>? reported = null, IReadOnlyList<FlowAffectedUnplaced>? unplaced = null)
    {
        ArgumentNullException.ThrowIfNull(ran);

        foreach (var said in reported ?? [])
        {
            _reported[(said.Leg, said.Order)] = (said.Reported.Tests.ToHashSet(StringComparer.Ordinal), said.Reported.Skipped.ToHashSet(StringComparer.Ordinal), said.Reported.Unknown);
        }

        foreach (var run in unplaced ?? [])
        {
            var named = new Dictionary<string, FlowAffectedRanTest>(StringComparer.Ordinal);

            foreach (var red in run.Red)
            {
                named.TryAdd(red.Test, red);
            }

            _unplaced[(run.Leg, run.Order)] = named;
        }

        for (var at = 0; at < ran.Count; at++)
        {
            if (!ran[at].Filtered)
            {
                _newest[(ran[at].Leg, ran[at].Unit)] = (ran[at], at);
            }
            else
            {
                if (!_filtered.TryGetValue(ran[at].Leg, out var under))
                {
                    _filtered[ran[at].Leg] = under = [];
                }

                under.Add((ran[at], at));
            }

            if (!_ofLeg.TryGetValue(ran[at].Leg, out var of))
            {
                _ofLeg[ran[at].Leg] = of = [];
            }

            of.Add(ran[at]);
        }
    }

    /// <summary>
    /// Whether a result of <paramref name="leg"/> run under a filter as a person wrote it (<see cref="FlowAffectedRan.Filtered"/>)
    /// selected <paramref name="test"/> - its run reported it, as what its reports said is kept beside it
    /// (<see cref="FlowAffectedTests.Reported"/>), or, where <paramref name="test"/> is null, reported any test - and where
    /// none did, why whether one did is not known: a run whose tests may not be every one its filter selected says why
    /// (<see cref="Testing.LegReported.Unknown"/>), and one that kept none says so (<see cref="NoneKept"/>); null where each
    /// such run kept every test its filter selected, and it is not among them. The one reader of what a filter as a person
    /// wrote it selected, known from its own run. Null where no result of the leg is of a run under such a filter.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="test">The test, as a run named it red; null for any test, where the leg itself is the one red test.</param>
    public (bool Selected, string? Unknown)? UnderFilter(string leg, string? test)
    {
        ArgumentNullException.ThrowIfNull(leg);

        if (!_filtered.TryGetValue(leg, out var under))
        {
            return null;
        }

        return under.Any(result => SaidOf(result.Ran) is { } said && (test is null ? said.Tests.Count > 0 : said.Tests.Contains(test))) ? (true, null)
            : (false, under.Select(result => SaidOf(result.Ran) is { } said ? said.Unknown : NoneKept).FirstOrDefault(why => why is not null));
    }

    /// <summary>
    /// Each test a run of <paramref name="leg"/> under a filter as a person wrote it reported, each once, and whether any such
    /// run may have selected others: every test <see cref="UnderFilter"/> answers selected, and whether it answers of one of
    /// the rest that it is not known. Null where no result of the leg is of a run under such a filter.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    internal (IReadOnlyCollection<string> Tests, bool Unknown)? ReportedUnderFilter(string leg)
    {
        ArgumentNullException.ThrowIfNull(leg);

        return _filtered.TryGetValue(leg, out var under)
            ? (under.SelectMany(result => SaidOf(result.Ran)?.Tests ?? []).ToHashSet(StringComparer.Ordinal), under.Any(result => SaidOf(result.Ran) is not { Unknown: null }))
            : null;
    }

    /// <summary>
    /// Whether <paramref name="test"/> passed in every run of <paramref name="leg"/> these results keep that ran it - the
    /// newest of each unit, of the leg run whole, and each run of it under a filter as a person wrote it: where whether the
    /// item selected the test is not known, how it came out there if it did. Every run of the leg read together by the one
    /// rule of a test's own outcome in a run (<see cref="TestTold.In"/>), which <see cref="Own"/> reads of one run, and not
    /// known is no pass: passed where no run named it red or came out neither passed nor red, no report said it did not run
    /// (<see cref="Testing.LegReported.Skipped"/>), every run's reports tell of it - they name it as one that ran, or name
    /// every test their run ran (<see cref="Testing.LegReported.Unknown"/>), and the run kept them (<see cref="NoneKept"/>) -
    /// and some run named it as one that ran. So a test a run that came out red did not name red - that run read its reports
    /// whole and named every test red in it (<see cref="Testing.LegRed.Named"/>), each kept in its unit's result or, where no
    /// unit it ran holds it, once for the run (<see cref="FlowAffectedUnplaced"/>) - is judged there by its reports, as in a
    /// run that passed. The leg itself, where it is the one red test (<paramref name="itself"/>), passed where every run came
    /// out passed, for no report names a test by the leg's name - as <see cref="RanOf"/> reads it. False where none of the
    /// leg is kept. Each leg's runs read once, the first time any leg is asked of (<see cref="LegPassed"/>): each result,
    /// and what each run's reports said and the red tests it named that no unit of it holds once for the run, whatever
    /// number of its results is read - so each test asked is looked up, in work linear in what the runs kept.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="test">The test, as a run named it red; the leg's name where the leg itself is the one red test.</param>
    /// <param name="itself">Whether the leg itself is the one red test.</param>
    public bool PassedOn(string leg, string test, bool itself)
    {
        ArgumentNullException.ThrowIfNull(leg);
        ArgumentNullException.ThrowIfNull(test);

        if (_legPassed is null)
        {
            _legPassed = new Dictionary<string, LegPassed>(StringComparer.Ordinal);

            foreach (var ran in _newest.Values.Select(newest => newest.Ran).Concat(_filtered.Values.SelectMany(under => under.Select(result => result.Ran))))
            {
                Work.Step();

                if (!_legPassed.TryGetValue(ran.Leg, out var read))
                {
                    _legPassed[ran.Leg] = read = new LegPassed();
                }

                read.Read(TellOf(ran));
            }
        }

        return _legPassed.TryGetValue(leg, out var all) && all.Of(itself ? null : test).In == TestInRun.Passed;
    }

    /// <summary>How a test came out in the runs kept, by the one rule of it (<see cref="TestTold.In"/>).</summary>
    private enum TestInRun
    {
        /// <summary>It came out passed: the leg itself, in a run that came out passed; a named test, its reports naming it as one that ran.</summary>
        Passed,

        /// <summary>
        /// Its run named it red, with what the step's proof made of it (<see cref="FlowAffectedRan.Red"/>); the leg itself, a
        /// run that came out red, or named the leg itself its one red test.
        /// </summary>
        Red,

        /// <summary>Its run's reports said it did not run (<see cref="Testing.LegReported.Skipped"/>).</summary>
        Skipped,

        /// <summary>
        /// Its run came out neither passed nor red - not built, unreported or stopped - so which of its tests are red is not
        /// known whole there (<see cref="Testing.LegRed.Named"/>).
        /// </summary>
        NotPassed,

        /// <summary>Not known: its run kept no reports, or its reports may not name every test it ran and do not name it.</summary>
        NotKnown,

        /// <summary>It did not run there: its run's reports name every test it ran, and not it.</summary>
        NotRun,
    }

    /// <summary>
    /// What one run kept - or every run of a leg kept, read together (<see cref="LegPassed"/>) - tells of one test, and how it
    /// came out by that (<see cref="In"/>).
    /// </summary>
    /// <param name="Red">
    /// Whether a run named it red; for the leg itself, where it is the one red test, whether a run came out red or named the
    /// leg itself so.
    /// </param>
    /// <param name="Unnamed">
    /// Whether a run came out neither passed nor red - not built, unreported or stopped - so which of its tests are red is not
    /// known whole there (<see cref="Testing.LegRed.Named"/>).
    /// </param>
    /// <param name="Skipped">Whether a run's reports said it did not run (<see cref="Testing.LegReported.Skipped"/>).</param>
    /// <param name="Untold">
    /// Whether a run's reports may not tell of it and do not name it as one that ran: the run kept none
    /// (<see cref="NoneKept"/>), or they may not name every test it ran (<see cref="Testing.LegReported.Unknown"/>). Never of
    /// the leg itself, which no report names.
    /// </param>
    /// <param name="Ran">Whether a run's reports named it as one that ran; for the leg itself always, for no report names it.</param>
    private readonly record struct TestTold(bool Red, bool Unnamed, bool Skipped, bool Untold, bool Ran)
    {
        /// <summary>
        /// How the test came out by what the runs tell of it - the one rule of a test's own outcome in a run, read of one run
        /// (<see cref="RunTold.Of"/>: <see cref="Own"/>, and <see cref="RanOf"/> through it) and of every run of a leg together
        /// (<see cref="LegPassed.Of"/>: <see cref="PassedOn"/>) alike: red where a run named it so; else not passed where a run
        /// came out neither passed nor red, for which of its tests are red is not known whole there; skipped where reports
        /// said it did not run; not known where reports may not tell of it and do not name it; passed where they named it as
        /// one that ran; and otherwise it did not run there. Never passed from its unit's pass, nor red from its unit's red: a
        /// run that came out red read its reports whole and named every test red in it - each kept in its unit's result, or
        /// once for the run where no unit it ran holds it (<see cref="FlowAffectedUnplaced"/>), which every result of the run
        /// reads - so a test of it that run did not name red is judged by its reports, as in a run that passed.
        /// </summary>
        public TestInRun In
            => Red ? TestInRun.Red
                : Unnamed ? TestInRun.NotPassed
                : Skipped ? TestInRun.Skipped
                : Untold ? TestInRun.NotKnown
                : Ran ? TestInRun.Passed
                : TestInRun.NotRun;
    }

    /// <summary>
    /// What one run kept tells of each test's own outcome in it (<see cref="Of"/>): its result - how it came out, and each
    /// test it named red - what its reports said of each test (<see cref="SaidOf"/>; null where it kept none), and each test
    /// it named red that no unit of it holds (<see cref="UnplacedOf"/>; null where it named none).
    /// </summary>
    /// <param name="Ran">The run's result.</param>
    /// <param name="Reports">What its reports said of each test; null where it kept none.</param>
    /// <param name="Unplaced">Each test the run named red that no unit of it holds, by its name; null where it named none.</param>
    private readonly record struct RunTold(FlowAffectedRan Ran, (HashSet<string> Tests, HashSet<string> Skipped, string? Unknown)? Reports, Dictionary<string, FlowAffectedRanTest>? Unplaced)
    {
        /// <summary>
        /// Why its reports may not tell of a test they do not name: it kept none (<see cref="NoneKept"/>), or they may not name
        /// every test it ran (<see cref="Testing.LegReported.Unknown"/>); null where they name every test it ran.
        /// </summary>
        public string? Untold => Reports is not { } reports ? NoneKept : reports.Unknown;

        /// <summary>
        /// What it tells of <paramref name="test"/> (<see cref="TestTold"/>), whose outcome its <see cref="TestTold.In"/>
        /// says; the leg itself, where it is the one red test, where <paramref name="test"/> is null - red where the run came
        /// out red or named the leg itself so, no report needed, for none names a test by the leg's name.
        /// </summary>
        /// <param name="test">The test, as a run named it; null for the leg itself.</param>
        public TestTold Of(string? test)
        {
            var unnamed = Ran.Came is not (Testing.Affected.AgainOutcomes.Passed or Testing.Affected.AgainOutcomes.Red);

            if (test is null)
            {
                return new TestTold(Ran.Came == Testing.Affected.AgainOutcomes.Red || RedOf(Ran.Leg) is not null, unnamed, Skipped: false, Untold: false, Ran: true);
            }

            var ran = Reports?.Tests.Contains(test) == true;

            return new TestTold(RedOf(test) is not null, unnamed, Reports?.Skipped.Contains(test) == true, !ran && Untold is not null, ran);
        }

        /// <summary>
        /// The test <paramref name="test"/> as the run named it red, with what the step's proof made of it - in this result,
        /// or among those no unit of the run holds; null where it did not.
        /// </summary>
        /// <param name="test">The test; the leg's name for the leg itself.</param>
        public FlowAffectedRanTest? RedOf(string test)
            => Ran.Red.FirstOrDefault(red => string.Equals(red.Test, test, StringComparison.Ordinal)) ?? Unplaced?.GetValueOrDefault(test);
    }

    /// <summary>
    /// What the runs of one leg kept tell of each test's own outcome there, every run read together, each once
    /// (<see cref="RunTold"/>), for every test at once: whether any run came out neither passed nor red, whether any came
    /// out red or named the leg itself red, the tests any run named red - in a result, or among those no unit of it holds -
    /// whether any kept no reports, the tests any report said did not run, and for each test some report named as one that
    /// ran, how many of the runs whose reports may not name every test named it. Each result is read, and what its run's
    /// reports said and the red tests it named that no unit of it holds once for the run, at the first of its results read:
    /// work linear in what the runs kept, never their units times their tests. So <see cref="Of"/> tells of any test what
    /// every run read tells of it together, and the one rule (<see cref="TestTold.In"/>) answers it passed only where it
    /// passed or did not run in each, and passed in one.
    /// </summary>
    private sealed class LegPassed
    {
        /// <summary>The place in the record's order of each run read (<see cref="FlowAffectedRan.Order"/>): what it kept for the run is read once.</summary>
        private readonly HashSet<long> _runs = [];

        /// <summary>Whether a run read came out neither passed nor red: which of its tests are red is not known whole.</summary>
        private bool _unnamed;

        /// <summary>Whether a run read came out red, or named the leg itself its one red test.</summary>
        private bool _itselfRed;

        /// <summary>Whether a run read kept no reports: no test's own outcome is known there.</summary>
        private bool _noneKept;

        /// <summary>How many runs read kept reports that may not name every test they ran.</summary>
        private int _partial;

        /// <summary>The tests any run read named red.</summary>
        private readonly HashSet<string> _red = new(StringComparer.Ordinal);

        /// <summary>The tests any run's reports said did not run.</summary>
        private readonly HashSet<string> _skipped = new(StringComparer.Ordinal);

        /// <summary>For each test some run's reports named as one that ran, how many of the runs whose reports may not name every test named it.</summary>
        private readonly Dictionary<string, int> _ran = new(StringComparer.Ordinal);

        /// <summary>
        /// Reads one result: how its run came out and each test it named red; and, at the first result of its run read, each
        /// test the run named red that no unit of it holds and what its reports name.
        /// </summary>
        public void Read(RunTold run)
        {
            var itself = run.Of(null);

            _unnamed |= itself.Unnamed;
            _itselfRed |= itself.Red;
            _red.UnionWith(Work.Each(run.Ran.Red).Select(red => red.Test));

            // What the run kept for the run, not for this result of it: read once, whatever number of its results is read.
            if (!_runs.Add(run.Ran.Order))
            {
                return;
            }

            _red.UnionWith(Work.Each(run.Unplaced?.Keys ?? (IEnumerable<string>)[]));

            if (run.Reports is not { } reports)
            {
                _noneKept = true;
                return;
            }

            var partial = reports.Unknown is not null;

            _partial += partial ? 1 : 0;
            _skipped.UnionWith(Work.Each(reports.Skipped));

            foreach (var name in Work.Each(reports.Tests))
            {
                _ran[name] = _ran.GetValueOrDefault(name) + (partial ? 1 : 0);
            }
        }

        /// <summary>
        /// What every run read tells of <paramref name="test"/> together (<see cref="TestTold"/>): red where any named it red;
        /// not passed where any came out neither passed nor red; skipped where any report said it did not run; untold where
        /// any kept no reports, or any whose reports may not name every test did not name it; ran where any report named it as
        /// one that ran. The leg itself, where <paramref name="test"/> is null: red where any came out red or named it so.
        /// </summary>
        /// <param name="test">The test; null for the leg itself.</param>
        public TestTold Of(string? test)
            => test is null
                ? new TestTold(_itselfRed, _unnamed, Skipped: false, Untold: false, Ran: true)
                : new TestTold(_red.Contains(test), _unnamed, _skipped.Contains(test), _noneKept || _ran.GetValueOrDefault(test) < _partial, _ran.ContainsKey(test));
    }

    /// <summary>What <paramref name="ran"/>'s run tells of each test's own outcome in it (<see cref="RunTold"/>).</summary>
    /// <param name="ran">A result, of the run that holds its place.</param>
    private RunTold TellOf(FlowAffectedRan ran) => new(ran, SaidOf(ran), UnplacedOf(ran));

    /// <summary>Each test <paramref name="ran"/>'s run named red that no unit of it holds, by its name, read once; null where it named none.</summary>
    /// <param name="ran">A result, of the run that holds its place.</param>
    private Dictionary<string, FlowAffectedRanTest>? UnplacedOf(FlowAffectedRan ran)
        => _unplaced.TryGetValue((ran.Leg, ran.Order), out var unplaced) ? unplaced : null;

    /// <summary>What the reports of <paramref name="ran"/>'s run said of each test, read once; null where its run kept none.</summary>
    /// <param name="ran">A result, of the run that holds its place.</param>
    private (HashSet<string> Tests, HashSet<string> Skipped, string? Unknown)? SaidOf(FlowAffectedRan ran)
        => _reported.TryGetValue((ran.Leg, ran.Order), out var said) ? said : null;

    /// <summary>
    /// How <paramref name="test"/> on <paramref name="leg"/> came out in the newest of the item's test steps that ran it,
    /// with that step, by the one rule of a test's own outcome in a run (<see cref="Own"/>): a test of <paramref name="unit"/>
    /// by the newest result of that unit, of the leg run whole, or of the leg run under a filter as a person wrote it whose
    /// run reported the test by its name (<see cref="FlowAffectedTests.Reported"/>) - never by one of the leg run under such a
    /// filter that did not report it, which tells of no unit (<see cref="FlowAffectedRan.Filtered"/>); the leg itself, where
    /// it is the one red test (<paramref name="itself"/>), passed where every result the newest step that ran the leg kept of
    /// it passed, under a filter too, and otherwise as the first that did not. Null where none of its test steps ran it, or
    /// kept how it came out.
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
            // The newest of the unit's own result, the leg's run whole and a run of it under a filter that reported the test.
            (FlowAffectedRan Ran, int At)? whole = _newest.TryGetValue((leg, null), out var ofLeg) ? ofLeg : null;
            (FlowAffectedRan Ran, int At)? ofUnit = unit is not null && _newest.TryGetValue((leg, unit), out var held) ? held : null;
            var filtered = _filtered.TryGetValue(leg, out var under) ? under.LastOrDefault(result => SaidOf(result.Ran)?.Tests.Contains(test) == true) : default;
            (FlowAffectedRan Ran, int At)? reported = filtered.Ran is not null ? filtered : null;

            return new[] { ofUnit, whole, reported }.OfType<(FlowAffectedRan Ran, int At)>().OrderBy(result => result.At).LastOrDefault() is { Ran: { } kept }
                ? Own(kept, test, itself: false)
                : null;
        }

        if (!_ofLeg.TryGetValue(leg, out var results))
        {
            return null;
        }

        var newest = results[^1];

        // The leg itself, as each result of the newest step that ran the leg came out: the first that did not pass.
        return results
                .Where(ran => string.Equals(ran.By, newest.By, StringComparison.Ordinal))
                .Select(ran => Own(ran, test, itself: true))
                .FirstOrDefault(own => own.Came != Testing.Affected.AgainOutcomes.Passed) is { } first
            ? new FlowAffectedResult(first.Came, first.Verdict, newest.By, newest.Order)
            : new FlowAffectedResult(Testing.Affected.AgainOutcomes.Passed, null, newest.By, newest.Order);
    }

    /// <summary>
    /// Why a test's own outcome is not known, or whether a filter as a person wrote it selected it, where the run kept no
    /// outcome of each test - its leg's line kept none: the one text of a run that kept none, of a unit's run, the leg's run
    /// whole and the leg's run under such a filter alike.
    /// </summary>
    public const string NoneKept = "its run kept no outcome of each test - none of its tests ran there, or a host of an earlier release ran it";

    /// <summary>Why a test's own outcome is not known, where its run's reports named every test it ran and not it.</summary>
    public const string Unnamed = "its run's reports, which name every test it ran, named none of that name";

    /// <summary>
    /// How <paramref name="test"/> came out itself in <paramref name="kept"/>'s run - the newest that ran its unit, its leg
    /// whole, or its leg under a filter as a person wrote it that reported it - by the one rule of a test's own outcome in a
    /// run (<see cref="TestTold.In"/>), which <see cref="PassedOn"/> reads of every run together: red, with what the step's
    /// proof made of it, where that run named it red - in that result, or among the tests it named red that no unit of it
    /// holds (<see cref="FlowAffectedUnplaced"/>), whichever of its results is asked; as the run came out where it came out
    /// neither passed nor red; and in a
    /// run that passed, or came out red naming others red, as what its reports said of each test tell it
    /// (<see cref="FlowAffectedTests.Reported"/>): skipped where they say it did not run, passed where they say it ran, and
    /// otherwise not known, saying why - its run kept no outcome of each test, or its reports may not name every test it ran;
    /// and where they name every test it ran and not it, it did not run there, which is not known too (<see cref="Unnamed"/>),
    /// for this is the newest run that ran it, the one asked how it came out. Never passed from its unit's pass, nor red from
    /// its unit's red. The leg itself, where it is the one red test (<paramref name="itself"/>), as the run came out.
    /// </summary>
    /// <param name="kept">The result, of the run asked of.</param>
    /// <param name="test">The test, as a run named it red; the leg's name where the leg itself is the one red test.</param>
    /// <param name="itself">Whether the leg itself is the one red test.</param>
    private FlowAffectedResult Own(FlowAffectedRan kept, string test, bool itself)
    {
        var run = TellOf(kept);

        return run.Of(itself ? null : test).In switch
        {
            TestInRun.Red => new FlowAffectedResult(Testing.Affected.AgainOutcomes.Red, run.RedOf(test)?.Verdict, kept.By, kept.Order),
            TestInRun.NotPassed => new FlowAffectedResult(kept.Came, null, kept.By, kept.Order),
            TestInRun.Skipped => new FlowAffectedResult(Testing.Affected.AgainOutcomes.Skipped, null, kept.By, kept.Order),
            TestInRun.Passed => new FlowAffectedResult(Testing.Affected.AgainOutcomes.Passed, null, kept.By, kept.Order),
            TestInRun.NotRun => new FlowAffectedResult(FlowProofOutcomes.Unknown, null, kept.By, kept.Order) { Why = Unnamed },
            _ => new FlowAffectedResult(FlowProofOutcomes.Unknown, null, kept.By, kept.Order) { Why = run.Untold },
        };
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
/// <param name="Decided">What was decided of it, where a person was asked and it is not solved; null otherwise.</param>
public sealed record PreExistingIssue(
    string Id,
    string Title,
    string Description,
    IReadOnlyList<string> Where,
    PreExistingProof Proof,
    string Why,
    string FoundBy,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset FoundAt,
    PreExistingDecision? Decided = null) : IRecordEntry
{
    /// <summary>What an issue's id begins with, before its place.</summary>
    internal const string IdPrefix = "pe-";

    /// <summary>The id the <paramref name="n"/>-th issue the run lists takes.</summary>
    /// <param name="n">Its place, from 1.</param>
    public static string IdOf(int n) => OrchestrationRules.Numbered(IdPrefix, n);

    /// <summary>What is wrong with this issue; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Id) || !Id.StartsWith(IdPrefix, StringComparison.Ordinal) ? "its id is pe-<n>"
            : string.IsNullOrWhiteSpace(Title) ? "it names nothing in its title"
            : string.IsNullOrWhiteSpace(Description) ? "it says nothing in its description"
            : Where.Count == 0 || Where.Any(path => string.IsNullOrWhiteSpace(path)) ? "it names no file it is in"
            : Proof.Problem() is { } proof ? proof
            : string.IsNullOrWhiteSpace(Why) ? "it says not why it was left"
            : !FlowInstanceId.IsId(FoundBy) ? $"'{FoundBy}' is not an instance id"
            : Decided?.Problem();
}

/// <summary>What a person, or the configuration, decided of an issue the run asked about and does not solve.</summary>
/// <param name="Answer"><c>ignore</c>, <c>plan</c> or <c>workaround</c>.</param>
/// <param name="By">Who decided it.</param>
/// <param name="Plan">The plan's file, among the run's own plans; null for every other answer, and where none was made.</param>
/// <param name="Leaves">What the workaround built leaves unsolved; null for every other answer.</param>
public sealed record PreExistingDecision(string Answer, string By, string? Plan = null, string? Leaves = null)
{
    /// <summary>It in words, as the run's lists of its issues say it.</summary>
    [JsonIgnore]
    public string Said => Answer switch
    {
        "ignore" => $"ignored by {By}",
        FlowQuestions.Plan => Plan is null ? $"planned by {By}, and no plan was made" : $"planned by {By}, in {Plan}",
        _ => $"a workaround was built, chosen by {By}, and this is still open: {Leaves}",
    };

    /// <summary>What is wrong with it; null when nothing is.</summary>
    public string? Problem()
        => Answer is not ("ignore" or FlowQuestions.Plan or FlowQuestions.Workaround) ? $"'{Answer}' is not what is decided of an issue: ignore, plan or workaround"
            : string.IsNullOrWhiteSpace(By) ? "it says not who decided it"
            : (Answer == FlowQuestions.Workaround) == string.IsNullOrWhiteSpace(Leaves) ? "a workaround, and nothing else, says what it leaves"
            : Plan is not null && Answer != FlowQuestions.Plan ? "it names a plan and was not planned"
            : null;
}

/// <summary>One issue an earlier run of the repository kept with what was decided of it.</summary>
/// <param name="Run">The run.</param>
/// <param name="Issue">The issue; null where the run's list could not be read.</param>
/// <param name="Unread">Why the run's list could not be read; null where it was.</param>
public sealed record FlowEarlierIssue(string Run, PreExistingIssue? Issue, string? Unread = null)
{
    private const char Of = '/';

    /// <summary>The id a triage names it by: its run and its id there; null where its run's list could not be read.</summary>
    public string? Id => Issue is null ? null : $"{Run}{Of}{Issue.Id}";

    /// <summary>Whether <paramref name="id"/> is spelled as an earlier run's issue is, which no id of a run's own is.</summary>
    /// <param name="id">An id a triage's answer names.</param>
    public static bool IsId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return id.Contains($"{Of}{PreExistingIssue.IdPrefix}", StringComparison.Ordinal);
    }

    /// <summary>The run <paramref name="id"/>, an id spelled as an earlier run's issue is (<see cref="IsId"/>), names.</summary>
    /// <param name="id">The id.</param>
    public static string RunOf(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return id.IndexOf($"{Of}{PreExistingIssue.IdPrefix}", StringComparison.Ordinal) is >= 0 and var at ? id[..at] : string.Empty;
    }

    /// <summary>It as a triage reads it.</summary>
    public string Said => Issue is { } issue
        ? $"{Id}: in an earlier run, {issue.Decided?.Said ?? "listed"} - {issue.Title} ({string.Join(", ", issue.Where)}): {issue.Description}"
        : $"what run '{Run}' decided of the issues it met could not be read: {Unread}";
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
/// The run's record of the issues its triages sent to its next round: each a defect the run took from a round's work and
/// owes its next round as a work item listed and started first, with its size, and - once a work item settled it - that
/// item. What <c>run.nextRound</c> reads: the issues no work item of the run has settled, for the rounds to go on while one
/// is left. It holds nothing but the issue, its size and what settled it. Created empty with the run, and kept as a log of
/// its changes, <c>next-round.jsonl</c> (<see cref="FlowNextRoundChange"/>); an earlier release kept this record whole, in
/// <c>next-round.json</c>.
/// </summary>
/// <param name="Schema">The record's schema whole, 1, which a document of an earlier release says; a log of its changes says its own.</param>
/// <param name="Run">The run's name.</param>
/// <param name="UpdatedAt">When its last change was written; the least time there is where none was.</param>
/// <param name="Issues">Each issue owed a next round, in the order added.</param>
public sealed record FlowNextRoundFile(
    int Schema,
    string Run,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset UpdatedAt,
    IReadOnlyList<FlowNextIssue> Issues) : IOwnedRecord<FlowNextRoundFile, FlowNextRoundChange>
{
    /// <summary>The issues by the number their ids say.</summary>
    internal static readonly NumberedEntries<FlowNextIssue> ById = new(FlowNextIssue.IdPrefix);

    /// <summary>What is wrong with this record read whole; null when nothing is.</summary>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(1)
            ?? (string.IsNullOrWhiteSpace(Run) ? "it names no run"
            : Whole()?.Problem(Begun(Run)));

    /// <summary>The schema the log of its changes says.</summary>
    static int ILoggedRecord<FlowNextRoundFile, FlowNextRoundChange>.LogSchema => 2;

    /// <summary>The record of a run before any issue.</summary>
    /// <param name="run">The run's name.</param>
    public static FlowNextRoundFile Begun(string run) => new(1, run, default, []);

    /// <summary>The record with <paramref name="line"/> taken in: each issue it names over the one of its id, or after the last.</summary>
    /// <param name="line">The change, which may follow what the record holds (<see cref="FlowNextRoundChange.Problem"/>).</param>
    public FlowNextRoundFile With(FlowNextRoundChange line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return this with { UpdatedAt = line.At, Issues = ById.With(Issues, line.Put) };
    }

    /// <summary>Every issue of the record as one change; null where it holds none.</summary>
    public FlowNextRoundChange? Whole() => Issues.Count == 0 ? null : new(UpdatedAt, Issues);

    /// <summary>The issues added to <paramref name="before"/>, or settled, since, as one change; null where none was.</summary>
    /// <param name="before">The record before.</param>
    public FlowNextRoundChange? Since(FlowNextRoundFile before)
    {
        ArgumentNullException.ThrowIfNull(before);
        return ById.Since(before.Issues, Issues) is { Count: > 0 } put ? new(UpdatedAt, put) : null;
    }
}

/// <summary>One change of the run's record of the issues it owes its next round, as a line of <c>next-round.jsonl</c> holds it.</summary>
/// <param name="At">When it was written.</param>
/// <param name="Put">Each issue added or settled, whole.</param>
public sealed record FlowNextRoundChange(
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    IReadOnlyList<FlowNextIssue> Put) : ILoggedLine<FlowNextRoundFile>
{
    /// <summary>Why this change may not follow what <paramref name="file"/> holds, said of the record as its subject; null where it may: each issue right by itself, and numbered where it stands.</summary>
    /// <param name="file">The record as the changes before this one left it.</param>
    public string? Problem(FlowNextRoundFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return Put.Count == 0 ? "it makes and changes nothing"
            : Put.Select(issue => issue.Problem()).FirstOrDefault(problem => problem is not null) is { } problem ? problem
            : FlowNextRoundFile.ById.OutOfOrder(file.Issues, Put) is not null ? "ids are nx-<n>, in the order added"
            : null;
    }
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
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset FoundAt) : IRecordEntry
{
    /// <summary>What an issue's id begins with, before its place.</summary>
    internal const string IdPrefix = "nx-";

    /// <summary>The id the <paramref name="n"/>-th issue the run owes its next round takes.</summary>
    /// <param name="n">Its place, from 1.</param>
    public static string IdOf(int n) => OrchestrationRules.Numbered(IdPrefix, n);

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
    /// What became of the issue, as the run's report says it: fixed in a later round, by the work item that settled it;
    /// taken up in the round that owed it, by a triage of the same issue, whose own record says what became of it; or owed the
    /// next round still - what a run that ended with it so left.
    /// </summary>
    /// <param name="ids">The run's instances, which what settled it is said by.</param>
    /// <param name="byATriage">Whether what settled it is a triage.</param>
    public string Said(FlowInstanceTree ids, bool byATriage)
        => SettledBy is { } settled
            ? $"'{Id}' {Title}: {(byATriage ? "taken up again before that round" : SettledState)}, by '{(ids ?? throw new ArgumentNullException(nameof(ids))).Said(settled)}'"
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
        => string.IsNullOrWhiteSpace(Id) || !Id.StartsWith(IdPrefix, StringComparison.Ordinal) ? "its id is nx-<n>"
            : string.IsNullOrWhiteSpace(Title) ? "it names nothing in its title"
            : string.IsNullOrWhiteSpace(Description) ? "it says nothing in its description"
            : Where.Count == 0 || Where.Any(path => string.IsNullOrWhiteSpace(path)) ? "it names no file it is in"
            : Files.Count == 0 || Files.Any(path => string.IsNullOrWhiteSpace(path)) ? "its size names no file the fix touches: a next round's item is sized by its files"
            : !FlowInstanceId.IsId(FoundBy) ? $"'{FoundBy}' is not an instance id"
            : SettledBy is { } settled && !FlowInstanceId.IsId(settled) ? $"it says it was settled by '{settled}', which is not an instance id"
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
        => new SchemaAlone(Schema).Problem(1)
            ?? (string.IsNullOrWhiteSpace(Agent) ? "it names no agent"
            : Classes.Any(entry => entry.Problem() is { } problem) ? Classes.First(entry => entry.Problem() is not null).Problem()
            : Classes.GroupBy(entry => entry.Class, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice
                ? $"it holds the class '{twice.Key}' twice, and a class holds one entry"
            : null);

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
            : By.FirstOrDefault(routing => !FlowInstanceId.IsId(routing)) is { } wrong ? $"the class '{Class}' names '{wrong}', which is not an instance id"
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

    /// <summary>
    /// Whether a step of <paramref name="type"/> is one these records read - a check that judges an item's record, or a
    /// routing that counts its reopenings: the one selection of the steps they are made of, which they make theirs by and
    /// which the run's words keep theirs by as the run makes its instances (<see cref="FlowRunKept"/>), so the words and the
    /// report read the same steps. A group, whose type is none, is not one.
    /// </summary>
    /// <param name="type">The step's type; null for a group.</param>
    public static bool Reads(string? type) => type is CheckType or RouteType;

    /// <summary>One step of the run as the engine and its records both hold it.</summary>
    /// <param name="Instance">
    /// Its instance, as a person reads it (<see cref="FlowInstanceTree.Said"/>): what the refusal of a count its output holds
    /// names it by, and what an item's routings are told apart by.
    /// </param>
    /// <param name="Item">
    /// What it is known to be a step of, whichever instance carries the item (<see cref="FlowItems.KnownItemOf"/>), by its
    /// spelling (<see cref="FlowInstanceTree.Spelt"/>): the words and the report name the item so.
    /// </param>
    /// <param name="Type">Its type; null for a group.</param>
    /// <param name="Done">Whether it ended done.</param>
    /// <param name="Output">What it answered; null for none.</param>
    public readonly record struct Step(string Instance, string Item, string? Type, bool Done, JsonNode? Output);

    /// <summary>
    /// Each item's record as the newest check that judged it read it, one list of its entries an item, with the item, in
    /// the order the items' checks were first met, as the one gathering of the records gives them (<see cref="Gathered"/>):
    /// an item whose record names no class is left out, as its claims and its counts leave it. A record that names one is
    /// given as written, every entry whole - one naming no class and one that is no object among them, in their places - for
    /// the self-audit reads the record as the check judged it; the readers that judge take the object entries by their
    /// places (<see cref="ClaimsOf"/>, <see cref="ItemsOf"/>).
    /// </summary>
    /// <param name="steps">The run's steps, in the order they were made.</param>
    public static IReadOnlyList<(string Item, IReadOnlyList<JsonNode?> Record)> RecordsOf(IEnumerable<Step> steps)
        => [.. Gathered(steps)
            .Select(gathered => (gathered.Check.Item, Record: (IReadOnlyList<JsonNode?>)[.. gathered.Record.Select(entry => entry.Entry)]))];

    /// <summary>
    /// Each class the items' records close, with its item and its claim, as the one gathering of the records gives them
    /// (<see cref="Gathered"/>): the one owner of a class's claim, which the run's words and the report both say - the class
    /// read by the record's one class reader (<see cref="ClassClosureRecord.ClassOf"/>), an entry naming none left out as
    /// the item's counts leave it, and the claim by the record's own reader (<see cref="ClassClosureRecord.ClaimOf"/>), so a
    /// claim is said one way wherever it is said.
    /// </summary>
    /// <param name="steps">The run's steps, in the order they were made.</param>
    public static IReadOnlyList<(string Item, string Class, string Claim)> ClaimsOf(IEnumerable<Step> steps)
        => [.. Gathered(steps)
            .SelectMany(gathered => gathered.Record
                .Select(entry => entry.Entry)
                .OfType<JsonObject>()
                .Select(entry => (gathered.Check.Item, Class: ClassClosureRecord.ClassOf(entry), Claim: ClassClosureRecord.ClaimOf(entry))))
            .Where(entry => entry.Class is not null)
            .Select(entry => (entry.Item, entry.Class!, entry.Claim))];

    /// <summary>Each home the newest check of each item named a hotspot, with its class and how often the run touched it, and the item.</summary>
    /// <param name="steps">The run's steps, in the order they were made.</param>
    /// <param name="making">What is being made of them, as the refusal of a count below none says it is not: <c>the run's report</c>.</param>
    public static IReadOnlyList<(string Item, ClassClosureHotspot Hotspot)> HotspotsOf(IEnumerable<Step> steps, string making)
        => [.. NewestOfEach(steps, CheckType)
            .SelectMany(check => (check.Output["hotspots"] as JsonArray ?? []).Select((node, index) => (Hotspot: node as JsonObject, At: JsonPlace.Root.Member("hotspots").Item(index)))
                .Where(hotspot => hotspot.Hotspot is not null)
                .Select(hotspot => (check.Item, new ClassClosureHotspot(TextOf(hotspot.Hotspot!["class"]), TextOf(hotspot.Hotspot["path"]), CountsOf(check, making).Of(hotspot.Hotspot, hotspot.At, "touches", least: 1)))))];

    /// <summary>The arms the record the newest check of <paramref name="item"/> judged names, each once, in the record's order; none where no check judged it.</summary>
    /// <param name="steps">The run's steps, in the order they were made.</param>
    /// <param name="item">The item, as the steps name it.</param>
    public static IReadOnlyList<string> ArmsOf(IEnumerable<Step> steps, string item)
        => [.. NewestOfEach(steps, CheckType)
            .Where(check => string.Equals(check.Item, item, StringComparison.Ordinal))
            .SelectMany(check => check.Output["record"] as JsonArray ?? [])
            .Select(entry => TextOf((entry as JsonObject)?["arm"]?["id"]))
            .Where(arm => arm.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>What the newest check of <paramref name="item"/> could not tell of its classes' searches, a sentence each; none where no check judged it, or one an earlier release stored.</summary>
    /// <param name="steps">The run's steps, in the order they were made.</param>
    /// <param name="item">The item, as the steps name it.</param>
    public static IReadOnlyList<string> UntoldOf(IEnumerable<Step> steps, string item)
        => [.. NewestOfEach(steps, CheckType)
            .Where(check => string.Equals(check.Item, item, StringComparison.Ordinal))
            .SelectMany(check => check.Output["untold"] as JsonArray ?? [])
            .Select(TextOf)
            .Where(said => said.Length > 0)];

    /// <summary>
    /// Each class the run's reviews reopened, with how many rounds reopened it, as the newest routing of each item that
    /// ended done answered it - the item's ledger as that routing counted it.
    /// </summary>
    /// <param name="steps">The run's steps, in the order they were made.</param>
    /// <param name="making">What is being made of them, as the refusal of a count below none says it is not: <c>the run's report</c>.</param>
    public static IReadOnlyList<(string Class, int Rounds)> ReopenedOf(IEnumerable<Step> steps, string making)
        => [.. NewestOfEach(steps, RouteType).SelectMany(route => ReopenedIn(route, making))];

    /// <summary>
    /// What each item's work did to its classes, so a repository can see whether its rounds converge: of each class of the
    /// record the item's newest check judged, the sites consolidated into its home and those deleted, the cells pinned, the
    /// neighbours measured and those not, and how many rounds its reviews sent it back - the item's ledger as its newest
    /// routing counted it - whether it carries a home audit; and how many rounds of review routed the item, each routing
    /// that ended done one round, however often it ran. In the order the items' checks were first met, as the one gathering
    /// of the records gives them (<see cref="Gathered"/>), each entry read at its place there: an item whose record names no
    /// class is left out, as its record and its claims leave it. A class whose cells pinned the check's output holds
    /// as no count (<see cref="ClassClosureRecord.Read"/>), whoever wrote the output - an earlier release, which stored its
    /// agent's answer as given with no door holding it to its counts, or a hand that changed it, which no reader can tell
    /// from an earlier release's - is always kept with that count left out, and said in a note of its own, naming the step,
    /// the count and where it stands: what reads a run an earlier release made is made all the same, never refused for it. Every other
    /// count that does not read - a hotspot's touches, a class's rounds, which the harness itself writes - refuses.
    /// </summary>
    /// <param name="steps">The run's steps, in the order they were made.</param>
    /// <param name="making">What is being made of them, as the refusal of a count below none says it is not: <c>the run's report</c>.</param>
    /// <returns>Each item, and a note of each count left out, in the order the items' records hold them.</returns>
    public static (IReadOnlyList<FlowClosureItem> Items, IReadOnlyList<string> Uncounted) ItemsOf(IEnumerable<Step> steps, string making)
    {
        var all = steps.ToList();
        var routed = all
            .Where(step => Of(step, RouteType))
            .GroupBy(step => step.Item, StringComparer.Ordinal)
            .ToDictionary(item => item.Key, item => item.Select(step => step.Instance).Distinct(StringComparer.Ordinal).Count(), StringComparer.Ordinal);
        var sentBack = NewestOfEach(all, RouteType)
            .ToDictionary(
                route => route.Item,
                route => (IReadOnlyList<(string Class, int Rounds)>)[.. ReopenedIn(route, making)],
                StringComparer.Ordinal);

        var uncounted = new List<string>();
        var items = Gathered(all)
            .Select(gathered => (gathered.Check.Item, Record: (IReadOnlyList<ClassClosureRecord>)[.. gathered.Record.Select(entry => ClassClosureRecord.Read(entry.Entry, entry.At, CountsOf(gathered.Check, making))).Select(read =>
            {
                if (read.Unread is { } unread)
                {
                    uncounted.Add(unread.Note);
                }

                return read.Record;
            }).OfType<ClassClosureRecord>()]))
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
                    entry.HomeAudit is not null))]))
            .ToList();

        return (items, uncounted);
    }

    /// <summary>
    /// The one gathering of the items' records, which <see cref="RecordsOf"/>, <see cref="ClaimsOf"/> and
    /// <see cref="ItemsOf"/> read: the newest check of each item that ended done, in the order the items' checks were first
    /// met, and each entry of the record it judged as written, with its place in the check's output - an entry that is no
    /// object holding its place among the rest, so what is said of a later one names where it stands. An item whose record
    /// names no class - no entry of it naming one by the record's one class reader (<see cref="ClassClosureRecord.ClassOf"/>)
    /// - is left out: a record that closes no class is no record of the run's classes, the one rule of all three readers.
    /// </summary>
    /// <param name="steps">The run's steps, in the order they were made.</param>
    private static IEnumerable<((string Item, string Instance, JsonObject Output) Check, IReadOnlyList<(JsonNode? Entry, JsonPlace At)> Record)> Gathered(IEnumerable<Step> steps)
        => NewestOfEach(steps, CheckType)
            .Select(check => (Check: check, Record: (IReadOnlyList<(JsonNode? Entry, JsonPlace At)>)[.. (check.Output["record"] as JsonArray ?? []).Select((entry, index) => (entry, JsonPlace.Root.Member("record").Item(index)))]))
            .Where(gathered => gathered.Record.Any(entry => ClassClosureRecord.ClassOf(entry.Entry) is not null));

    /// <summary>The newest step of <paramref name="type"/> of each item that ended done, with its item and its instance, in the order the items were first met.</summary>
    private static IEnumerable<(string Item, string Instance, JsonObject Output)> NewestOfEach(IEnumerable<Step> steps, string type)
        => steps
            .Where(step => Of(step, type) && step.Output is JsonObject)
            .GroupBy(step => step.Item, StringComparer.Ordinal)
            .Select(item => item.Last())
            .Select(newest => (newest.Item, newest.Instance, (JsonObject)newest.Output!));

    /// <summary>
    /// How the counts the output of <paramref name="newest"/> holds are read: by their one bound, its refusal naming the
    /// step and what is not made of it, <paramref name="making"/>.
    /// </summary>
    private static ClosureCounts CountsOf((string Item, string Instance, JsonObject Output) newest, string making)
        => new($"The output of '{newest.Instance}'", making);

    /// <summary>Whether <paramref name="step"/> is one these records read (<see cref="Reads"/>) of <paramref name="type"/>, ended done.</summary>
    private static bool Of(Step step, string type)
        => step.Done && Reads(step.Type) && string.Equals(step.Type, type, StringComparison.Ordinal);

    /// <summary>Each class the output of <paramref name="route"/> says the item's reviews reopened, with how many rounds.</summary>
    private static IEnumerable<(string Class, int Rounds)> ReopenedIn((string Item, string Instance, JsonObject Output) route, string making)
        => (route.Output["reopened"] as JsonArray ?? []).Select((node, index) => (Entry: node as JsonObject, At: JsonPlace.Root.Member("reopened").Item(index)))
            .Where(entry => entry.Entry is not null)
            .Select(entry => (TextOf(entry.Entry![FindingRoutes.ClassMember]), CountsOf(route, making).Of(entry.Entry, entry.At, FindingRoutes.RoundsMember)));

    /// <summary>A JSON text's value; empty where it is none.</summary>
    private static string TextOf(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;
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

    /// <summary>The item in one sentence: its rounds of review and home audits, and each class's counts - its cells pinned said uncounted where they are none of its record's (<see cref="FlowClosureClass.CellsPinned"/>).</summary>
    public string Said()
        => $"'{Item}': {Count(ReviewRounds)} review round(s), {Count(HomeAudits)} home audit(s), classes "
            + string.Join(", ", Classes.Select(@class => $"'{@class.Class}' ({Count(@class.SitesConsolidated)} site(s) consolidated, {Count(@class.SitesDeleted)} deleted, "
                + $"{(@class.CellsPinned is { } pinned ? $"{Count(pinned)} cell(s) pinned" : "cells pinned uncounted")}, {Count(@class.NeighboursMeasured)} neighbour(s) measured, {Count(@class.NeighboursUnmeasured)} unmeasured, "
                + $"{(@class.SendBacks > 0 ? $"sent back {ReportText.Times(@class.SendBacks)}" : "never sent back")}{(@class.HomeAudit ? ", home audited" : string.Empty)})"));

    /// <summary>The item as the report's document keeps it: a class's cells pinned left out where they are uncounted.</summary>
    public JsonObject ToJson()
        => new()
        {
            ["item"] = Item,
            ["reviewRounds"] = ReviewRounds,
            ["homeAudits"] = HomeAudits,
            ["classes"] = new JsonArray([.. Classes.Select(@class =>
            {
                var row = new JsonObject
                {
                    ["class"] = @class.Class,
                    ["sitesConsolidated"] = @class.SitesConsolidated,
                    ["sitesDeleted"] = @class.SitesDeleted,
                };

                if (@class.CellsPinned is { } pinned)
                {
                    row["cellsPinned"] = pinned;
                }

                row["neighboursMeasured"] = @class.NeighboursMeasured;
                row["neighboursUnmeasured"] = @class.NeighboursUnmeasured;
                row["sendBacks"] = @class.SendBacks;
                row["homeAudit"] = @class.HomeAudit;
                return (JsonNode?)row;
            })]),
        };

    /// <summary>
    /// The item the report's document keeps in <paramref name="node"/>, as <see cref="ToJson"/> wrote it: a document the
    /// report built itself, of counts read by their one bound (<see cref="ClosureCounts"/>), so each is read as it stands - a
    /// class's cells pinned absent where <see cref="ToJson"/> left them out, uncounted.
    /// </summary>
    /// <param name="node">One entry of the report's convergence <c>items</c>.</param>
    public static FlowClosureItem In(JsonNode? node)
    {
        ArgumentNullException.ThrowIfNull(node);

        return new(
            node["item"]!.GetValue<string>(),
            node["reviewRounds"]!.GetValue<int>(),
            [.. node["classes"]!.AsArray().Select(@class => new FlowClosureClass(
                @class!["class"]!.GetValue<string>(),
                @class["sitesConsolidated"]!.GetValue<int>(),
                @class["sitesDeleted"]!.GetValue<int>(),
                @class["cellsPinned"]?.GetValue<int>(),
                @class["neighboursMeasured"]!.GetValue<int>(),
                @class["neighboursUnmeasured"]!.GetValue<int>(),
                @class["sendBacks"]!.GetValue<int>(),
                @class["homeAudit"]!.GetValue<bool>()))]);
    }

    private static string Count(int count) => count.ToString(CultureInfo.InvariantCulture);
}

/// <summary>What one item's work did to one of its classes, as its record and its routings count it.</summary>
/// <param name="Class">The class, by its id.</param>
/// <param name="SitesConsolidated">How many of its sites now read their home.</param>
/// <param name="SitesDeleted">How many of its sites the work deleted.</param>
/// <param name="CellsPinned">How many cells of its universe the pin covers; null where its check's output holds no count of them, uncounted (<see cref="FlowClosureRecords.ItemsOf"/>).</param>
/// <param name="NeighboursMeasured">How many of its neighbours were measured.</param>
/// <param name="NeighboursUnmeasured">How many of its neighbours were not, each with its reason.</param>
/// <param name="SendBacks">How many rounds of review sent it back.</param>
/// <param name="HomeAudit">Whether its record carries a home audit.</param>
public sealed record FlowClosureClass(string Class, int SitesConsolidated, int SitesDeleted, int? CellsPinned, int NeighboursMeasured, int NeighboursUnmeasured, int SendBacks, bool HomeAudit);

/// <summary>
/// The run's live owner, <c>.orchestrators/&lt;run&gt;.owner.json</c>: the process that drives it. A live owner refuses
/// a session (13); a dead one is reclaimed and said - and what its steps started is ended at the resume before anything
/// is continued.
/// </summary>
/// <param name="Machine">The machine the engine runs on.</param>
/// <param name="ProcessId">The engine's process id.</param>
/// <param name="StartedAt">When the engine took the run.</param>
/// <param name="Stamp">What tells that engine from a later process given its id; null where this machine would not say.</param>
/// <param name="System">
/// The system it runs on (<see cref="Execution.IProcessIdentity.CurrentSystem"/>), which tells whether this system's process table can say it still runs
/// where Windows and its WSL - one name, two systems - both read the record; left out by a build before systems were
/// recorded, whose process is told by its machine's name. Never written into an owner file, which a build before this one
/// reads strictly: kept beside it (<see cref="Execution.RecordedSystems"/>, <see cref="OrchestrationStore.WriteOwner(string, string, RunOwner)"/>).
/// </param>
public sealed record RunOwner(
    string Machine,
    int ProcessId,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset StartedAt,
    string? Stamp = null,
    string? System = null) : Execution.IRecordedProcess
{
    /// <inheritdoc/>
    string? Execution.IRecordedProcess.ProcessStamp => Stamp;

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

    /// <summary>An instance changed - created, started, asked, answered or ended - or something of the run's steps did that is said of none by itself: a check that runs again on its list as it now is.</summary>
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
    /// does from here on, never that it is starting (<see cref="FlowState.Starting"/>), however long it then writes nothing.
    /// </summary>
    StartEnded,
}

/// <summary>
/// The run whole, as the coordinator holds it, handed to the records at every change: everything <c>flow.json</c>, <c>steps.jsonl</c> and
/// <c>workflow.json</c> say, and each step's own record. The records own nothing of the graph; this is the whole of
/// what they are told, and they are written from it, in the one order the run's law names. It holds the run by value -
/// nothing the engine changes after - so a write held while a session's start is, and made later, says the run exactly
/// as it stood when the change was taken. Its steps are those the change before it held, each that changed made again, so
/// they cost what changed and never the run's length, and it says what differs from any other (<see cref="Since"/>). What
/// waits is said by admission's walk for the steps nothing held as they were last asked, again only where a walk may have
/// turned it, and by the words <see cref="FlowHolds{TStep}"/> keeps for each held one, again only where an asking changed
/// them; the rest is taken whole at each change: the run's issues, its next round's, and the count of them.
/// </summary>
/// <param name="Status">How the run stands.</param>
/// <param name="EndedAt">When the run ended, where a session ended it; null while it runs.</param>
/// <param name="Spent">What the run's reasoning had spent against its budget when the change was taken.</param>
/// <param name="BudgetGranted">How many times the budget was answered more.</param>
/// <param name="Pause">The safe pause the run was under or was ended by when the change was taken; null where none.</param>
/// <param name="Recorded">
/// Every step instance, in the order the run made them, each as its own record says it: one not started that the admission
/// walk did not decide names the queue it waits in, its own words none (<see cref="FlowSnapshotStep.Queue"/>), what holds it
/// said once in <see cref="Waits"/> - so a turn of its queue's word tells no step (<see cref="Steps"/> tells each its word).
/// </param>
/// <param name="WaitingOn">The questions the run holds open, in the order they were raised.</param>
/// <param name="Redirects">Every redirect the run owes and has not made yet, in the order decided, as the engine holds them, so what turned of them is told by the changes alone; null where the change says none.</param>
/// <param name="Hold">The plan update the run is held for, and when it was taken; null where none is under way, and where the step that plans it is still to be raised.</param>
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
/// <param name="StoppingSince">When the stop the session ends with was applied - its hard stop, or a stop once its pause was complete; null where none was (<see cref="FlowState.StoppingSince"/>).</param>
/// <param name="Starting">Whether the change was taken while the engine's start was under way and took what it was handed, no stop and no pause asked of it (<see cref="FlowState.Starting"/>) - and, for a write a start held, still so as it is made.</param>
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
    IReadOnlyList<FlowSnapshotStep> Recorded,
    IReadOnlyList<string> WaitingOn,
    IReadOnlyList<FlowRedirectRecord>? Redirects = null,
    FlowHoldRecord? Hold = null,
    WorkflowPreExisting? PreExisting = null,
    IReadOnlyList<PreExistingIssue>? Issues = null,
    IReadOnlyList<FlowNextIssue>? NextRound = null,
    DateTimeOffset? StoppingSince = null,
    bool Starting = false,
    int Session = 1)
{
    /// <summary>
    /// The run's instances as its engine holds them (<see cref="FlowInstanceTree"/>): in a run this build began, what each
    /// step's record links it by and its whole spelling. No snapshot is made without them, so none is written that names a
    /// step its records cannot spell.
    /// </summary>
    public required FlowInstanceTree Ids { get; init; }

    /// <summary>When the change was taken: the one moment every wait it closes or opens is timed by.</summary>
    public DateTimeOffset At { get; init; }

    /// <summary>
    /// What holds the run's steps as one, standing and as it turned (<see cref="FlowWaitsStanding"/>): each step of
    /// <see cref="Recorded"/> says its own words alone, or the queue it waits in, and what a class's word, the hold, the quiet,
    /// its tree's place or its queue's word says of it is told from this.
    /// </summary>
    internal FlowWaitsStanding Waits { get; init; } = FlowWaitsStanding.None;

    /// <summary>The step the change is about, as <see cref="Recorded"/> holds it; null for a change of the run.</summary>
    public FlowSnapshotStep? About { get; init; }

    /// <summary>
    /// Every step instance, in the order the run made them, each that waits in a queue the admission walk did not decide it in
    /// told as a reader of the records is told it - its class's word or the hold where one holds it, as one holds a step
    /// parked in its queue, else the quiet, a claim past its tree's place, or its queue's word - and its open wait split by their turns
    /// (<see cref="FlowWaitsStanding.Shown"/>), the rest as <see cref="Recorded"/> holds them: a step that says words of its own
    /// says them alone here, where a reader of the run's state is told what holds its class or the run before them
    /// (<see cref="FlowRunRecords.FlowOf"/>). Made anew each time it is asked, for a test's look at the steps as they wait; no
    /// part of the engine reads it, and the records are written of <see cref="Recorded"/>.
    /// </summary>
    public IReadOnlyList<FlowSnapshotStep> Steps => Waits.Shown(Recorded, Ids, At);

    /// <summary>Every step by its state, and their total, with what became of the run's pre-existing issues: as the engine keeps them, counted of <see cref="Recorded"/> where no engine took it.</summary>
    public WorkflowProgress Progress { get => field ?? FlowStepTally.Of(Recorded, PreExisting); init; }

    /// <summary>
    /// The steps at each place of the definition, counted (<see cref="FlowStepTally.Plan"/>), by value: as the engine keeps them,
    /// the very plan of the change before where no count changed; counted of <see cref="Recorded"/> where no engine took it.
    /// </summary>
    internal FlowPlan Plan { get => field ?? FlowStepTally.PlanOf(Recorded, Ids); init; }

    /// <summary>The failed steps, and what visits of the recovery are at work on (<see cref="FlowStepTally.Recoveries"/>), as <see cref="Plan"/> is said: what those counts rest on where a step is counted another way (<see cref="FlowStepTally.Instead"/>).</summary>
    internal FlowRecoveriesCounted Recoveries { get => field ?? FlowStepTally.RecoveriesOf(Recorded, Ids); init; }

    /// <summary>The step <paramref name="instance"/> as the snapshot holds it, as its own record says it; null where it holds none.</summary>
    /// <param name="instance">The step's id.</param>
    public FlowSnapshotStep? StepOf(string instance)
        => string.Equals(About?.Instance, instance, StringComparison.Ordinal) ? About : RecordEntries<FlowSnapshotStep>.Of(Recorded, instance);

    /// <summary>
    /// What these steps hold that <paramref name="written"/>'s do not, by the one rule of what differs between two values of a
    /// record's entries (<see cref="RecordEntries{T}.Since"/>): told by the changes made since <paramref name="written"/> was
    /// taken, at the cost of those alone, whether it is the change before this one or one further back - where a write between
    /// them failed, or one a session's start held was dropped - so nothing a write left unsaid stays so; of another engine's,
    /// the two compared step by step. Dropped first and put in order, the steps of <paramref name="written"/> are these.
    /// </summary>
    /// <param name="written">The snapshot last written; null where none was.</param>
    public (IReadOnlyList<string> Dropped, IReadOnlyList<FlowSnapshotStep> Put) Since(FlowSnapshot? written)
        => RecordEntries<FlowSnapshotStep>.Over(Recorded).Since(RecordEntries<FlowSnapshotStep>.Over(written?.Recorded ?? []));
}

/// <summary>
/// What an engine stands on once a stop or a pause is asked of its start under way - the one owner of what the run's state
/// says of the engine from that moment, written at once over the state the start found, outside its hold
/// (<see cref="IFlowRecords.Stand"/>), and by every write the session makes after it, a write the start held from before it
/// among them, until the loop's own record of the stop or the pause says it: the stop applied from the moment it was asked
/// (<see cref="FlowState.StoppingSince"/>), after which the start seeks no advice and the engine ends its session, or the
/// pause asked then, begun and not complete (<see cref="FlowState.Pause"/>), which defers each advice to the pause's end - and
/// never that the engine is starting (<see cref="FlowState.Starting"/>), for from that moment the start refuses an answer
/// handed to it to a question owing the recommendation it would have sought; with it, at once, each question the session
/// before left sought is written deferred, as the start defers it, for no advisor of this engine seeks it
/// (<see cref="On(FlowQuestionsFile, IReadOnlyCollection{string})"/>). So a reader of the run's state names the step
/// the engine takes for such a question - the resume once it has gone, or the pause once it is complete
/// (<see cref="FlowAnswerRules.NextStepOf"/>) - exactly as the engine's refusal names it, whatever the session before it
/// left the state saying. A request handed to the session in the state - by its claim, or taken by its poll
/// (<see cref="FlowState.Handed"/>) - that the standing serves (<see cref="Serves"/>) is marked there as stood on
/// (<see cref="FlowRequestsHeld.StoodOnBy"/>), handed on still: the engine acts on it once the start goes on, never before.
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
    /// stop and of a pause that began before it, which the session before left; and never done, for the engine has still to
    /// carry out what it stands on: a done run driven on goes on (<see cref="FlowRunStatus.Running"/>). Everything else stands
    /// as written, what the state holds of the requests asked of the engine among it, which the session's records mark
    /// (<see cref="FlowRequestsHeld.StoodOnBy"/>).
    /// </summary>
    /// <param name="flow">The run's state as it stands.</param>
    public FlowState On(FlowState flow)
    {
        ArgumentNullException.ThrowIfNull(flow);

        var status = flow.Requests.Done ? nameof(FlowRunStatus.Running) : flow.Status;

        return Pause is null
            ? flow with { Status = status, Starting = null, StoppingSince = At }
            : flow with { Status = status, Starting = null, StoppingSince = null, Pause = PauseOver(flow.Pause) };
    }

    /// <summary>
    /// Whether the engine, standing on this, acts on <paramref name="asked"/> once it goes on, by the one rule of it
    /// (<see cref="FlowStopFile.ServedBy"/>).
    /// </summary>
    /// <param name="asked">A request handed to the session (<see cref="FlowHanded.Asked"/>).</param>
    public bool Serves(FlowStopFile asked)
    {
        ArgumentNullException.ThrowIfNull(asked);
        return asked.ServedBy(stop: Pause is null, Pause?.All);
    }

    /// <summary>
    /// A change as it is written while the standing holds: never starting, and the stop applied from the moment it was asked
    /// where the change was taken before the loop applied it - a write the start held among them - or the pause asked where
    /// the change holds none the engine began since (<see cref="FlowState.Pause"/>). The loop begins the pause it takes up, and
    /// applies the stop, at the standing's own moment, so its own records say what the standing said. Never done, for the
    /// engine has still to carry out what it stands on: a change that says the run done - taken before the stop or the pause
    /// was asked, with nothing of the run left unended - says it going on, so no write closes a request the engine carries
    /// out after it (<see cref="FlowRequestsHeld.Ended"/>).
    /// </summary>
    /// <param name="snapshot">The run as it stood when the change was taken.</param>
    public FlowSnapshot On(FlowSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var status = snapshot.Status is FlowRunStatus.Done ? FlowRunStatus.Running : snapshot.Status;

        return Pause is null
            ? snapshot with { Status = status, Starting = false, StoppingSince = snapshot.StoppingSince ?? At }
            : snapshot with { Status = status, Starting = false, Pause = PauseOver(snapshot.Pause) };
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
/// <param name="Place">The declared step it is an instance of; a visit of a recovery's, the recovery's own place, whatever scope the visit stands in.</param>
/// <param name="Type">The step's type; null for a group's own record.</param>
/// <param name="Group">Whether this is a group's own record.</param>
/// <param name="State">How the instance stands.</param>
/// <param name="Attempt">Which attempt of this visit has run.</param>
/// <param name="Visit">Which visit of the step this is.</param>
/// <param name="StartedAt">
/// The step's first start, which no later attempt, resume or redraw moves; one attempt's own start is its entry's in
/// <see cref="FlowStepMeasure.Attempts"/>; null until it has.
/// </param>
/// <param name="FinishedAt">When the instance ended; null until it has.</param>
/// <param name="Exit">The code the step's own work ended with; null until it has.</param>
/// <param name="Error">Why the step ended as it did, where the code alone cannot say.</param>
/// <param name="SkippedBecause">Why the flow decided not to run it, where it is Skipped.</param>
/// <param name="NotRunBecause">Why the run never reached it, where it is NotRun.</param>
/// <param name="Failure">Where this step's failure left the run; null for every other ending.</param>
/// <param name="EndedByQuestion">The kind of the question whose fail answer ended this step, where one did.</param>
/// <param name="Agent">The agent the step works in (<see cref="FlowStepRecord.Agent"/>); null where it names none, or none was made.</param>
/// <param name="Made">The agent the step makes, as the engine named it (<see cref="FlowStepRecord.Made"/>); null for a step that makes none.</param>
/// <param name="Question">The id of the question the step asks and no answer has come for, or whose answer is still to be carried out (<see cref="FlowStepRecord.Question"/>); null where there is neither.</param>
/// <param name="Handoff">The handoff a stop left, where one was written: its text, who wrote it and why.</param>
/// <param name="Output">The step's output; null where it wrote none.</param>
/// <param name="Item">The work item of the forEach this instance is one of; Missing outside every one.</param>
/// <param name="Index">The item's index; null outside every forEach.</param>
/// <param name="Iteration">The iteration of the repeat this instance is one of; null outside every one.</param>
/// <param name="Answers">The answers the questions of this visit were given that went back into an attempt of it, in the order they were given (<see cref="FlowInstance.Answers"/>).</param>
/// <param name="WaitsOn">What the instance waits on, where it waits.</param>
/// <param name="Assumptions">What the step's agents assumed where a person could have told it, of every attempt of the visit; null where nothing was.</param>
/// <param name="Handlers">What the ending of this step owes and owes no longer: each handler declared beside it, and where it stands.</param>
/// <param name="HandledBy">The handler that took this step's failure, where one did; null where none did.</param>
/// <param name="Leftover">What a repeat that ended with its until still false says it left; null where the loop names none.</param>
/// <param name="RaisedBy">The instance whose ending raised this one - a handler's source, what a visit of the recovery puts right, the reporter of a triage's issue; null for every step the schedule starts.</param>
/// <param name="Direction">The solution a question of it was answered fix with, which its agents are told; null where none was.</param>
/// <param name="NotRunCause">Which kind of reason the step is NotRun for, where it is; null otherwise.</param>
/// <param name="Issue">The pre-existing issue this instance was raised to triage; null for every step the schedule starts.</param>
/// <param name="IssuesOwed">The pre-existing issues this step reported whose triage is not raised yet; null where none is owed.</param>
/// <param name="LeftBy">The handler whose redirect sent the run back past this visit; null where none did.</param>
/// <param name="Cause">What the code alone cannot say of its ending: a refusal over a held lock; none for every other.</param>
/// <param name="Model">The model the agent a create-agent step makes is made for; null where <paramref name="Made"/> is.</param>
/// <param name="Copied">Whether the leg step's attempt let its tree go while its legs work on, every copy made (<see cref="FlowStepRecord.Copied"/>).</param>
/// <param name="Targets">A step of targets' targets, each with where it stands (<see cref="FlowStepRecord.Targets"/>); null for every other step.</param>
/// <param name="RaisedByUpdate">The plan update this instance was raised to plan, by its id; null for every step an update did not raise.</param>
/// <param name="Told">Each line of the step's log of its tellings by plan updates, as the instance holds them (<see cref="FlowStepTellings.Lines"/>): those its records named, then those told since; null where none did.</param>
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
/// <param name="Retried">A visit that failed whose next visit is owed in its place - a group's retry, an always step's next session, or a visit of the recovery whose retry waits (<see cref="FlowStepRecord.Retried"/>); null for every other.</param>
/// <param name="CarriesOn">An item's own: the instance whose work item it carries on, where that can be told (<see cref="FlowStepRecord.CarriesOn"/>); null otherwise.</param>
/// <param name="InPlaceOf">A group's visit after its first: the visit whose place it took, or itself (<see cref="FlowStepRecord.InPlaceOf"/>); null otherwise.</param>
/// <param name="MayCarryOn">An item's own, where which work item it carries on cannot be told: each instance whose work item it may carry on (<see cref="FlowStepRecord.MayCarryOn"/>); null otherwise.</param>
/// <param name="MayCarryOnAlone">Where <paramref name="MayCarryOn"/> names one: whether no other item may carry that one on (<see cref="FlowStepRecord.MayCarryOnAlone"/>), written only where it is so; null otherwise.</param>
public sealed record FlowSnapshotStep(
    string Instance,
    FlowScope.Placed Place,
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
    IReadOnlyList<FlowStepToldLine>? Told = null,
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
    string? InPlaceOf = null,
    IReadOnlyList<string>? MayCarryOn = null,
    bool? MayCarryOnAlone = null) : IRecordEntry
{
    /// <summary>
    /// How far the step's log of tellings read as the session took the run up (<see cref="FlowStepRecord.ToldKept"/>): where
    /// the session's records go on appending to it, the first lines of <see cref="Told"/> being those; null for a step the
    /// session made, and for one whose record named no log.
    /// </summary>
    internal FlowStepToldKept? ToldKept { get; init; }

    /// <summary>
    /// The hold or let-go of its machine that is all that changed of the step since it was said as <see cref="HeldOver"/> holds
    /// it (<see cref="FlowInstance.Hold"/>); null where anything else changed. A write of the run's records whose last write
    /// said the step so says the hold alone, and writes no file of the step's own (<see cref="FlowStepHold"/>).
    /// </summary>
    internal FlowStepHold? Hold { get; init; }

    /// <summary>
    /// The step as it was said before <see cref="Hold"/>, held weakly - no step said is kept alive by the one said after it, so
    /// a step held n times keeps no chain of n - and alive where it matters: where the run's records still hold it as the one
    /// they last wrote. Null where <see cref="Hold"/> is.
    /// </summary>
    internal WeakReference<FlowSnapshotStep>? HeldOver { get; init; }

    /// <summary>The instance's id, which the steps said hold it once under (<see cref="FlowStepsSaid"/>).</summary>
    string IRecordEntry.Id => Instance;

    /// <summary>The step's class, which what holds whole classes of steps holds as one (<see cref="FlowWaitClass"/>): told of what it is alone, never recorded, for a reader tells it of the definition.</summary>
    internal FlowWaitClass WaitClass { get; init; }

    /// <summary>A step not started the admission walk did not decide: the number of the queue it waits in (<see cref="FlowStepRecord.Queue"/>), its <see cref="WaitsOn"/> empty; null for every other.</summary>
    public int? Queue { get; init; }

    /// <summary>Of a step that names its queue, in a queue told per step: the tree of its own it claims (<see cref="FlowStepRecord.OwnTree"/>); null for every other.</summary>
    public FlowStepOwnTree? OwnTree { get; init; }

    /// <summary>The place its record took in the run's records as the session took the run up (<see cref="FlowInstance.Recorded"/>): never recorded, for a reader tells it of the records themselves; null for a step the session made.</summary>
    internal long? Recorded { get; init; }

    /// <summary>A group's visit that failed by itself: what it ends with (<see cref="FlowStepRecord.Failing"/>); null for every other.</summary>
    public FlowGroupFailing? Failing { get; init; }

    /// <summary>The question whose plan the step makes, by its id, where one raised it (<see cref="WorkflowStep.RaisedByPlan"/>); null for every other step.</summary>
    public string? PlansFor { get; init; }

    /// <summary>An instance whose making passed a cap on the run's instances (<see cref="FlowStepRecord.PastTheCap"/>); null for every other.</summary>
    public bool? PastTheCap { get; init; }

    /// <summary>A new attempt a session that takes the run up made, not admitted yet (<see cref="FlowStepRecord.AdmissionOwed"/>); null for every other.</summary>
    public bool? AdmissionOwed { get; init; }

    /// <summary>What a test step its <c>when</c> skipped took out of the run's record of affected tests (<see cref="FlowStepRecord.TookOut"/>); null for every other.</summary>
    public FlowTookOut? TookOut { get; init; }

    /// <summary>A visit a person's answer to its failure skipped (<see cref="FlowStepRecord.SkippedOverItsFailure"/>); null for every other.</summary>
    public bool? SkippedOverItsFailure { get; init; }

    /// <summary>A triage given up whose issue is there still (<see cref="FlowStepRecord.LeavesItsIssue"/>); null for every other.</summary>
    public bool? LeavesItsIssue { get; init; }

    /// <summary>A triage whose issue was solved though a workaround or a plan of it was chosen (<see cref="FlowStepRecord.SolvedSince"/>); null for every other.</summary>
    public bool? SolvedSince { get; init; }

    /// <summary>The triages whose issues a step waits for no more (<see cref="FlowStepRecord.WaitsCut"/>); null where there is none.</summary>
    public IReadOnlyList<string>? WaitsCut { get; init; }

    /// <summary>A create-agent step whose agent counts in a use's own pool (<see cref="FlowStepRecord.OwnPool"/>); null for every other.</summary>
    public bool? OwnPool { get; init; }

    /// <summary>A visit of the check that opens the rounds updates owe work to: the owed work it was handed (<see cref="FlowStepRecord.Joined"/>); null for every other.</summary>
    public IReadOnlyList<FlowJoined>? Joined { get; init; }

    /// <summary>Where the visit's first attempt began, where a later one began since (<see cref="FlowStepRecord.FirstAttemptBegan"/>); null for every other.</summary>
    public long? FirstAttemptBegan { get; init; }

    /// <summary>Where each value a group carries on came from, or a pause step's question (<see cref="FlowStepRecord.Origins"/>); null for every other.</summary>
    public IReadOnlyList<FlowOriginHeld>? Origins { get; init; }

    /// <summary>
    /// Never: a step is made again only where its instance changed (<see cref="FlowStepsSaid.Say"/>), so another object under
    /// its id is another step, and what is written of one is its record (<see cref="FlowRunRecords.StepRecordOf"/>), never
    /// this.
    /// </summary>
    /// <param name="other">The other step of this id.</param>
    bool IRecordEntry.IsWrittenAs(IRecordEntry other) => false;

    /// <summary>The declared step's path among the flow, made as it is asked for (<see cref="FlowScope.Placed.Path"/>): for a text alone, never to tell one step from another.</summary>
    public string Step => Place.Path;

    /// <summary>
    /// Where this is a visit of a recovery, in whatever scope it stands (<see cref="FlowScope.Placed.IsRecoveryVisit"/>): the
    /// instance it was raised for - the step whose failure it took, or the triage whose issue it fixes; null for every other
    /// step.
    /// </summary>
    internal string? Recovers => Place.IsRecoveryVisit(RaisedBy is not null) ? RaisedBy : null;

    /// <summary>Where this is a visit of the recovery at work, by the engine's own rule of it (<see cref="FlowInstance.IsAtWork"/>): the instance it works on; null for every other step.</summary>
    internal string? AtWorkOn => FlowInstance.IsAtWork(State, EndedFor, Question) ? Recovers : null;
}
