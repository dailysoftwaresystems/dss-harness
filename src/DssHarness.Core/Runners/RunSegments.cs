using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Runners;

/// <summary>One unit a segment carried to an outcome.</summary>
/// <param name="Unit">The unit's identity, as the run attributes its output.</param>
/// <param name="Outcome">What it reported.</param>
/// <param name="CompletedAt">When it finished.</param>
public sealed record RunSegmentUnit(string Unit, RunOutcome Outcome, DateTimeOffset CompletedAt);

/// <summary>One attempt at a run: what it started, what it finished, and whether it ended.</summary>
/// <remarks>
/// A segment with no end is one that was interrupted. It is kept exactly as it was left: what it
/// completed before it stopped is measured work, and discarding it would make a long suite that
/// aborts near the end cost its whole duration again.
/// </remarks>
/// <param name="SegmentId">This attempt's id, unique within the run.</param>
/// <param name="StartedAt">When the attempt started.</param>
/// <param name="EndedAt">When it ended, or <see langword="null"/> when it was interrupted.</param>
/// <param name="Completed">The units this attempt carried to an outcome, in the order it finished them.</param>
public sealed record RunSegment(string SegmentId, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, IReadOnlyList<RunSegmentUnit> Completed);

/// <summary>What one line of a leg's segment record says of one segment: what it holds, or what came to it since.</summary>
/// <param name="SegmentId">The segment.</param>
/// <param name="StartedAt">When it started: of the line that begins it, and of no other.</param>
/// <param name="Completed">The units it carried to an outcome since the line before, in order; null where none.</param>
/// <param name="EndedAt">When it ended, which nothing follows; null where it has not.</param>
public sealed record RunSegmentPart(string SegmentId, DateTimeOffset? StartedAt = null, IReadOnlyList<RunSegmentUnit>? Completed = null, DateTimeOffset? EndedAt = null);

/// <summary>One change of a leg's segment record, as a line of its log holds it: a segment begun, a unit completed, a segment ended.</summary>
/// <param name="Segments">What it says of each segment it names.</param>
public sealed record RunSegmentChange(IReadOnlyList<RunSegmentPart> Segments) : ILoggedLine<RunSegmentRecord>
{
    /// <summary>
    /// Why this change may not follow what <paramref name="file"/> holds, said of the record as its subject; null where it
    /// may: each segment begun once, gone on with only once it began and before it ended, each unit named.
    /// </summary>
    /// <param name="file">The record as the lines before this one left it.</param>
    public string? Problem(RunSegmentRecord file)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (Segments.Count == 0)
        {
            return "it changes nothing";
        }

        // What this line says of the segments it names, told by whether each has ended since.
        var here = new Dictionary<string, bool>(StringComparer.Ordinal);

        foreach (var part in Segments)
        {
            if (string.IsNullOrWhiteSpace(part.SegmentId))
            {
                return "it names no segment";
            }

            bool? ended = here.TryGetValue(part.SegmentId, out var now) ? now : file.Of(part.SegmentId) is { } held ? held.EndedAt is not null : null;

            if (part.StartedAt is not null && ended is not null)
            {
                return $"it begins the segment '{part.SegmentId}' twice";
            }

            if (part.StartedAt is null && ended != false)
            {
                return $"it goes on with the segment '{part.SegmentId}', which {(ended is null ? "never began" : "had ended")}";
            }

            if (part.StartedAt is null && part.EndedAt is null && part.Completed is not { Count: > 0 })
            {
                return $"it says nothing of the segment '{part.SegmentId}'";
            }

            if (part.Completed?.Any(unit => string.IsNullOrWhiteSpace(unit.Unit)) == true)
            {
                return $"a unit the segment '{part.SegmentId}' completed has no name";
            }

            here[part.SegmentId] = part.EndedAt is not null;
        }

        return null;
    }
}

/// <summary>
/// Every segment of one leg's run, and the union across them.
/// </summary>
/// <remarks>
/// The union is what a resumed run reports. A suite that ran two thirds of its units, aborted, and
/// finished the rest on a second invocation did the whole suite once; reporting only the second
/// invocation would report a third of it, and reporting the two separately would leave the reader
/// to add them up and to decide what a unit that appears twice means.
/// </remarks>
public sealed class RunSegmentRecord : ILoggedRecord<RunSegmentRecord, RunSegmentChange>
{
    /// <summary>
    /// The segments, and where each stands by its id. Persistent, for a reader handed the record keeps it as it stood while
    /// the next line is taken in: a list copied at each line instead would cost the units held at each unit, and one that
    /// shares what it holds costs their logarithm.
    /// </summary>
    private readonly ImmutableList<RunSegment> _segments;
    private readonly ImmutableDictionary<string, int> _places;
    private IReadOnlyDictionary<string, RunOutcome>? _union;

