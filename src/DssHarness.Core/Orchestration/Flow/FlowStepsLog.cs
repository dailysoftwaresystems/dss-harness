using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// How a time a run's step log holds is written and read: as <see cref="FlowTimeConverter"/> writes one, to the millisecond -
/// what passes between two changes of a run is often less than a second.
/// </summary>
internal sealed class FlowMomentConverter : JsonConverter<DateTimeOffset>
{
    /// <summary>The one form such a time is written in.</summary>
    public const string Form = FlowTimeConverter.Form + ".fff";

    /// <summary><paramref name="at"/> as it is written and read back: in UTC, cut to the millisecond.</summary>
    /// <param name="at">A moment.</param>
    public static DateTimeOffset Cut(DateTimeOffset at)
        => new(at.UtcTicks - (at.UtcTicks % TimeSpan.TicksPerMillisecond), TimeSpan.Zero);

    /// <inheritdoc/>
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => FlowTimeConverter.Read(ref reader, Form);

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(FlowTimeConverter.Written(value, Form));
    }
}

/// <summary>
/// One change of a run's steps, as one line of its step log says it (<see cref="FlowStepsLog"/>): what it takes back and what
/// it puts, every other step standing as the lines before it left it - so a change costs what it changed, however many steps
/// the run has. The first line of a log says whose it is and what the run was started with.
/// </summary>
/// <param name="At">When the change was taken.</param>
/// <param name="Inputs">The values the run was started with, by input name: in the first line, and in a later one only where they differ.</param>
/// <param name="Drop">The ids of the steps the run took back, taken out before <paramref name="Put"/> is put in; one no line before holds is gone already.</param>
/// <param name="Put">
/// The whole record of each step made or changed, in the order the run made them, so a parent comes before its child: in the
/// place of the one of its id, or after every other where there is none. A step's record says its own words alone - or,
/// for a ready step the admission walk did not decide, no words and the queue it waits in alone (<see cref="FlowStepRecord.Queue"/>),
/// with the tree of its own it claims there in a queue told per step (<see cref="FlowStepRecord.OwnTree"/>): what holds a whole
/// class of steps, every step outside a plan update's planning, the steps of a queue, or those past a tree's place, is said once in
/// <paramref name="Waits"/>.
/// </param>
/// <param name="Waits">
/// What turned since the line before of what holds the run's steps as one - the word of a class, the hold of a plan update,
/// a queue's word, the place of a tree past which the steps of a queue told per step that claim it alike wait on a claim, the
/// quiet - each once for every step it holds, and each
/// step the run took back, as it stood (<see cref="FlowWaitEntry"/>), taken after <paramref name="Put"/>.
/// </param>
/// <param name="Origins">
/// Where each value a record of <paramref name="Put"/> is the first to name came from, whole, with each origin those read that
/// no line before says (<see cref="FlowOrigin"/>): said once, and named by its number from then on.
/// </param>
/// <param name="Holds">
/// Each hold or let-go of a running step's attempt by its machine that is all that changed of the step since the line that
/// last put it (<see cref="FlowStepHold"/>): the change alone, folded onto the step's record after <paramref name="Put"/>, so
/// a step held and let go n times is written in bytes linear in n, never its record whole again at each.
/// </param>
/// <param name="Redirects">What turned of the redirects the run owes since the line before (<see cref="FlowRedirectsTurn"/>); null where nothing did.</param>
internal sealed record FlowStepsLine(
    [property: JsonConverter(typeof(FlowMomentConverter))] DateTimeOffset At,
    IReadOnlyDictionary<string, string>? Inputs = null,
    IReadOnlyList<string>? Drop = null,
    IReadOnlyList<FlowStepRecord>? Put = null,
    IReadOnlyList<FlowWaitEntry>? Waits = null,
    IReadOnlyList<FlowOriginKept>? Origins = null,
    IReadOnlyList<FlowStepHold>? Holds = null,
    FlowRedirectsTurn? Redirects = null)
{
    /// <summary>The form of the log, which its first line says and no other: <see cref="FlowStepsLog.Schema"/>.</summary>
    [JsonPropertyOrder(-2)]
    public int? Schema { get; init; }

    /// <summary>The run's name, which the log's first line says and no other.</summary>
    [JsonPropertyOrder(-1)]
    public string? Run { get; init; }

    /// <summary>The first line of the log of <paramref name="now"/>: whose it is, what the run was started with, every step of it, every redirect it owes, and what holds its steps as one where anything does (<paramref name="waits"/>, <see cref="FlowWaitEntry"/>).</summary>
    /// <param name="now">The run's state.</param>
    /// <param name="at">When it was taken.</param>
    /// <param name="waits">What holds its steps as one - classes, the hold, queues, trees' places, the quiet, take-backs; null where nothing does, every step's record saying all it waits on.</param>
    public static FlowStepsLine First(FlowFile now, DateTimeOffset at, FlowWaitsStanding? waits = null)
    {
        ArgumentNullException.ThrowIfNull(now);

        var origins = FlowOriginKept.Reached(NamedIn(now.Steps), now.Origins, _ => false);

        return new(at, now.Inputs, Put: now.Steps is [_, ..] ? now.Steps : null, Waits: (waits ?? FlowWaitsStanding.None).Since(null, at) is [_, ..] said ? said : null, Origins: origins is [_, ..] ? origins : null, Redirects: FlowRedirectsTurn.Since(FlowRedirectRecord.Held(now.Redirects), before: null)) { Schema = FlowStepsLog.Schema, Run = now.Run };
    }

    /// <summary>
    /// The line that makes <paramref name="said"/> the inputs, the steps and the redirects owed of <paramref name="now"/>, and what holds them as
    /// one <paramref name="waits"/> (<see cref="FlowWaitEntry"/>): the log's first where it holds nothing, and else what
    /// differs, by the one rule of it (<see cref="RecordEntries{T}.Since"/>, <see cref="FlowWaitsStanding.Since"/>). Null
    /// where nothing does. A state handed whole, whose every step's record says all it waits on, is given no
    /// <paramref name="waits"/>: whatever the log says holds a class is lifted.
    /// </summary>
    /// <param name="said">What the log holds; null where it holds no line.</param>
    /// <param name="now">The run's state.</param>
    /// <param name="at">When it was taken.</param>
    /// <param name="waits">What holds its steps as one - classes, the hold, queues, trees' places, the quiet, take-backs; null where nothing does.</param>
    /// <param name="holds">
    /// The holds and let-goes that are all that changed of their steps since they were last written, folded after what the
    /// line puts (<see cref="Holds"/>): <paramref name="now"/> says each of those steps as it stood before its hold.
    /// </param>
    public static FlowStepsLine? Between(FlowStepsHeld? said, FlowFile now, DateTimeOffset at, FlowWaitsStanding? waits = null, IReadOnlyList<FlowStepHold>? holds = null)
    {
        ArgumentNullException.ThrowIfNull(now);

        if (said is null)
        {
            return First(now, at, waits) with { Holds = holds is [_, ..] ? holds : null };
        }

        var (dropped, put) = RecordEntries<FlowStepRecord>.Over(now.Steps).Since(said.Steps);
        var inputs = said.Inputs.Count == now.Inputs.Count && now.Inputs.All(input => said.Inputs.TryGetValue(input.Key, out var value) && string.Equals(value, input.Value, StringComparison.Ordinal));

        return Of(dropped, put, at, inputs ? null : now.Inputs, (waits ?? FlowWaitsStanding.None).Since(said.Waits, at), FlowOriginKept.Reached(NamedIn(put), now.Origins, said.Origins.ContainsKey), holds, FlowRedirectsTurn.Since(FlowRedirectRecord.Held(now.Redirects), said.Redirects));
    }

    /// <summary>The numbers of the origins <paramref name="steps"/> name.</summary>
    internal static IEnumerable<long> NamedIn(IEnumerable<FlowStepRecord> steps) => steps.SelectMany(step => step.Origins ?? []).Select(origin => origin.Number);

    /// <summary>The line that takes back each step of <paramref name="dropped"/>, then puts each of <paramref name="put"/>, then folds each hold of <paramref name="holds"/>, then takes the turns <paramref name="waits"/> says; null where it would say nothing.</summary>
    /// <param name="dropped">The ids of the steps taken back.</param>
    /// <param name="put">The record of each step made or changed, in the order the run made them.</param>
    /// <param name="at">When the change was taken.</param>
    /// <param name="inputs">The run's inputs, where they changed; null where they did not.</param>
    /// <param name="waits">What turned of what holds whole classes of the steps; null or empty where nothing did.</param>
    /// <param name="origins">Each origin <paramref name="put"/> is the first to name, with those it read; null or empty where none is.</param>
    /// <param name="holds">Each hold or let-go that is all that changed of its step since it was last written (<see cref="Holds"/>); null or empty where none is.</param>
    /// <param name="redirects">What turned of the redirects the run owes; null where nothing did.</param>
    public static FlowStepsLine? Of(IReadOnlyList<string> dropped, IReadOnlyList<FlowStepRecord> put, DateTimeOffset at, IReadOnlyDictionary<string, string>? inputs = null, IReadOnlyList<FlowWaitEntry>? waits = null, IReadOnlyList<FlowOriginKept>? origins = null, IReadOnlyList<FlowStepHold>? holds = null, FlowRedirectsTurn? redirects = null)
    {
        ArgumentNullException.ThrowIfNull(dropped);
        ArgumentNullException.ThrowIfNull(put);

        return inputs is null && dropped.Count == 0 && put.Count == 0 && waits is not [_, ..] && holds is not [_, ..] && redirects is null
            ? null
            : new(at, inputs, dropped.Count == 0 ? null : dropped, put.Count == 0 ? null : put, waits is [_, ..] ? waits : null, origins is [_, ..] ? origins : null, holds is [_, ..] ? holds : null, redirects);
    }

    /// <summary>Why this line may not follow what <paramref name="held"/> holds; null where it may. What each record of it says is the whole state's to hold (<see cref="FlowFile.Problem"/>).</summary>
    /// <param name="held">What the lines before it come to; null where it is the first.</param>
    public string? Problem(FlowStepsHeld? held)
    {
        var problem = held is null
            ? string.IsNullOrWhiteSpace(Run) ? "it names no run" : Inputs is null ? "it says not what the run was started with" : null
            : Schema is not null || Run is not null ? "it says whose log it is, which the first line alone does" : null;

        if (problem is not null)
        {
            return problem;
        }

        var put = new HashSet<string>(StringComparer.Ordinal);
        return Put?.FirstOrDefault(step => !put.Add(step.Instance)) is { } twice ? $"it puts '{twice.Instance}' twice"
            : Waits?.Select(entry => entry.Problem()).FirstOrDefault(why => why is not null) is { } wait ? wait
            : HoldsProblem(held) is { } hold ? hold
            : Redirects?.Problem(held?.Redirects) is { } redirect ? redirect
            : OriginsProblem(held);
    }

    /// <summary>
    /// What is wrong with its holds; null when nothing is: one that is none (<see cref="FlowStepHold.Problem()"/>), two of one
    /// step, and one that does not follow the record it is folded onto - the one this line puts, or else the one the lines before
    /// it leave - which is none, says no running attempt of that number, or counts a hold other than the one before it
    /// (<see cref="FlowStepMeasure.Holds"/>). Each step it holds is looked up once.
    /// </summary>
    private string? HoldsProblem(FlowStepsHeld? held)
    {
        if (Holds is not { Count: > 0 } holds)
        {
            return null;
        }

        var put = Put is { Count: > 0 } records ? RecordEntries<FlowStepRecord>.Over(records) : null;
        var dropped = Drop is { Count: > 0 } ids ? new HashSet<string>(ids, StringComparer.Ordinal) : null;
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var hold in holds)
        {
            if (hold.Problem() is { } problem)
            {
                return problem;
            }

            if (!seen.Add(hold.Instance))
            {
                return $"it holds '{hold.Instance}' twice";
            }

            var record = put?.Of(hold.Instance) ?? (dropped?.Contains(hold.Instance) == true ? null : held?.Steps.Of(hold.Instance));

            if (hold.Follows(record) is { } why)
            {
                return why;
            }
        }

        return null;
    }

    /// <summary>
    /// What is wrong with its origins; null when nothing is: one that is none (<see cref="FlowOriginKept.Problem"/>), a number
    /// said before, and a number an origin or a record of it names that no line says - for an origin is said in the line that
    /// first names it.
    /// </summary>
    private string? OriginsProblem(FlowStepsHeld? held)
    {
        var said = new HashSet<long>();

        foreach (var origin in Origins ?? [])
        {
            if (origin is null)
            {
                return "it holds an origin that says nothing";
            }

            if (origin.Problem() is { } problem)
            {
                return problem;
            }

            if (held?.Origins.ContainsKey(origin.Number) == true || !said.Add(origin.Number))
            {
                return $"it says origin {origin.Number.ToString(CultureInfo.InvariantCulture)}, which is said already";
            }
        }

        foreach (var origin in Origins ?? [])
        {
            if (origin.Reads.SelectMany(read => read.From ?? []).FirstOrDefault(from => !Known(from.Number)) is { } unsaid)
            {
                return string.Create(CultureInfo.InvariantCulture, $"origin {origin.Number} read origin {unsaid.Number}, which no line says");
            }
        }

        foreach (var step in Put ?? [])
        {
            if (step.Origins?.FirstOrDefault(origin => origin is not null && !Known(origin.Number)) is { } unsaid)
            {
                return $"'{step.Instance}' names origin {unsaid.Number.ToString(CultureInfo.InvariantCulture)}, which no line says";
            }
        }

        return null;

        bool Known(long number) => said.Contains(number) || held?.Origins.ContainsKey(number) == true;
    }

    /// <summary>
    /// What is wrong with the redirects it says decided and with the records it puts, as records of the run whose instances <paramref name="ids"/> holds
    /// (<see cref="FlowStepRecord.Problem(FlowInstanceTree)"/>), then as a line of the run's log of steps puts them, which
    /// never says the question a step's attempt asks (<see cref="FlowStepRecord.AskingAmong"/>); null when nothing is.
    /// </summary>
    /// <param name="ids">The run's instances.</param>
    public string? Problem(FlowInstanceTree ids)
        => Redirects?.Decided?.Select(redirect => redirect.Problem(ids)).FirstOrDefault(problem => problem is not null) is { } redirect ? $"its redirects: {redirect}"
            : Put is null ? null
            : Put.Select(step => step.Problem(ids)).FirstOrDefault(problem => problem is not null) is { } problem ? $"its steps hold one that is not a record: {problem}"
            : FlowStepRecord.AskingAmong(Put);
}

