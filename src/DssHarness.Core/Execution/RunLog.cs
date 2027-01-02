using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DssHarness.Core.Agents;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>What one line of a run's own record tells (<see cref="RunLog"/>).</summary>
public enum RunLogKind
{
    /// <summary>The run began: the record's first line, and only that.</summary>
    Began,

    /// <summary>The legs it placed, and where each works.</summary>
    Placed,

    /// <summary>The copy a leg works in is made.</summary>
    CopyMade,

    /// <summary>The run a host runs a leg under, as the host named it.</summary>
    HostRun,

    /// <summary>A stage of a leg's admission, or of a unit of its work.</summary>
    Admitting,

    /// <summary>A phase of a leg's work began, its log open.</summary>
    Phase,

    /// <summary>A phase that began has ended.</summary>
    PhaseEnded,

    /// <summary>A leg's tries of a lost host are kept from here on.</summary>
    Outages,

    /// <summary>A leg ended: its line, as the ledger writes it.</summary>
    Ended,

    /// <summary>The run ended: the record's last line.</summary>
    End,
}

/// <summary>What ended a phase that ended by no exit of its program, as a run's record holds it.</summary>
public enum RunLogStop
{
    /// <summary>Its silence bound.</summary>
    Silence,

    /// <summary>The wall-clock bound its request declared.</summary>
    WallClock,

    /// <summary>What was raised as it ran - a stop of the run, a failure - so its log may hold no exit line.</summary>
    Cut,
}

/// <summary>A leg a run placed, as its record holds it.</summary>
/// <param name="Leg">The leg.</param>
/// <param name="InACopy">Whether it works in a copy of the tree.</param>
/// <param name="Host">The host that runs it; <see langword="null"/> where this machine does.</param>
public sealed record RunLogPlace(string Leg, bool InACopy, string? Host);

/// <summary>
/// One line of a run's own record (<see cref="RunLog"/>): what it tells, how long after the run began, and the members its
/// kind has - every other left out (<see cref="Problem"/>).
/// </summary>
public sealed record RunLogLine
{
    /// <summary>The shape a run's record is written in, which its first line says.</summary>
    public const int CurrentSchema = 1;

    /// <summary>What it tells.</summary>
    public required RunLogKind Kind { get; init; }

    /// <summary>How long after the run began it was told, by the monotonic clock of the process that runs it.</summary>
    [JsonRequired]
    public double Seconds { get; init; }

    /// <summary>The record's shape: of <see cref="RunLogKind.Began"/>.</summary>
    public int? Schema { get; init; }

    /// <summary>The run's id: of <see cref="RunLogKind.Began"/>, and the host's own run of <see cref="RunLogKind.HostRun"/>.</summary>
    public string? Run { get; init; }

    /// <summary>The command that runs it: of <see cref="RunLogKind.Began"/>.</summary>
    public string? Command { get; init; }

    /// <summary>When it began, for display alone: of <see cref="RunLogKind.Began"/>.</summary>
    public DateTimeOffset? At { get; init; }

    /// <summary>
    /// What its machine's monotonic clock said as it began (<see cref="TimeProvider.GetTimestamp"/>), which says how long the
    /// run has run on that machine alone, and only while the process that wrote it stands: of <see cref="RunLogKind.Began"/>.
    /// </summary>
    public long? Stamp { get; init; }

    /// <summary>The legs placed: of <see cref="RunLogKind.Placed"/>.</summary>
    public IReadOnlyList<RunLogPlace>? Legs { get; init; }

    /// <summary>The leg it tells of, of each kind but the run's own.</summary>
    public string? Leg { get; init; }

    /// <summary>The host that runs the leg: of <see cref="RunLogKind.HostRun"/>.</summary>
    public string? Host { get; init; }

    /// <summary>The tree the leg works in there, as this machine names it: of <see cref="RunLogKind.HostRun"/>.</summary>
    public string? Tree { get; init; }

    /// <summary>What asked: the leg, or a unit of its work: of <see cref="RunLogKind.Admitting"/>.</summary>
    public string? Asking { get; init; }

    /// <summary>The stage reached: of <see cref="RunLogKind.Admitting"/>.</summary>
    public AdmissionTold? Told { get; init; }

    /// <summary>What the phase is of, where that is a part of the leg's work kept apart - an arm, a control: of <see cref="RunLogKind.Phase"/> and <see cref="RunLogKind.PhaseEnded"/>.</summary>
    public string? Of { get; init; }