    private RunSegmentRecord(string run, ImmutableList<RunSegment> segments, ImmutableDictionary<string, int> places)
        => (Run, _segments, _places) = (run, segments, places);

    static int ILoggedRecord<RunSegmentRecord, RunSegmentChange>.LogSchema => 1;

    /// <summary>The run these segments belong to.</summary>
    public string Run { get; }

    /// <summary>Every attempt, oldest first.</summary>
    public IReadOnlyList<RunSegment> Segments => _segments;

    /// <summary>
    /// The outcome of every unit any segment completed. A unit completed more than once keeps the
    /// latest outcome, because resume skips what is already done, so a second record of one unit
    /// means it was deliberately run again.
    /// </summary>
    public IReadOnlyDictionary<string, RunOutcome> Union
    {
        get
        {
            if (_union is null)
            {
                var union = new Dictionary<string, RunOutcome>(StringComparer.OrdinalIgnoreCase);

                foreach (var completed in Segments.SelectMany(segment => segment.Completed))
                {
                    union[completed.Unit] = completed.Outcome;
                }

                _union = union;
            }

            return _union;
        }
    }

    /// <summary>The record of a run no attempt was made of yet.</summary>
    /// <param name="run">The run's id.</param>
    public static RunSegmentRecord Begun(string run) => new(run, [], ImmutableDictionary.Create<string, int>(StringComparer.Ordinal));

    /// <summary>The segment of <paramref name="segmentId"/>; null where there is none.</summary>
    /// <param name="segmentId">The segment's id.</param>
    public RunSegment? Of(string segmentId) => _places.TryGetValue(segmentId, out var at) ? _segments[at] : null;

    /// <summary>
    /// Of <paramref name="units"/>, those no segment has completed: what a resumed run still has
    /// to do.
    /// </summary>
    /// <param name="units">Every unit the run was asked for.</param>
    public IReadOnlyList<string> Remaining(IEnumerable<string> units)
    {
        ArgumentNullException.ThrowIfNull(units);

        return [.. units.Where(unit => !Union.ContainsKey(unit))];
    }

    /// <summary>The record with <paramref name="line"/> taken in, which may follow it (<see cref="RunSegmentChange.Problem"/>).</summary>
    /// <param name="line">The change.</param>
    public RunSegmentRecord With(RunSegmentChange line)
    {
        ArgumentNullException.ThrowIfNull(line);

        var (segments, places) = (_segments, _places);

        foreach (var part in line.Segments)
        {
            ImmutableList<RunSegmentUnit> completed = [.. part.Completed ?? []];

            if (part.StartedAt is { } started)
            {
                places = places.Add(part.SegmentId, segments.Count);
                segments = segments.Add(new RunSegment(part.SegmentId, started, part.EndedAt, completed));
                continue;
            }

            var at = places[part.SegmentId];
            var held = segments[at];

            segments = segments.SetItem(at, held with { EndedAt = part.EndedAt, Completed = ((ImmutableList<RunSegmentUnit>)held.Completed).AddRange(completed) });
        }

        return new RunSegmentRecord(Run, segments, places);
    }

    /// <summary>Every segment as one change of a record that held none; null where there is none.</summary>
    public RunSegmentChange? Whole()
        => _segments.IsEmpty ? null
            : new RunSegmentChange([.. _segments.Select(segment => new RunSegmentPart(segment.SegmentId, segment.StartedAt, segment.Completed.Count == 0 ? null : segment.Completed, segment.EndedAt))]);
}

/// <summary>
/// Keeps the record of what a run has already completed, so an aborted run is resumed rather than
/// repeated.
/// </summary>
/// <remarks>
/// <para>
/// The record lives beside the run's logs, under the run's own directory, so it travels with the
/// evidence it describes: a record kept elsewhere outlives the logs that would explain it, and a
/// resumed run then skips units whose output nobody can find. That directory is in the tree the run
/// was started from, so a run is resumed from that same tree. It is the directory the work was given, as its
/// logs' is (<see cref="Execution.LegRecords"/>), and never one composed again from a layout: a leg whose work
/// happens in another tree keeps this record with its run's all the same.
/// </para>
/// <para>
/// It is a log of its changes (<see cref="EntryLog{TFile, TLine}"/>): a unit that ends appends its one line, whatever
/// the record holds. Releases to 0.7.2 kept it whole in <c>segments-&lt;leg&gt;.json</c>, written over at each unit: where
/// there is no log that document is the record, read as they wrote it, and the next attempt's first line turns it.
/// </para>
/// </remarks>
/// <param name="fileSystem">The file system the run keeps its records on.</param>
/// <param name="output">Where a run taken up again, and a wait for a program that holds the record, are said.</param>
/// <param name="clock">Times such a wait; the machine's own where none is given.</param>
public sealed class RunSegments(IFileSystem fileSystem, IHarnessOutput output, TimeProvider? clock = null)
{
    /// <summary>What every leg's record file name starts with, inside the run's own directory.</summary>
    public const string RecordPrefix = "segments-";