/// <summary>
/// What turned of the redirects a run owes, as a line of its step log says it in the line of the steps' own change - so a
/// redirect decided, and what its deciding changed of the run's steps, are the run's together or not at all: which are
/// settled, each redirect decided since, whole, and what each asks now that asked another before. Every other one owed
/// stands as the lines before left it, so a redirect decided costs what it resets, however many others are owed.
/// </summary>
/// <param name="Settled">The number of each redirect the run owes no more, made, given up or dropped, taken out first; one no line before holds is gone already.</param>
/// <param name="Decided">Each redirect decided, in the order they were (<see cref="FlowRedirectRecord"/>).</param>
/// <param name="Asks">What each redirect owed before asks before it goes, where that changed: all that ever changes of one.</param>
internal sealed record FlowRedirectsTurn(IReadOnlyList<long>? Settled = null, IReadOnlyList<FlowRedirectRecord>? Decided = null, IReadOnlyList<FlowRedirectAsks>? Asks = null)
{
    /// <summary>What turns <paramref name="before"/> into <paramref name="now"/>, by the one rule of it (<see cref="RecordEntries{T}.Since"/>); null where nothing differs.</summary>
    /// <param name="now">The redirects the run owes.</param>
    /// <param name="before">Those the lines before say it owes; null for none.</param>
    public static FlowRedirectsTurn? Since(RecordEntries<FlowRedirectRecord> now, RecordEntries<FlowRedirectRecord>? before)
    {
        ArgumentNullException.ThrowIfNull(now);

        var (settled, put) = now.Since(before ?? RecordEntries<FlowRedirectRecord>.None());
        var gone = new HashSet<string>(settled, StringComparer.Ordinal);
        List<FlowRedirectRecord> decided = [];
        List<FlowRedirectAsks> asks = [];

        foreach (var redirect in put)
        {
            var id = FlowRedirectRecord.IdOf(redirect.N!.Value);

            if (gone.Contains(id) || before?.Of(id) is not { } was || !was.SaysTheSameAs(redirect))
            {
                decided.Add(redirect);
            }
            else if (!string.Equals(was.Question, redirect.Question, StringComparison.Ordinal))
            {
                asks.Add(new FlowRedirectAsks(redirect.N.Value, redirect.Question));
            }
        }

        return settled.Count + decided.Count + asks.Count == 0
            ? null
            : new(
                settled is [_, ..] ? [.. settled.Select(id => long.Parse(id, CultureInfo.InvariantCulture))] : null,
                decided is [_, ..] ? decided : null,
                asks is [_, ..] ? asks : null);
    }