    /// <summary>The phase: of <see cref="RunLogKind.Phase"/> and <see cref="RunLogKind.PhaseEnded"/>.</summary>
    public string? Phase { get; init; }

    /// <summary>
    /// The phase's log, in the run's directory with forward separators, or as it is where it is elsewhere: of
    /// <see cref="RunLogKind.Phase"/>, and left out where it could not be written.
    /// </summary>
    public string? Log { get; init; }

    /// <summary>Where in the log the program's own lines begin, in bytes, below the header: of <see cref="RunLogKind.Phase"/>, beside <see cref="Log"/>.</summary>
    public long? From { get; init; }

    /// <summary>
    /// Whether the stamp record beside the log (<see cref="PhaseLogs.ClockOf"/>) is this phase's: of
    /// <see cref="RunLogKind.Phase"/>. False where it could not be made, so one an earlier phase left there is never read as its own.
    /// </summary>
    public bool? Stamped { get; init; }

    /// <summary>
    /// The parsers the phase's log is read by, as its caller chose them (<see cref="PhaseParsers.Said"/>): of
    /// <see cref="RunLogKind.Phase"/>, and left out where it chose none.
    /// </summary>
    public JsonArray? Reads { get; init; }

    /// <summary>Which of the leg's tests the phase runs: of <see cref="RunLogKind.Phase"/>, and left out where it runs none as the leg's.</summary>
    public LegTestsRun? Tests { get; init; }

    /// <summary>
    /// How many phases the leg's tests were dealt to, those that never began among them: of <see cref="RunLogKind.Phase"/> where
    /// <see cref="Tests"/> is <see cref="LegTestsRun.Shard"/>.
    /// </summary>
    public int? Dealt { get; init; }

    /// <summary>
    /// The result files the phase left, named as <see cref="Log"/> is: of <see cref="RunLogKind.PhaseEnded"/>, and left out
    /// where it runs no tests, was cut, or the harness could not look for them.
    /// </summary>
    public IReadOnlyList<string>? Reports { get; init; }

    /// <summary>What ended the phase, where that was no exit of its program: of <see cref="RunLogKind.PhaseEnded"/>.</summary>
    public RunLogStop? Stop { get; init; }

    /// <summary>How long the phase ran, in seconds by the monotonic clock: of <see cref="RunLogKind.PhaseEnded"/>, and left out where it was cut.</summary>
    public double? Took { get; init; }

    /// <summary>The leg's file of tries: of <see cref="RunLogKind.Outages"/>.</summary>
    public string? Record { get; init; }

    /// <summary>The leg's line as the ledger writes it, read by the ledger's one reader (<see cref="LedgerDocument.ReadLeg"/>): of <see cref="RunLogKind.Ended"/>.</summary>
    public JsonObject? Line { get; init; }

    /// <summary>The code the run ended in: of <see cref="RunLogKind.End"/>; and the phase's program, where it exited: of <see cref="RunLogKind.PhaseEnded"/>.</summary>
    public int? ExitCode { get; init; }

    /// <summary>The verdict its legs gave it: of <see cref="RunLogKind.End"/>, and left out where something other than its legs ended it.</summary>
    public string? Verdict { get; init; }

    /// <summary>The line it ended on: of <see cref="RunLogKind.End"/>.</summary>
    public string? Summary { get; init; }

    /// <summary>The legs a stop left with no line: of <see cref="RunLogKind.End"/>.</summary>
    public IReadOnlyList<string>? Unfinished { get; init; }

