using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

using DssHarness.Core.Execution;

namespace DssHarness.Core.Agents.SideTasks;

/// <summary>
/// One turn of a side-task: one message of the person's and the agent's answer to it, as its own record holds it - when
/// it began, the client, provider, model and effort it ran under, the models that served it, what it used and cost,
/// how many turns of the agent's it took, and how it ended.
/// </summary>
/// <param name="At">When the turn began: when the person's message was sent.</param>
/// <param name="Client">The client that served it.</param>
/// <param name="Provider">The provider of the model that served it.</param>
/// <param name="Model">The model it ran on, as the side-task resolved it for this turn.</param>
/// <param name="Effort">The effort it ran at, where one was named.</param>
/// <param name="Served">The models that served it, in order.</param>
/// <param name="Usage">
/// What it used and cost; null where nothing has said or counted it. A turn of a launch held open for a whole chat holds
/// what its own turns were seen to use, and the launch's cost is the side-task's in all.
/// </param>
/// <param name="Turns">How many turns of the agent's it took: the model's answers, one response each, on every client (<see cref="AgentRunResult.Turns"/>).</param>
/// <param name="Status">How it ended; null where it ended inside a launch held open for the chat, whose end is the launch's.</param>
/// <param name="Policy">What the agent ran under, as the policy was resolved for it.</param>
public sealed record SideTaskTurn(
    DateTimeOffset At,
    string Client,
    string Provider,
    string Model,
    string? Effort = null,
    IReadOnlyList<AgentServedModel>? Served = null,
    AgentUsageReport? Usage = null,
    int Turns = 0,
    AgentRunStatus? Status = null,
    string? Policy = null)
{
    /// <inheritdoc cref="SideTaskTurn" path="/param[@name='Served']"/>
    public IReadOnlyList<AgentServedModel> Served { get; init => field = value ?? []; } = Served ?? [];

    /// <summary>
    /// The operating system's isolation a process of the agent's ran under in this turn, where its attempt started one: the
    /// mode, and the mechanism and its version, or why there was none - and else that none was needed. Null in a record
    /// written before the isolation was decided, and in a turn stopped before its run's result came back.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Isolation.AgentIsolationRecord? Isolation { get; init; }

    /// <summary>What is wrong with this record, as a strict read refuses it; null where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Client) ? "client says nothing"
        : string.IsNullOrWhiteSpace(Provider) ? "provider says nothing"
        : string.IsNullOrWhiteSpace(Model) ? "model says nothing"
        : Turns < 0 ? "turns is below naught"
        : Status is { } status && !Enum.IsDefined(status) ? $"status {(int)status} is no ending a run has"
        : string.IsNullOrWhiteSpace(Policy) ? "policy says nothing"
        : null;
}

/// <summary>How a side-task stands, as its record says it.</summary>
public enum SideTaskStatus
{
    /// <summary>A chat holds it, or its one shot runs.</summary>
    Open,

    /// <summary>It has ended: a person ended its chat, or its one shot is done.</summary>
    Ended,
}

/// <summary>
/// What a side-task runs on, as the person last set it - on its command line, or with <c>/model</c> and <c>/effort</c> in
/// its chat - and what a <c>--resume</c> that names none goes on with: the tier its model comes from, so the tier's later
/// models are its order still, or the model named outright, which has none; the effort asked; and the client.
/// </summary>
/// <param name="Tier">The tier asked; null where none was.</param>
/// <param name="Model">The model named outright; null where none was.</param>
/// <param name="Effort">The one level asked for every model; null where none was.</param>
/// <param name="EffortByModel">The levels asked by model, with <c>all</c> for the rest; null where none were.</param>
/// <param name="Client">The client asked; null where none was.</param>
public sealed record SideTaskRunsOn(
    string? Tier = null,
    string? Model = null,
    string? Effort = null,
    IReadOnlyDictionary<string, string>? EffortByModel = null,
    string? Client = null)
{
    /// <summary>
    /// The checkouts in the main tree the person named for the side-task's agent to edit (<c>--edit-checkout</c>), each from
    /// the main tree's root with forward separators: kept for the side-task, a <c>--resume</c> adding to them. Null where none was named.
    /// </summary>
    public IReadOnlyList<string>? EditCheckouts { get; init; }
}