    /// <summary><paramref name="before"/> with this turn, which may follow it (<see cref="Problem"/>): at the cost of what it names.</summary>
    /// <param name="before">Those the lines before say the run owes.</param>
    public RecordEntries<FlowRedirectRecord> After(RecordEntries<FlowRedirectRecord> before)
    {
        ArgumentNullException.ThrowIfNull(before);

        return before.With(
            (Settled ?? []).Select(FlowRedirectRecord.IdOf),
            [.. Decided ?? [], .. (Asks ?? []).Select(asks => before.Of(FlowRedirectRecord.IdOf(asks.N))! with { Question = asks.Question })]);
    }

    /// <summary>What is wrong with it after the lines before; null when nothing is.</summary>
    /// <param name="before">Those the lines before say the run owes; null where it is the first.</param>
    public string? Problem(RecordEntries<FlowRedirectRecord>? before)
    {
        var settled = new HashSet<long>(Settled ?? []);
        var named = new HashSet<long>();

        foreach (var redirect in Decided ?? [])
        {
            if ((redirect.N is null ? "it says no number of its own" : redirect.Problem()) is { } problem)
            {
                return $"its redirects: {problem}";
            }

            if (!named.Add(redirect.N!.Value))
            {
                return string.Create(CultureInfo.InvariantCulture, $"it says redirect {redirect.N} twice");
            }
        }

        foreach (var asks in Asks ?? [])
        {
            if (!named.Add(asks.N))
            {
                return string.Create(CultureInfo.InvariantCulture, $"it says redirect {asks.N} twice");
            }

            if (settled.Contains(asks.N) || before?.Of(FlowRedirectRecord.IdOf(asks.N)) is null)
            {
                return string.Create(CultureInfo.InvariantCulture, $"it says what redirect {asks.N} asks, which no line says is owed");
            }

            if (asks.Question is { } question && !FlowQuestionIds.IsWellFormed(question))
            {
                return $"its redirects: '{question}' is not a question's id";
            }
        }

        return null;
    }
}