    /// <summary>
    /// Why the line is none a run's record holds after <paramref name="before"/>, or null: the run began first and once, nothing
    /// follows its end, and each kind has the members it is told by.
    /// </summary>
    /// <param name="before">The kind of the line before it; <see langword="null"/> of the first.</param>
    public string? Problem(RunLogKind? before)
    {
        if (!JsonStateFile.Named(Kind))
        {
            return $"it tells '{Kind}', which no run's record holds";
        }

        if (Schema is { } schema && schema != CurrentSchema)
        {
            return new SchemaAlone(schema).Problem(CurrentSchema);
        }

        if ((before is null) != (Kind == RunLogKind.Began))
        {
            return before is null ? $"it tells {Kind}, and a run's record says first that the run began" : "the run began before it";
        }

        if (Stop is { } stop && !JsonStateFile.Named(stop))
        {
            return $"its phase was ended by '{stop}', which ends none";
        }

        if (Tests is { } tests && !JsonStateFile.Named(tests))
        {
            return $"its phase runs '{tests}' of its leg's tests, which says none";
        }

        if (Reads is { } reads)
        {
            try
            {
                _ = PhaseParsers.Named(reads);
            }
            catch (JsonException ex)
            {
                return ex.Message;
            }
        }

        if (before == RunLogKind.End)
        {
            return $"it tells {Kind}, and the run had ended";
        }

        (string Member, bool Held)[] needed = Kind switch
        {
            RunLogKind.Began => [("schema", Schema is not null), ("run", Run is not null), ("command", Command is not null), ("at", At is not null), ("stamp", Stamp is not null)],
            RunLogKind.Placed => [("legs", Legs is not null)],
            RunLogKind.HostRun => [("leg", Leg is not null), ("host", Host is not null), ("run", Run is not null), ("tree", Tree is not null)],
            RunLogKind.Admitting => [("leg", Leg is not null), ("asking", Asking is not null), ("told", Told is not null)],
            RunLogKind.Phase => [("leg", Leg is not null), ("phase", Phase is not null), ("stamped", Stamped is not null), ("from", (Log is null) == (From is null)), ("dealt", (Tests == LegTestsRun.Shard) == (Dealt is not null))],
            RunLogKind.PhaseEnded => [("leg", Leg is not null), ("phase", Phase is not null), (ExitCode is null ? "stop" : "took", ExitCode is null ? Stop is not null : Took is not null)],
            RunLogKind.Outages => [("leg", Leg is not null), ("record", Record is not null)],
            RunLogKind.Ended => [("leg", Leg is not null), ("line", Line is not null)],
            RunLogKind.End => [("exitCode", ExitCode is not null), ("summary", Summary is not null), ("unfinished", Unfinished is not null)],
            _ => [("leg", Leg is not null)],
        };

        return needed.FirstOrDefault(member => !member.Held) is { Member: { } missing } ? $"it tells {Kind} and holds no '{missing}'" : null;
    }
}

/// <summary>
/// A run's own record of its legs, <c>run.jsonl</c> in its directory: one line appended for each thing the run tells its
/// caller's watch - the run began, the legs it placed, each copy made, each stage of an admission, each host's own run, each
/// leg's line as it ended - and the code it ended in. Whoever asks what the run is doing, or what it came to, reads it here
/// while it runs and after, whatever ended the run.
/// </summary>
/// <remarks>
/// <para>
/// It stands in front of the caller's watch, which is told all it is told, as it was told; and takes the calls from any thread,
/// one line at a time. What is told before the run claimed its directory - a leg turned away before it was placed - is held
/// until it has (<see cref="Began"/>), and is written nowhere where the claim was refused.
/// </para>
/// <para>
/// A line the file system refuses is a record not kept, never a reason to lose the run: said once, and held, so the next line
/// written writes it first - the record is short only at its end, never missing a line between two. Each line is the system's
/// as it is told, so an end of this process loses none, and on the disk as a leg or the run ends.
/// </para>
/// </remarks>
/// <param name="fileSystem">Writes the record.</param>
/// <param name="output">Says, once, that a line of it could not be written.</param>
/// <param name="clock">Says how long after the run began each thing was told.</param>
/// <param name="command">The command that runs it.</param>
/// <param name="watch">The caller's own watch; <see langword="null"/> where there is none.</param>
public sealed class RunLog(IFileSystem fileSystem, IHarnessOutput output, TimeProvider clock, string command, ILegRunWatch? watch) : ILegRunWatch, IDisposable
{
    /// <summary>The record's name in its run's directory.</summary>
    public const string FileName = "run.jsonl";

    private readonly Lock _gate = new();
    private readonly long _began = clock.GetTimestamp();

    /// <summary>The lines told and not written yet, in order.</summary>
    private readonly Queue<string> _held = new();

    private string? _file;
    private AppendLog? _log;
    private bool _refusalSaid;
    private bool _closed;

    /// <summary>The record of the run whose directory is <paramref name="runDirectory"/>.</summary>
    /// <param name="runDirectory">The run's directory of records.</param>
    public static string FileOf(string runDirectory) => Path.Combine(runDirectory, FileName);

    /// <inheritdoc/>
    public void Began(RunId run, string runDirectory)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrWhiteSpace(runDirectory);

        lock (_gate)
        {
            var first = Text(new RunLogLine
            {
                Kind = RunLogKind.Began,
                Schema = RunLogLine.CurrentSchema,
                Run = run.Value,
                Command = command,
                At = clock.GetUtcNow(),
                Stamp = _began,
            });
            var told = _held.ToArray();

            _held.Clear();
            _held.Enqueue(first);

            foreach (var line in told)
            {
                _held.Enqueue(line);
            }

            _file = FileOf(runDirectory);
            Write(onDisk: false);
        }