    /// <summary>What every leg's record file name ends with.</summary>
    public const string RecordSuffix = ".jsonl";

    /// <summary>
    /// How the document of an earlier release is read: as every file of state is, but for a member this build keeps no more -
    /// each outcome's lines, which that release wrote beside its message - which is passed over.
    /// </summary>
    private static readonly JsonSerializerOptions EarlierOptions = new(JsonStateFile.Options) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip };

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHarnessOutput _output = output;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>Where one leg's segment record lives, inside its run's directory.</summary>
    /// <param name="runDirectory">The run's own directory, as the work was given it.</param>
    /// <param name="leg">The leg the record belongs to.</param>
    /// <remarks>
    /// Per leg, not per run. One run's legs run at once and are given one run id, and every leg of
    /// a runner walks the same step names: sharing a record, the second leg finds every step
    /// already recorded, skips all of them, and reports that it passed work another machine did.
    /// The logs are already named this way, for the same reason.
    /// </remarks>
    public static string RecordPath(string runDirectory, string leg)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);

        return Path.Combine(runDirectory, $"{RecordPrefix}{FileNames.SafeFor(leg)}{RecordSuffix}");
    }

    /// <summary>
    /// The record of <paramref name="runId"/>, or an empty one when the run has no segments yet.
    /// </summary>
    /// <param name="runDirectory">The run's own directory, as the work was given it.</param>
    /// <param name="runId">The run's id.</param>
    /// <param name="leg">The leg the record belongs to.</param>
    /// <exception cref="HarnessException">
    /// The record exists and could not be read. It is never treated as empty: that would silently
    /// repeat work already measured, and hide that the evidence of the first attempt is damaged.
    /// </exception>
    public RunSegmentRecord Load(string runDirectory, string runId, string leg)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);

        return Read(LogOf(runDirectory, leg), runId);
    }

    /// <summary>
    /// Begins a new segment of <paramref name="runId"/>, on the disk as it returns, for the attempt that opens it to record its
    /// work in.
    /// </summary>
    /// <param name="runDirectory">The run's own directory, as the work was given it.</param>
    /// <param name="runId">The run's id.</param>
    /// <param name="leg">The leg the record belongs to.</param>
    /// <param name="segmentId">This attempt's id, unique within the run.</param>
    /// <param name="startedAt">When the attempt started.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    public OpenSegment Begin(string runDirectory, string runId, string leg, string segmentId, DateTimeOffset startedAt, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        ArgumentException.ThrowIfNullOrWhiteSpace(segmentId);
        cancellationToken.ThrowIfCancellationRequested();

        var log = LogOf(runDirectory, leg);
        var record = Read(log, runId);

        if (record.Of(segmentId) is not null)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"run '{runId}' already has a segment '{segmentId}'. Two attempts sharing one id "
                + "would record their work into each other.");
        }

        record = log.Append(record, new RunSegmentChange([new RunSegmentPart(segmentId, StartedAt: startedAt)]), cancellationToken);

        if (record.Segments.Count > 1)
        {
            _output.Info("run", $"resuming run '{runId}': {ReportText.Counted(record.Union.Count, "unit")} already completed");
        }

        return new OpenSegment(log, runId, segmentId, record);
    }

    private EntryLog<RunSegmentRecord, RunSegmentChange> LogOf(string runDirectory, string leg)
        => new(_fileSystem, RecordPath(runDirectory, leg), ProgramWait.Told(_output, "run"), _clock);

    /// <summary>The record <paramref name="log"/> keeps, as it stands now; an empty one where there is none.</summary>
    private RunSegmentRecord Read(EntryLog<RunSegmentRecord, RunSegmentChange> log, string runId)
    {
        var read = log.Read(Earlier);

        return read.Why is not { } why ? read.Record ?? RunSegmentRecord.Begun(runId)
            : read.AsOne ? throw new HarnessException(HarnessExit.ConfigInvalid, $"'{read.Path}' could not be read ({why}). Delete it to run the whole suite again.")
            : throw new HarnessException(HarnessExit.FileFailed, $"'{read.Path}' could not be read: {ReportText.Sentence(why)}");
    }

    /// <summary>The document of an earlier release, its segments one change of a record that held none; none where it is not there.</summary>
    private RecordRead<RunSegmentRecord> Earlier(string path)
    {
        try
        {
            if (!_fileSystem.IsFileOrUnlooked(path))
            {
                return RecordRead<RunSegmentRecord>.None(path);
            }

            if (JsonStateFile.Read<EarlierRecord>(_fileSystem, path, EarlierOptions) is not { } document)
            {
                return RecordRead<RunSegmentRecord>.NotAsOne(path, "it holds no segment record");
            }

            var record = RunSegmentRecord.Begun(document.RunId);

            if (document.Segments.Count == 0)
            {
                return RecordRead<RunSegmentRecord>.Of(path, record);
            }

            var whole = new RunSegmentChange([.. document.Segments.Select(segment => new RunSegmentPart(segment.SegmentId, segment.StartedAt, segment.Completed, segment.EndedAt))]);

            return whole.Problem(record) is { } problem
                ? RecordRead<RunSegmentRecord>.NotAsOne(path, problem)
                : RecordRead<RunSegmentRecord>.Of(path, record.With(whole));
        }
        catch (JsonException exception)
        {
            return RecordRead<RunSegmentRecord>.NotAsOne(path, exception.Message);
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            return RecordRead<RunSegmentRecord>.Failed(path, exception);
        }
    }

    /// <summary>A leg's segment record as releases to 0.7.2 wrote it, whole.</summary>
    /// <param name="RunId">The run.</param>
    /// <param name="Leg">The leg.</param>
    /// <param name="Segments">Every attempt, oldest first.</param>
    private sealed record EarlierRecord(string RunId, string Leg, IReadOnlyList<RunSegment> Segments);

    /// <summary>
    /// The segment an attempt opened (<see cref="Begin"/>), and the one way work is recorded in it: no attempt can name
    /// another's.
    /// </summary>
    public sealed class OpenSegment
    {
        private readonly EntryLog<RunSegmentRecord, RunSegmentChange> _log;
        private readonly string _segmentId;
        private RunSegmentRecord _record;

        internal OpenSegment(EntryLog<RunSegmentRecord, RunSegmentChange> log, string runId, string segmentId, RunSegmentRecord record)
            => (_log, RunId, _segmentId, _record) = (log, runId, segmentId, record);

        /// <summary>The run it is an attempt at.</summary>
        public string RunId { get; }

        /// <summary>The leg's record as this attempt last wrote it: every earlier attempt's work, and its own so far.</summary>
        public RunSegmentRecord Record => _record;

        /// <summary>
        /// Records that <paramref name="unit"/> reached <paramref name="outcome"/> in this segment, on the disk as it returns.
        /// </summary>
        /// <remarks>
        /// Written as each unit finishes rather than once at the end. A run that aborts is exactly the
        /// case this record exists for, and a record written only on a clean exit is never written on
        /// the run that needed it.
        /// </remarks>
        /// <param name="unit">The unit that finished.</param>
        /// <param name="outcome">What it reported.</param>
        /// <param name="completedAt">When it finished.</param>
        /// <param name="cancellationToken">Stops the write.</param>
        public void Completed(string unit, RunOutcome outcome, DateTimeOffset completedAt, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(unit);
            ArgumentNullException.ThrowIfNull(outcome);

            Append(new RunSegmentPart(_segmentId, Completed: [new RunSegmentUnit(unit, outcome, completedAt)]), cancellationToken);
        }

        /// <summary>
        /// Closes this segment, so a later invocation can tell an interrupted attempt from a finished
        /// one.
        /// </summary>
        /// <param name="endedAt">When the attempt ended.</param>
        /// <param name="cancellationToken">Stops the write.</param>
        public void End(DateTimeOffset endedAt, CancellationToken cancellationToken = default)
            => Append(new RunSegmentPart(_segmentId, EndedAt: endedAt), cancellationToken);

        /// <summary>Appends what came to the segment. The attempt holds the run's records, so no other writer's line comes between two of its own.</summary>
        private void Append(RunSegmentPart part, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _record = _log.Append(_record, new RunSegmentChange([part]), cancellationToken);
        }
    }
}