/// <summary>What a redirect the run owes asks before it goes, where that changed (<see cref="FlowRedirectsTurn.Asks"/>).</summary>
/// <param name="N">The redirect's number (<see cref="FlowRedirectRecord.N"/>).</param>
/// <param name="Question">The question it asks; null where it asks none any more.</param>
internal sealed record FlowRedirectAsks(long N, string? Question = null);

/// <summary>
/// One hold or let-go of a running step's attempt by its machine (<see cref="IFlowRunEvents.Held"/>), as a line of the run's
/// step log says it where it is all that changed of the step since the step was last written (<see cref="FlowStepsLine.Holds"/>):
/// the change alone - what its machine holds it on now, who stands ahead, and what of its measure the change moved that no
/// reader can work out of the record as it is written, which says its times to the second: the seconds of the wait it closed
/// and of the run it closed, each as the engine counted them, which the step's measure adds as the engine added them - its
/// run time is its entries' alone (<see cref="FlowStepAttempt.Ran"/>), never one a hold says. So a step's record, whose runs grow with every let-go, is never written whole again for one,
/// and its own file (<see cref="OrchestratorLayout.StepRecordFileName"/>) is rewritten only where the step itself changes.
/// The one owner of what a hold does to a step: the engine takes one by it (<see cref="Of"/>), and every reader folds it onto
/// the record it follows by the same rule (<see cref="Over"/>) - the log's reader (<see cref="FlowStepsHeld.After"/>), so the
/// run's state, its listing and its report read it, and a resume, onto the step's own record (<see cref="Onto"/>).
/// </summary>
/// <param name="Instance">The step's id.</param>
/// <param name="N">
/// Which of the step's holds and let-goes it is, from 1, as its measure counts them (<see cref="FlowStepMeasure.Holds"/>): what
/// places it after the record it follows, and tells a resume which of them the step's own record holds already.
/// </param>
/// <param name="Attempt">The attempt in flight.</param>
/// <param name="At">When the machine told it.</param>
/// <param name="On">What its machine holds every leg of the attempt still to run on, in a record's words; null where it lets one start.</param>
/// <param name="Ahead">Who stands ahead in the machine's queue, as the machine told it; null where it told none.</param>
/// <param name="Waited">The seconds of the wait it closed, exact as the clock gave them; null where it closed none.</param>
/// <param name="Ran">The seconds of the attempt's run it closed, exact as the clock gave them; null where it closed none.</param>
internal sealed record FlowStepHold(
    string Instance,
    int N,
    int Attempt,
    [property: JsonConverter(typeof(FlowMomentConverter))] DateTimeOffset At,
    IReadOnlyList<string>? On = null,
    IReadOnlyList<QueueAhead>? Ahead = null,
    double? Waited = null,
    double? Ran = null)
{
    /// <summary>
    /// The hold or let-go the machine of step <paramref name="instance"/> tells of attempt <paramref name="attempt"/> at
    /// <paramref name="at"/>, and the step's measure after it: the attempt's run closed while it is held and opened as it is let
    /// go, the wait settled on what it is held on (<see cref="FlowStepMeasure.Waiting"/>), and the hold counted. A measure
    /// drawn by none is made ready as it is told.
    /// </summary>
    /// <param name="instance">The step's id.</param>
    /// <param name="measure">The step's measure; null where the run has not drawn it.</param>
    /// <param name="attempt">The attempt in flight.</param>
    /// <param name="on">What its machine holds it on now; empty where it lets a leg start.</param>
    /// <param name="ahead">Who stands ahead in the machine's queue; empty where it told none.</param>
    /// <param name="at">Now, as the engine's clock says it.</param>
    public static (FlowStepHold Hold, FlowStepMeasure Measure) Of(string instance, FlowStepMeasure? measure, int attempt, IReadOnlyList<string> on, IReadOnlyList<QueueAhead> ahead, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(on);
        ArgumentNullException.ThrowIfNull(ahead);

        var before = measure ?? new FlowStepMeasure(ReadyAt: at);
        var closes = on is [_, ..] ? before.EntryOf(attempt)?.Closing(at) : null;
        var told = new FlowStepHold(instance, (before.Holds ?? 0) + 1, attempt, at, on is [_, ..] ? on : null, ahead is [_, ..] ? ahead : null, before.Closing(on, at), closes);
        return (told, told.Moved(before));
    }

    /// <summary>
    /// <paramref name="record"/>, the step's record as it stood before this hold (<see cref="Follows"/>), with it: what it waits
    /// on its machine's words, and its measure moved as the engine moved it - the wait and the run it closed by the seconds it
    /// carries, never seconds counted again from the times the record says to the second.
    /// </summary>
    /// <param name="record">The step's record before it.</param>
    public FlowStepRecord Over(FlowStepRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return record with { WaitsOn = On ?? [], Measure = Moved(record.Measure ?? new FlowStepMeasure(ReadyAt: At)) };
    }

    /// <summary>
    /// <paramref name="record"/>, a step's own record, with each of <paramref name="holds"/> - the step's holds since the run's
    /// log last put it, in order - that it does not hold yet folded onto it (<see cref="Over"/>): those that follow it, one
    /// after the other. One it holds already - written after them, by a change of the step a crash left the log without -
    /// is passed over, and so is every one past a hold it does not follow; linear in the holds.
    /// </summary>
    /// <param name="record">The step's own record.</param>
    /// <param name="holds">Its holds since the log last put it; null where it has none.</param>
    public static FlowStepRecord Onto(FlowStepRecord record, IReadOnlyList<FlowStepHold>? holds)
    {
        ArgumentNullException.ThrowIfNull(record);

        foreach (var hold in holds ?? [])
        {
            if (hold.Follows(record) is null)
            {
                record = hold.Over(record);
            }
        }

        return record;
    }

    /// <summary>
    /// Why this hold does not follow <paramref name="record"/>, the record of its step it is folded onto; null where it does:
    /// the step runs the attempt it holds, and counts the hold before this one.
    /// </summary>
    /// <param name="record">The step's record; null where none is held.</param>
    public string? Follows(FlowStepRecord? record)
        => record is null ? $"it holds '{Instance}', which no line puts"
            : record.State != nameof(FlowInstanceState.Running) || record.Attempt != Attempt
                ? string.Create(CultureInfo.InvariantCulture, $"it holds attempt {Attempt} of '{Instance}', whose record says {record.State} on attempt {record.Attempt}")
            : (record.Measure?.Holds ?? 0) + 1 != N
                ? string.Create(CultureInfo.InvariantCulture, $"it holds '{Instance}' as its hold {N}, and its record counts {record.Measure?.Holds ?? 0}")
            : null;

    /// <summary>What is wrong with this hold, as one; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Instance) ? "a hold names no step"
            : N < 1 ? string.Create(CultureInfo.InvariantCulture, $"a hold of '{Instance}' is numbered {N}, and the first is 1")
            : Attempt < 1 ? string.Create(CultureInfo.InvariantCulture, $"a hold of '{Instance}' is of attempt {Attempt}, and the first is 1")
            : On is { Count: 0 } ? $"a hold of '{Instance}' holds it on nothing, which a let-go says by naming no cause"
            : On?.Any(string.IsNullOrWhiteSpace) == true ? $"a hold of '{Instance}' names a cause that says nothing"
            : Waited is { } waited && !(waited >= 0 && double.IsFinite(waited)) ? $"a hold of '{Instance}' closed a wait of {waited.ToString(CultureInfo.InvariantCulture)} seconds"
            : Ran is { } ran && !(ran >= 0 && double.IsFinite(ran)) ? $"a hold of '{Instance}' closed a run of {ran.ToString(CultureInfo.InvariantCulture)} seconds"
            : null;

    /// <summary><paramref name="measure"/> with this hold: the attempt's run closed with the seconds it closed or opened, the wait settled with the seconds it closed, and the hold counted.</summary>
    private FlowStepMeasure Moved(FlowStepMeasure measure)
        => measure.Held(Attempt, held: On is not null, At, Ran).WaitingClosed(On ?? [], At, Ahead, Waited) with { Holds = N };
}