/// <summary>
/// A side-task's own record (<c>task.json</c>): its name, when it began and last spoke, how it stands, what it runs on as
/// the person set it, the conversation it goes on with where one is stored, what it has used and cost in all, and each of
/// its turns as its own record. Written as the side-task is claimed, before its first turn, and after each - the one
/// record of a side-task, read by <c>list-side-tasks</c> and by a <c>--resume</c>. Its turns are kept in a log of their own
/// beside it (<see cref="SideTaskStore"/>), which it names how far to read (<see cref="TurnsKept"/>).
/// </summary>
/// <param name="Name">Its name, which names its directory.</param>
/// <param name="Began">When it began.</param>
/// <param name="LastSpoke">When its last turn ended; null until one has.</param>
/// <param name="Status">How it stands: <see cref="SideTaskStatus.Open"/> while a chat holds it, <see cref="SideTaskStatus.Ended"/> once it has ended.</param>
/// <param name="RunsOn">What it runs on, as the person last set it.</param>
/// <param name="Conversation">The stored conversation it goes on with, where its client stores one; null where none is stored.</param>
/// <param name="InAll">What every turn of it has used and cost; null until one has.</param>
/// <param name="Turns">Each of its turns, oldest first.</param>
public sealed record SideTaskRecord(
    string Name,
    DateTimeOffset Began,
    DateTimeOffset? LastSpoke = null,
    SideTaskStatus Status = SideTaskStatus.Open,
    SideTaskRunsOn? RunsOn = null,
    AgentSessionRef? Conversation = null,
    AgentUsageReport? InAll = null,
    IReadOnlyList<SideTaskTurn>? Turns = null)
{
    /// <inheritdoc cref="SideTaskRecord" path="/param[@name='Turns']"/>
    public IReadOnlyList<SideTaskTurn> Turns { get; init => field = Listed(value); } = Listed(Turns);

    /// <summary>
    /// How much of the side-task's log of turns (<see cref="SideTaskLayout.TurnsFile"/>) the record holds, as it was last
    /// written or read: null where its turns were never kept in one - a record not written yet, or one an earlier release
    /// wrote, its turns inside it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SideTaskTurnsKept? TurnsKept { get; init; }

    /// <summary>What is wrong with this record, as a strict read refuses it; null where nothing is.</summary>
    /// <returns>Each problem, one line naming its member; empty where the record holds together.</returns>
    public IReadOnlyList<string> Problems() => ProblemsFrom(0);

    /// <summary>
    /// What is wrong with this record, its turns from <paramref name="from"/> on alone looked at, each read by its place, a
    /// step each (<see cref="Work.Step"/>): what a write refuses (<see cref="SideTaskStore.Write"/>), given the first turn its
    /// writer has not looked at yet - the turns before it were looked at by an earlier write, whether or not what that write
    /// went on to write landed, and are never walked past to reach it, whatever list holds them - so keeping a chat's record
    /// looks at each turn once, never every turn again, however many keepings fail.
    /// </summary>
    /// <param name="from">The first turn looked at.</param>
    /// <returns>Each problem, one line naming its member; empty where the record holds together.</returns>
    public IReadOnlyList<string> ProblemsFrom(int from)
    {
        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(Name))
        {
            problems.Add("name says nothing");
        }

        if (!Enum.IsDefined(Status))
        {
            problems.Add($"status {(int)Status} is neither '{SideTaskStatus.Open}' nor '{SideTaskStatus.Ended}'");
        }

        var turns = Turns ?? [];

        for (var index = from; index < turns.Count; index++)
        {
            Work.Step();

            if (turns[index].Problem() is { } problem)
            {
                problems.Add($"turns: {problem}");
            }
        }

        if (TurnsKept?.Problem() is { } kept)
        {
            problems.Add($"turnsKept: {kept}");
        }

        return [.. problems];
    }

    private static IReadOnlyList<SideTaskTurn> Listed(IReadOnlyList<SideTaskTurn>? turns)
        => turns ?? [];
}