        watch?.Began(run, runDirectory);
    }

    /// <inheritdoc/>
    public void Placed(IReadOnlyList<LegPlace> legs)
    {
        ArgumentNullException.ThrowIfNull(legs);

        Tell(new RunLogLine { Kind = RunLogKind.Placed, Legs = [.. legs.Select(leg => new RunLogPlace(leg.Leg, leg.InACopy, leg.Host))] });
        watch?.Placed(legs);
    }

    /// <inheritdoc/>
    public void CopyMade(string leg)
    {
        Tell(new RunLogLine { Kind = RunLogKind.CopyMade, Leg = leg });
        watch?.CopyMade(leg);
    }

    /// <inheritdoc/>
    public void Admitting(string leg, string asking, AdmissionTold told)
    {
        Tell(new RunLogLine { Kind = RunLogKind.Admitting, Leg = leg, Asking = asking, Told = told });
        watch?.Admitting(leg, asking, told);
    }

    /// <inheritdoc/>
    public void OutagesKept(string leg, string record)
    {
        Tell(new RunLogLine { Kind = RunLogKind.Outages, Leg = leg, Record = record });
        watch?.OutagesKept(leg, record);
    }

    /// <inheritdoc/>
    public void Ended(LegEntry line)
    {
        ArgumentNullException.ThrowIfNull(line);

        Tell(new RunLogLine { Kind = RunLogKind.Ended, Leg = line.Leg, Line = LedgerReport.LegDocument(line) }, onDisk: true);
        watch?.Ended(line);
    }

    /// <inheritdoc/>
    public void HostRunNamed(string leg, HostId host, RunId run, string tree)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(run);

        Tell(new RunLogLine { Kind = RunLogKind.HostRun, Leg = leg, Host = host.ToString(), Run = run.Value, Tree = tree });
        watch?.HostRunNamed(leg, host, run, tree);
    }

    /// <summary>What the phases of <paramref name="leg"/>'s work tell the record, each a line as it begins and one as it ends.</summary>
    /// <param name="leg">The leg.</param>
    public IPhaseWatch PhasesOf(string leg)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);

        return new Phases(this, leg);
    }

    /// <summary>The run ended: the record's last line, after which nothing told is kept.</summary>
    /// <param name="exitCode">The code it ended in.</param>
    /// <param name="summary">The line it ended on.</param>
    /// <param name="verdict">The verdict its legs gave it; <see langword="null"/> where something other than its legs ended it, or a stop left one with no line.</param>
    /// <param name="unfinished">The legs a stop left with no line.</param>
    public void End(int exitCode, string summary, LegVerdict? verdict = null, IReadOnlyList<string>? unfinished = null)
    {
        ArgumentNullException.ThrowIfNull(summary);

        Tell(
            new RunLogLine
            {
                Kind = RunLogKind.End,
                ExitCode = exitCode,
                Verdict = verdict is { } given ? Verdicts.Display(given) : null,
                Summary = summary,
                Unfinished = [.. unfinished ?? []],
            },
            onDisk: true);

        Dispose();
    }

    /// <summary>Closes the record; nothing told from here on is kept.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _closed = true;
            _log?.Dispose();
            _log = null;
        }
    }

    /// <summary>
    /// Reads the record of a run, each line in order: strict as every record of a run is, a line that does not read refused by its
    /// number, and a last line not whole - what a killed process or a power loss left of it - set aside.
    /// </summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="runDirectory">The run's directory of records.</param>
    /// <returns>Its lines, and the line set aside where there was one; no line where the run kept no record.</returns>
    /// <exception cref="HarnessException">A line of it does not read (<see cref="HarnessExit.Refused"/>).</exception>
    public static (IReadOnlyList<RunLogLine> Lines, string? Torn) Read(IFileSystem fileSystem, string runDirectory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(runDirectory);

        var file = FileOf(runDirectory);

        return JsonStateFile.ReadLog<RunLogLine>(
            fileSystem,
            file,
            (line, before) => line.Problem(before.Count == 0 ? null : before[^1].Kind),
            (line, why) => Unread(line, file, why),
            batched: true);
    }

    /// <summary>The refusal of a line of a run's record that does not read.</summary>
    /// <param name="line">Its number, from 1.</param>
    /// <param name="file">The record.</param>
    /// <param name="why">What is wrong with it.</param>
    internal static HarnessException Unread(int line, string file, string why)
        => new(
            HarnessExit.Refused,
            $"line {line.ToString(CultureInfo.InvariantCulture)} of '{file}', the run's own record, does not read: {ReportText.Sentence(why)} Nothing was changed.");

    /// <summary>
    /// The log of a phase as the record names it (<see cref="RunLogLine.Log"/>), given <paramref name="log"/>; read back by
    /// <see cref="LogIn"/>.
    /// </summary>
    private string Named(string log)
    {
        var directory = Path.GetDirectoryName(_file)!;

        return PathContainment.IsStrictlyInside(directory, log, StringComparison.Ordinal) ? PathContainment.Forward(Path.GetRelativePath(directory, log)) : log;
    }

    /// <summary>The log a line of the record of the run in <paramref name="runDirectory"/> names.</summary>
    /// <param name="runDirectory">The run's directory of records.</param>
    /// <param name="log">The log, as the line names it.</param>
    public static string LogIn(string runDirectory, string log) => Path.GetFullPath(log, Path.GetFullPath(runDirectory));

    private static string Text(RunLogLine line) => JsonSerializer.Serialize(line, JsonStateFile.LineOptions);

    private void Tell(RunLogLine line, bool onDisk = false)
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            // Timed as it takes its place, so no line says an earlier moment than the one before it.
            _held.Enqueue(Text(line with { Seconds = LedgerReport.Seconds(clock.GetElapsedTime(_began)) }));
            Write(onDisk);
        }
    }

    /// <summary>Writes every line held, in order, once the run has its directory; each leaves the queue as it is written.</summary>
    private void Write(bool onDisk)
    {
        if (_file is not { } file)
        {
            return;
        }

        try
        {
            _log ??= AppendLog.Open(fileSystem, file, batched: true);

            while (_held.TryPeek(out var next))
            {
                _log.Write(next);
                _held.Dequeue();
            }

            if (onDisk)
            {
                _log.Flush();
            }
        }
        catch (Exception refused) when (KnownCauses.FileFailure(refused))
        {
            if (!_refusalSaid)
            {
                _refusalSaid = true;
                output.Warn(
                    command,
                    $"the run's own record '{file}' could not take a line: {ReportText.Sentence(refused.Message)} The run works on, and each line it "
                    + "tells is tried again with the next; until one is taken, whoever reads the run's state there finds it as it last stood.");
            }
        }
    }

    /// <summary>One leg's phases, told to the run's record under the leg's name.</summary>
    private sealed class Phases(RunLog log, string leg) : IPhaseWatch
    {
        /// <inheritdoc/>
        public void Began(PhaseRequest request, bool logged, bool stamped, long from)
            => log.Tell(Line(request, RunLogKind.Phase) with { Log = logged ? log.Named(request.LogFile) : null, From = logged ? from : null, Stamped = stamped, Reads = request.Reads is { } reads ? PhaseParsers.Said(reads) : null, Tests = request.Tests?.Which, Dealt = request.Tests is { Which: LegTestsRun.Shard, Dealt: var dealt } ? dealt : null });

        /// <inheritdoc/>
        public void Ended(PhaseRequest request, int? exitCode, PhaseStop stopped, TimeSpan took)
            => log.Tell(Line(request, RunLogKind.PhaseEnded) with
            {
                ExitCode = exitCode,
                Stop = stopped switch
                {
                    PhaseStop.Silence => RunLogStop.Silence,
                    PhaseStop.WallClock => RunLogStop.WallClock,
                    PhaseStop.Asked => RunLogStop.Cut,
                    _ => null,
                },
                Took = LedgerReport.Seconds(took),
                Reports = Reports(request),
            });

        /// <summary>The result files the phase left; <see langword="null"/> where it runs no tests, or what the harness met looking kept them from being told, which the leg's own reading of them says.</summary>
        private IReadOnlyList<string>? Reports(PhaseRequest request)
        {
            try
            {
                return request.Tests?.Reports() is { } files ? [.. files.Select(log.Named)] : null;
            }
            catch (Exception unread) when (KnownCauses.Answerable(unread))
            {
                return null;
            }
        }

        /// <inheritdoc/>
        public void Cut(PhaseRequest request) => log.Tell(Line(request, RunLogKind.PhaseEnded) with { Stop = RunLogStop.Cut });

        private RunLogLine Line(PhaseRequest request, RunLogKind kind)
            => new() { Kind = kind, Leg = leg, Of = request.Leg == leg ? null : request.Leg, Phase = request.Phase };
    }
}