/// <summary>A run's inputs, its steps and the redirects it owes, as the lines of its step log come to them.</summary>
/// <param name="Run">The run's name.</param>
/// <param name="Inputs">The values the run was started with, by input name.</param>
/// <param name="Steps">Every step instance, in the order the run made them, each record saying its own words.</param>
internal sealed record FlowStepsHeld(string Run, IReadOnlyDictionary<string, string> Inputs, RecordEntries<FlowStepRecord> Steps)
{
    /// <summary>
    /// Each step's holds and let-goes since the line that last put it, in order, by the step's id (<see cref="FlowStepsLine.Holds"/>):
    /// what a resume folds onto the step's own record, which none of them rewrote (<see cref="FlowStepHold.Onto"/>).
    /// </summary>
    public ImmutableDictionary<string, ImmutableList<FlowStepHold>> HoldsSincePut { get; init; } = ImmutableDictionary.Create<string, ImmutableList<FlowStepHold>>(StringComparer.Ordinal);

    /// <summary>The redirects the run owes, in the order decided, as the lines said them (<see cref="FlowStepsLine.Redirects"/>).</summary>
    public RecordEntries<FlowRedirectRecord> Redirects { get; init; } = RecordEntries<FlowRedirectRecord>.None();

    /// <summary>What holds whole classes of the steps, standing and as it turned, as the lines said it.</summary>
    public FlowWaitsStanding Waits { get; init; } = FlowWaitsStanding.None;