/// <summary>How much of a side-task's log of turns its record holds: how many turns, and the byte their last line ends at.</summary>
/// <param name="Turns">How many turns the log's lines up to <paramref name="Bytes"/> come to.</param>
/// <param name="Bytes">The byte the last line the record holds ends at; lines after it are none of the record's.</param>
public sealed record SideTaskTurnsKept(int Turns, long Bytes)
{
    /// <summary>
    /// What is wrong with this place, as the record's strict read refuses it (<see cref="SideTaskRecord.Problems"/>): a count
    /// or a byte below 0, which no log holds; null where nothing is.
    /// </summary>
    public string? Problem()
        => Turns < 0 || Bytes < 0
            ? string.Create(CultureInfo.InvariantCulture, $"it names {Turns} turn(s) ending at byte {Bytes}, and neither is ever below 0")
            : null;
}

/// <summary>
/// One line of a side-task's log of turns: a turn, whole, under its number - the next turn's, which adds it, or one held
/// already, which it is written over, as a launch's ending is said of the turn it ended at.
/// </summary>
/// <param name="Number">The turn's number, from 1.</param>
/// <param name="Turn">The turn.</param>
internal sealed record SideTaskTurnLine(int Number, SideTaskTurn Turn);

/// <summary>
/// Reads and writes the side-tasks' records: each side-task's <c>task.json</c> and its log of turns, strictly, and the list
/// of every side-task of the repository, newest first. Nothing here removes a record: they are kept until a person removes
/// the directory.
/// </summary>
/// <remarks>
/// A record is kept in the work its change is: each turn written or written over is a line appended to the side-task's log
/// of turns (<see cref="SideTaskLayout.TurnsFile"/>), and <c>task.json</c>, which holds none, is written whole after it,
/// naming how far the log reads (<see cref="SideTaskRecord.TurnsKept"/>) - so a chat of many turns writes each once, never
/// every turn again as each ends. Lines past that place are none of the record's - a crash between the two writes, or a
/// record's write that failed, left them - and the next write from that place cuts them, whether or not it adds a turn;
/// the writer that appended them is told where its log ends as the turns land, before the record is written, and goes on
/// from there, so each turn is written once however many of its records' writes fail. A record an earlier release wrote,
/// its turns inside it and no place named, is read
/// as it was written, for ever; its first write here makes the log of every turn it holds, whole, then names it. The log,
/// opened anew at each write, waits for as long as another open holds it - a program that looks at it - whatever stop
/// came, as every record of what happened does (<see cref="AppendLog.OpenOnceFree(IFileSystem, string, long, Action{WaitTold}, TimeProvider, CancellationToken, GivenNone)"/>).
/// </remarks>
/// <param name="fileSystem">The file system the records are kept on.</param>
/// <param name="clock">Times a wait for another open's hold on a log of turns; the system's where none is given.</param>
public sealed class SideTaskStore(IFileSystem fileSystem, TimeProvider? clock = null)
{
    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>The side-task's own record, or null where it holds none.</summary>
    /// <param name="layout">The side-task's layout.</param>
    /// <exception cref="HarnessException">The record does not read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public SideTaskRecord? Read(SideTaskLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        if (_fileSystem.KindOf(layout.TaskFile) != PathKind.File)
        {
            return null;
        }