    /// <summary>Each origin the lines said, by its number, whether a record names it still or none does (<see cref="FlowStepsLine.Origins"/>).</summary>
    public ImmutableDictionary<long, FlowOriginKept> Origins { get; init; } = ImmutableDictionary<long, FlowOriginKept>.Empty;

    /// <summary>The moment of the last line: what a reader tells the steps' waits at.</summary>
    public DateTimeOffset At { get; init; }

    /// <summary><paramref name="held"/> with the change <paramref name="line"/> says, which may follow it (<see cref="FlowStepsLine.Problem(FlowStepsHeld)"/>): at the cost of the steps and the turns the line names.</summary>
    /// <param name="held">What the lines before it come to; null where it is the first.</param>
    /// <param name="line">The line.</param>
    public static FlowStepsHeld After(FlowStepsHeld? held, FlowStepsLine line)
    {
        ArgumentNullException.ThrowIfNull(line);

        var before = held ?? new FlowStepsHeld(line.Run!, line.Inputs!, RecordEntries<FlowStepRecord>.None());
        var steps = before.Steps.With(line.Drop ?? [], line.Put ?? []);
        var since = before.HoldsSincePut;

        if (!since.IsEmpty && (line.Drop is [_, ..] || line.Put is [_, ..]))
        {
            since = since.RemoveRange([.. line.Drop ?? [], .. (line.Put ?? []).Select(step => step.Instance)]);
        }

        // Each hold folded onto the record its step stands at, by the one owner of the fold, and kept since that put.
        if (line.Holds is [_, ..] holds)
        {
            steps = steps.With([], [.. holds.Select(hold => hold.Over(steps.Of(hold.Instance)!))]);
            since = since.SetItems(holds.Select(hold => KeyValuePair.Create(hold.Instance, (since.GetValueOrDefault(hold.Instance) ?? []).Add(hold))));
        }

        return before with
        {
            Inputs = line.Inputs ?? before.Inputs,
            Steps = steps,
            Waits = line.Waits is [_, ..] waits ? before.Waits.After(waits, line.At) : before.Waits,
            Origins = line.Origins is [_, ..] origins ? before.Origins.AddRange(origins.Select(origin => KeyValuePair.Create(origin.Number, origin))) : before.Origins,
            Redirects = line.Redirects?.After(before.Redirects) ?? before.Redirects,
            At = line.At,
            HoldsSincePut = since,
        };
    }
}

/// <summary>
/// The log a run's inputs and steps are kept in, <c>steps.jsonl</c>: a line for each change of them
/// (<see cref="FlowStepsLine"/>), appended and on the disk before the run's facts name it (<see cref="FlowState.Log"/>), which
/// is what makes it the run's. The one reader and the one writer of it; <see cref="OrchestrationStore"/> holds the run's
/// section around each write, and writes the facts in it.
/// </summary>
/// <remarks>
/// <para>
/// The facts say how many bytes of the log are the run's (<see cref="FlowStepsAt.Through"/>). Those are never changed and
/// never cut, so a reader that read the facts reads what they say, whatever a session writes meanwhile; what stands after
/// them - a line whose facts were never written, or half of one - is read by no one, and cut by the next write or the next
/// open. A crash at any moment so leaves the run as it stood before a change or after it, and never between.
/// </para>
/// <para>
/// A writer opens the log at its first write and holds it until it is let go: a session from its first change to its end, as
/// it holds the run's events, so it alone writes steps; whoever writes a state whole outside one - a resume, before its
/// session's first change - for that one write.
/// </para>
/// </remarks>
/// <param name="fileSystem">The file system it is kept on.</param>
/// <param name="file">The log, its directory already there.</param>
/// <param name="told">Told each wait for a program that holds the log to let it go; null to be refused at once where one does.</param>
/// <param name="clock">The clock that wait is measured on: its store's.</param>
internal sealed class FlowStepsLog(IFileSystem fileSystem, string file, Action<WaitTold>? told, TimeProvider clock) : IDisposable
{
    /// <summary>
    /// The form of the log this build writes and reads, as its first line says it: 3 since its lines say the redirects the run
    /// owes (<see cref="FlowStepsLine.Redirects"/>), which the run's facts held whole before; 2 since a step of a queue told per step is
    /// told by the place of its tree of its own, said once for every step past it (<see cref="FlowWaitTurn.OfTree"/>), where 1
    /// said its word by its id. No release wrote the log's forms 1 and 2 - the log is newer than 0.7.2, whose run's one document is
    /// read still -, so nothing reads them: a log of another form is refused naming its form and the one this build reads.
    /// </summary>
    public const int Schema = 3;

    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));

    /// <summary>The clock a wait for a program that holds the log is measured and told on: its store's.</summary>
    private readonly TimeProvider _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    /// <summary>The log, open from this writer's first write on.</summary>
    private AppendLog? _log;

    /// <summary>The log's file.</summary>
    public string FilePath { get; } = file ?? throw new ArgumentNullException(nameof(file));

    /// <summary>Whether this writer wrote to it, or tried to: from then on it knows how many bytes of it are the run's whatever the run's facts say.</summary>
    public bool IsOpen => _log is not null;

    /// <summary>How many bytes of the log are the run's, as the facts this writer last wrote name them; 0 until it is open.</summary>
    public long Committed { get; private set; }

    /// <summary>
    /// The run's inputs and steps, as the log's first <paramref name="through"/> bytes say them: read a line at a time, and
    /// nothing past them; null where they hold no line, which facts that name the log never say (its end is at byte 1 or
    /// later, and a log that holds less is cut). A log that is not there by its read - gone since the look for it - is
    /// refused as the store's one reader refuses one the look found gone (<c>OrchestrationStore.ReadFlowSteps</c>,
    /// <see cref="Gone"/>), told by what its opening found (<see cref="LogCutException.Missing"/>).
    /// </summary>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="file">The log.</param>
    /// <param name="through">How many bytes of it are the run's, as its facts say.</param>
    /// <exception cref="HarnessException">
    /// It is not there, holds less than the facts say, or holds a line that is no change of a run's steps, which is named by its number:
    /// the run's state does not read (<see cref="HarnessExit.Refused"/>, marked <see cref="HarnessException.Unreadable"/>).
    /// </exception>
    /// <exception cref="IOException">It could not be read.</exception>
    public static FlowStepsHeld? Read(IFileSystem fileSystem, string file, long through)
        => ReadOn(fileSystem, file, held: null, from: default, through, each: null).Held;

    /// <summary>
    /// What the log comes to at <paramref name="through"/>, read on from where an earlier reading of it ended: the lines past
    /// <paramref name="from"/> alone, folded onto what that reading held, so whoever follows a run reads each line once.
    /// </summary>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="file">The log.</param>
    /// <param name="held">What the lines before <paramref name="from"/> came to; null where it is the log's start.</param>
    /// <param name="from">Where the earlier reading ended, as it answered it; the log's start for none.</param>
    /// <param name="through">How many bytes of it are the run's, as its facts say.</param>
    /// <param name="each">Told each line read, once it is folded; null where nobody asks.</param>
    /// <returns>What the lines come to, null where there is none, with where this reading ended.</returns>
    /// <exception cref="HarnessException">As <see cref="Read"/>, and where no line ends at <paramref name="from"/>: the log was made again since.</exception>
    /// <exception cref="IOException">It could not be read.</exception>
    public static (FlowStepsHeld? Held, LogPlace Place) ReadOn(IFileSystem fileSystem, string file, FlowStepsHeld? held, LogPlace from, long through, Action<FlowStepsHeld, FlowStepsLine>? each)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        try
        {
            // The form alone first: a later one's lines may hold what this build does not know, and it is the form that is said.
            foreach (var first in held is null ? JsonStateFile.EachOfLog<SchemaAlone>(fileSystem, file, Refused, through: through) : [])
            {
                if (first.Record!.Problem(Schema) is { } later)
                {
                    throw Refused(first.Whole.Lines, later);
                }

                break;
            }

            var place = from;

            foreach (var read in JsonStateFile.EachOfLog<FlowStepsLine>(fileSystem, file, Refused, from, through))
            {
                // A line that ends by the run's own end is whole: none of them is torn.
                var line = read.Record!;

                if (line.Problem(held) is { } problem)
                {
                    throw Refused(read.Whole.Lines, problem);
                }

                held = FlowStepsHeld.After(held, line);
                place = read.Whole;
                each?.Invoke(held, line);
            }

            return (held, place);
        }
        catch (LogCutException cut)
        {
            throw Cut(cut);
        }

        HarnessException Refused(int line, string why)
            => OrchestrationStore.Unreadable(file, OrchestrationStore.FlowStepsKind, $"line {line.ToString(CultureInfo.InvariantCulture)}: {why}");
    }

    /// <summary>
    /// Writes one change of the run's state: the line it says of its steps, where it says one, appended and on the disk, and
    /// then its facts, which name the log's new end (<paramref name="named"/>) - the moment the change is the run's. Whatever a
    /// session that ended before its facts named its line left, or an earlier write of this one that failed, is cut first;
    /// where this one fails, what it appended is left for the next to cut, for the facts alone say whether it is the run's.
    /// </summary>
    /// <param name="stands">How many bytes the facts that stand name, which the first write goes on from; null where none do, or they do not read.</param>
    /// <param name="line">The line, from how many bytes of the log are the run's - 0 where this is its first; null for a change of the facts alone.</param>
    /// <param name="named">Writes the facts, which name the log's end.</param>
    /// <param name="cancellationToken">The stop of the work its caller's section was entered for: it ends a wait for a program that holds the log as it is first opened, raised as a stop.</param>
    /// <returns>Whether a line was appended.</returns>
    /// <exception cref="HarnessException">The facts name more of the log than it holds, or it is not there (<see cref="HarnessExit.Refused"/>); nothing was written.</exception>
    /// <exception cref="AppendFileHeldException">Another writer holds it, and this one waits for none; nothing was written.</exception>
    /// <exception cref="IOException">The line could not be written; what <paramref name="named"/> raises comes as it is.</exception>
    public bool Write(long? stands, Func<long, FlowStepsLine?> line, Action<long> named, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(named);

        var log = Opened(stands, cancellationToken);
        var said = line(Committed);

        if (said is not null)
        {
            log.Append(JsonSerializer.Serialize(said, JsonStateFile.LineOptions));
        }

        var through = log.Length;
        named(through);
        Committed = through;
        return said is not null;
    }

    /// <summary>Lets the log go, every line of it on the disk already.</summary>
    public void Dispose() => _log?.Dispose();

    /// <summary>The log, ending where the run's own lines do: opened by the first write where the facts that stand say it ends, and made where the run has none yet.</summary>
    private AppendLog Opened(long? stands, CancellationToken cancellationToken)
    {
        try
        {
            if (_log is null)
            {
                var through = stands ?? 0;

                _log = told is null ? AppendLog.Open(_fileSystem, FilePath, through) : AppendLog.OpenOnceFree(_fileSystem, FilePath, through, told, _clock, cancellationToken);
                Committed = through;
                return _log;
            }

            // The facts that stand name a later end than this writer's last where it wrote them and was told it had not.
            if (stands is { } end && end > Committed && end <= _log.Length)
            {
                Committed = end;
            }

            // Where it holds less than the run's own lines something cut it under its writer, and nothing is put after it.
            if (_log.Length != Committed)
            {
                _log.CutTo(Committed);
            }

            return _log;
        }
        catch (LogCutException cut)
        {
            throw Cut(cut);
        }
    }

    /// <summary>
    /// The refusal of a log that is not there where the run's facts name one: raised by the store's reader of the log where
    /// the look for it found none (<c>OrchestrationStore.ReadFlowSteps</c>), and by the read and the writer whose opening of
    /// it finds it gone (<see cref="LogCutException.Missing"/>), never by a look of the writer's own before it.
    /// </summary>
    internal static HarnessException Gone(string file)
        => OrchestrationStore.Unreadable($"'{file}', {OrchestrationStore.FlowStepsKind}, is not there, and the run's state names it.", string.Empty, met: null);

    /// <summary>The refusal of a log that does not hold what the run's facts say is the run's, one not there as <see cref="Gone"/> says it.</summary>
    private static HarnessException Cut(LogCutException cut)
        => cut.Missing ? Gone(cut.Path) : OrchestrationStore.Unreadable(
            cut.Holds < cut.Asked
                ? string.Create(CultureInfo.InvariantCulture, $"'{cut.Path}', {OrchestrationStore.FlowStepsKind}, holds {cut.Holds} bytes, and the run's state says {cut.Asked} are its own: something cut it.")
                : string.Create(CultureInfo.InvariantCulture, $"No line of '{cut.Path}', {OrchestrationStore.FlowStepsKind}, ends at byte {cut.Asked}, where the run's state says its own end: something other than its engine wrote it."),
            string.Empty,
            cut);
}