        try
        {
            var record = JsonStateFile.Read<SideTaskRecord>(_fileSystem, layout.TaskFile);
            var problems = record is null ? new[] { "the file holds null" } : record.Problems();

            if (problems is [_, ..] wrong)
            {
                throw new HarnessException(HarnessExit.Refused, $"'{layout.TaskFile}' does not read as a side-task's record: {string.Join("; ", wrong)}");
            }

            return record!.TurnsKept is { } kept
                ? record.Turns.Count > 0
                    ? throw new HarnessException(HarnessExit.Refused, $"'{layout.TaskFile}' does not read as a side-task's record: it names its turns' log and holds turns of its own")
                    : record with { Turns = TurnsOf(layout, kept) }
                : record;
        }
        catch (JsonException refused)
        {
            throw new HarnessException(HarnessExit.Refused, $"'{layout.TaskFile}' does not read as a side-task's record: {ReportText.Sentence(refused.Message)}");
        }
    }

    /// <summary>
    /// Writes the side-task's own record: each turn from <paramref name="from"/> on appended to its log of turns, then
    /// <c>task.json</c> naming how far the log reads (see the remarks). A record whose turns were never kept in the log -
    /// one not written yet, or an earlier release's - has its log made of every turn it holds, whole.
    /// </summary>
    /// <param name="layout">The side-task's layout.</param>
    /// <param name="record">The record, which must be one, as it was last written or read with what changed since.</param>
    /// <param name="from">The index of the first turn written or written over since the log was last appended to at the place the record names; its turns' count where none was.</param>
    /// <param name="logged">
    /// Told where the log ends once the turns are appended, before <c>task.json</c> is written: a writer whose record's write
    /// then fails goes on from there, never appending those turns again; null where nothing asks.
    /// </param>
    /// <param name="lookedFrom">
    /// The index of the first turn the writer has not looked at yet - added, or written over, since an earlier write looked
    /// at what it held - whether or not what that write went on to write landed; <paramref name="from"/> where the writer
    /// keeps no such place. Only the turns from it on are looked at (<see cref="SideTaskRecord.ProblemsFrom"/>), so a writer
    /// whose log cannot be appended to at any keeping looks at each turn once all the same.
    /// </param>
    /// <param name="looked">
    /// Told once every turn of <paramref name="record"/> was looked at and holds together, before anything is written: the
    /// writer's place moves on whatever the writes after it meet; null where nothing asks.
    /// </param>
    /// <returns>The record, naming how far its log of turns now reads.</returns>
    /// <exception cref="InvalidOperationException">The record does not read back, or a turn before <paramref name="from"/> was never kept; nothing was written.</exception>
    public SideTaskRecord Write(SideTaskLayout layout, SideTaskRecord record, int from, Action<SideTaskTurnsKept>? logged = null, int? lookedFrom = null, Action? looked = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(record);
        ArgumentOutOfRangeException.ThrowIfNegative(from);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(from, record.Turns.Count);

        var looking = lookedFrom ?? from;
        ArgumentOutOfRangeException.ThrowIfNegative(looking, nameof(lookedFrom));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(looking, record.Turns.Count, nameof(lookedFrom));

        if (record.ProblemsFrom(looking) is [_, ..] problems)
        {
            throw new InvalidOperationException($"Refusing to write a side-task's record that does not read back: {string.Join("; ", problems)}.");
        }

        looked?.Invoke();

        if (record.TurnsKept is { } held && (from > held.Turns || held.Turns > record.Turns.Count))
        {
            throw new InvalidOperationException($"Refusing to write side-task '{layout.Name}''s record: its log holds {held.Turns} turn(s), it holds {record.Turns.Count}, and turns from {from + 1} on were said written.");
        }

        var kept = record.TurnsKept is { } before ? Appended(layout, record.Turns, from, before) : Made(layout, record.Turns);
        logged?.Invoke(kept);

        JsonStateFile.Write(_fileSystem, layout.TaskFile, record with { Turns = [], TurnsKept = kept }, CancellationToken.None);
        return record with { TurnsKept = kept };
    }

    /// <summary>
    /// Appends each of <paramref name="turns"/> from <paramref name="from"/> on to the log <paramref name="before"/> names,
    /// cutting what lies past it - lines a crash between the log's write and the record's left there - by every write,
    /// whether or not it adds a turn, so the log ends where the record says once any write has kept it; where no log is
    /// there and no turn is added, nothing is written, for there is nothing to cut - told by the opening that finds it gone
    /// (<see cref="LogCutException.Missing"/>), and, of a log whose record names none of it, which an opening would make, by a
    /// look at what it is - so a path this process may not look at, or one past a place that cannot be told, is raised as
    /// that, never taken for no log. A log
    /// the record names bytes of that is
    /// not there where a turn is added - nothing made in its place, as the opening of a log its record names the bytes of
    /// keeps (<see cref="AppendLog.OpenOnceFree(IFileSystem, string, long, Action{WaitTold}, TimeProvider, CancellationToken, GivenNone)"/>) -
    /// or that no longer holds what the record names is refused as a reading of the record refuses it (<see cref="NotHeld"/>).
    /// </summary>
    /// <exception cref="HarnessException">The log does not hold what the record names (<see cref="HarnessExit.Refused"/>).</exception>
    private SideTaskTurnsKept Appended(SideTaskLayout layout, IReadOnlyList<SideTaskTurn> turns, int from, SideTaskTurnsKept before)
    {
        if (from == turns.Count && before.Bytes == 0 && _fileSystem.KindOf(layout.TurnsFile) is PathKind.None)
        {
            return before;
        }

        AppendLog opened;

        try
        {
            opened = AppendLog.OpenOnceFree(_fileSystem, layout.TurnsFile, before.Bytes, Waits.Told, _clock, CancellationToken.None, GivenNone.Stands);
        }
        catch (LogCutException cut) when (cut.Missing && from == turns.Count)
        {
            return before;
        }
        catch (LogCutException cut)
        {
            throw NotHeld(layout, before, cut.Missing);
        }

        using var log = opened;

        for (var turn = from; turn < turns.Count; turn++)
        {
            log.Append(LineOf(turn, turns[turn]));
        }

        return from == turns.Count ? before : new SideTaskTurnsKept(turns.Count, log.Length);
    }

    /// <summary>Makes the log of <paramref name="turns"/>, whole; none where there are none.</summary>
    private SideTaskTurnsKept Made(SideTaskLayout layout, IReadOnlyList<SideTaskTurn> turns)
        => turns.Count == 0
            ? new SideTaskTurnsKept(0, 0)
            : new SideTaskTurnsKept(turns.Count, AppendLog.Make(_fileSystem, layout.TurnsFile, turns.Select((turn, at) => LineOf(at, turn)), CancellationToken.None)[^1].Bytes);

    /// <summary>The line of the turn at <paramref name="at"/>: one step of the work a write is.</summary>
    private static string LineOf(int at, SideTaskTurn turn)
    {
        Work.Step();
        return JsonSerializer.Serialize(new SideTaskTurnLine(at + 1, turn), JsonStateFile.LineOptions);
    }

    /// <summary>
    /// The turns the side-task's log holds up to where <paramref name="kept"/> says: each line a turn added or written over,
    /// a step each, and as many turns as it names - read into a list, each add and each write over in constant time, and the
    /// list the record holds made from it once, so the read is linear in the log's lines.
    /// </summary>
    /// <exception cref="HarnessException">The log does not hold what the record names (<see cref="HarnessExit.Refused"/>).</exception>
    private ImmutableList<SideTaskTurn> TurnsOf(SideTaskLayout layout, SideTaskTurnsKept kept)
    {
        var turns = new List<SideTaskTurn>();

        try
        {
            foreach (var read in JsonStateFile.EachOfLog<SideTaskTurnLine>(_fileSystem, layout.TurnsFile, (line, why) => Unread(layout, line, why), through: kept.Bytes))
            {
                Work.Step();

                var line = read.Record ?? throw Unread(layout, read.Whole.Lines + 1, "it is not whole");

                if (line.Number < 1 || line.Number > turns.Count + 1)
                {
                    throw Unread(layout, read.Whole.Lines, string.Create(CultureInfo.InvariantCulture, $"it names turn {line.Number}, and {turns.Count} came before it"));
                }

                var turn = line.Turn ?? throw Unread(layout, read.Whole.Lines, "it holds no turn");

                if (turn.Problem() is { } problem)
                {
                    throw Unread(layout, read.Whole.Lines, problem);
                }

                if (line.Number > turns.Count)
                {
                    turns.Add(turn);
                }
                else
                {
                    turns[line.Number - 1] = turn;
                }
            }
        }
        catch (LogCutException cut)
        {
            throw NotHeld(layout, kept, cut.Missing);
        }

        return turns.Count == kept.Turns
            ? ImmutableList.CreateRange(turns)
            : throw new HarnessException(HarnessExit.Refused, $"'{layout.TurnsFile}' does not read as side-task '{layout.Name}''s turns: it holds {turns.Count} turn(s), and its record names {kept.Turns}");
    }

    /// <summary>
    /// The refusal of the log of <paramref name="layout"/>'s turns that does not hold the bytes its record names
    /// (<paramref name="kept"/>) - cut short, or not there, said as which: the one wording, whether a reading of the record
    /// meets it or a write goes on appending to it (<see cref="Appended"/>).
    /// </summary>
    /// <param name="layout">The side-task's layout.</param>
    /// <param name="kept">How far its record says the log reads.</param>
    /// <param name="missing">Whether the log is not there, as what opened or read it found it (<see cref="LogCutException.Missing"/>).</param>
    private static HarnessException NotHeld(SideTaskLayout layout, SideTaskTurnsKept kept, bool missing)
        => new(HarnessExit.Refused, string.Create(
            CultureInfo.InvariantCulture,
            $"'{layout.TurnsFile}' does not read as side-task '{layout.Name}''s turns: {(missing ? $"it is not there, and its record names {kept.Bytes} byte(s) of it" : $"it does not hold the {kept.Bytes} byte(s) its record names")}"));

    /// <summary>The refusal of the log of <paramref name="layout"/>'s turns at its line <paramref name="line"/>, as <paramref name="why"/> says.</summary>
    private static HarnessException Unread(SideTaskLayout layout, int line, string why)
        => new(HarnessExit.Refused, string.Create(CultureInfo.InvariantCulture, $"'{layout.TurnsFile}' does not read as side-task '{layout.Name}''s turns: line {line}: {why}"));

    /// <summary>
    /// Every side-task of <paramref name="root"/>, newest first: each by its directory that holds a record, an open
    /// owner file alone never one, for an owner file without a record is a claim that never got further.
    /// </summary>
    /// <param name="root">The repository's <c>.side-tasks/</c> directory.</param>
    /// <param name="unread">Told of each whose record could not be read, and why (<see cref="KnownCauses.UnplacedOrPlace"/>): it ends the look at no other.</param>
    /// <returns>Each side-task's layout and record, newest began first; empty where the directory holds none.</returns>
    public IReadOnlyList<(SideTaskLayout Layout, SideTaskRecord Record)> List(string root, Action<SideTaskLayout, Exception> unread)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(unread);

        if (_fileSystem.KindOf(root) != PathKind.Directory)
        {
            return [];
        }

        var listed = new List<(SideTaskLayout Layout, SideTaskRecord Record)>();

        foreach (var directory in _fileSystem.EnumerateDirectories(root))
        {
            var layout = new SideTaskLayout(root, Path.GetFileName(directory));

            try
            {
                if (Read(layout) is { } record)
                {
                    listed.Add((layout, record));
                }
            }
            catch (Exception met) when (KnownCauses.UnplacedOrPlace(met))
            {
                unread(layout, met);
            }
        }

        return [.. listed.OrderByDescending(task => task.Record.Began)];
    }
}
