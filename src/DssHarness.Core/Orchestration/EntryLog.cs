using System.Globalization;
using System.Text.Json;
using DssHarness.Core.Agents;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// A record of a run kept as a log of its changes (<see cref="EntryLog{TFile, TLine}"/>): what its lines come to, read in
/// order. Its lists are never changed in place, so a reader given the record keeps it as it stood.
/// </summary>
/// <typeparam name="TSelf">The record itself.</typeparam>
/// <typeparam name="TLine">One change of it, as a line of its log holds it.</typeparam>
internal interface ILoggedRecord<TSelf, TLine>
    where TLine : class
{
    /// <summary>The schema the first line of its log says: the one this build writes, and reads.</summary>
    static abstract int LogSchema { get; }

    /// <summary>The run's name.</summary>
    string Run { get; }

    /// <summary>The record of a run before any change of it.</summary>
    /// <param name="run">The run's name.</param>
    static abstract TSelf Begun(string run);

    /// <summary>The record with <paramref name="line"/> taken in, which may follow it (<see cref="ILoggedLine{TFile}.Problem"/>): at the cost of the entries the line names.</summary>
    /// <param name="line">The change.</param>
    TSelf With(TLine line);

    /// <summary>Every entry it holds as one change of a run's record before any; null where it holds none.</summary>
    TLine? Whole();
}

/// <summary>A record kept as a log whose one owner holds it whole in memory, and writes what changed of it since it last did.</summary>
/// <typeparam name="TSelf">The record itself.</typeparam>
/// <typeparam name="TLine">One change of it, as a line of its log holds it.</typeparam>
internal interface IOwnedRecord<TSelf, TLine> : ILoggedRecord<TSelf, TLine>
    where TLine : class
{
    /// <summary>The change that makes <paramref name="before"/> this; null where they hold the same.</summary>
    /// <param name="before">The record before.</param>
    /// <exception cref="InvalidOperationException">No change of such a record makes it this: an entry of it is gone here that nothing takes out.</exception>
    TLine? Since(TSelf before);
}

/// <summary>One change of a record kept as a log: each entry it makes or changes, whole, as one line says it.</summary>
/// <typeparam name="TFile">The record.</typeparam>
internal interface ILoggedLine<in TFile>
{
    /// <summary>
    /// Why this change may not follow what <paramref name="file"/> holds, said of the record as its subject; null where it
    /// may. The one check of a record, asked as a line is written and again as it is read, at the cost of the entries the
    /// line names - and of a whole record an earlier release wrote, whose entries are one change of a record that held none.
    /// </summary>
    /// <param name="file">The record as the lines before this one left it.</param>
    string? Problem(TFile file);
}

/// <summary>
/// A record as it was read, in one of the four states a reading comes to, each made in one way: itself (<see cref="Of"/>);
/// none, where the run holds none (<see cref="None"/>); a file that does not read as one (<see cref="NotAsOne"/>); or one
/// this process could not read (<see cref="Failed"/>).
/// </summary>
/// <typeparam name="T">The record.</typeparam>
internal sealed record RecordRead<T>
    where T : class
{
    private RecordRead(string path, T? record, string? why, bool asOne, bool held)
        => (Path, Record, Why, AsOne, Held) = (path, record, why, asOne, held);

    /// <summary>The file it was read from, or looked for at.</summary>
    public string Path { get; }

    /// <summary>The record; null where <see cref="Why"/> says why there is none, and where none is there.</summary>
    public T? Record { get; }

    /// <summary>Why it could not be read; null where it was, or is not there.</summary>
    public string? Why { get; }

    /// <summary>Whether <see cref="Why"/> says the file does not read as one; false where this process could not read the file at all.</summary>
    public bool AsOne { get; }

    /// <summary>Whether this process could not read the file because another open holds it, so it can once that lets go (<see cref="FileHolds"/>).</summary>
    public bool Held { get; }

    /// <summary><paramref name="record"/>, read from <paramref name="path"/>.</summary>
    /// <param name="path">The file.</param>
    /// <param name="record">The record.</param>
    public static RecordRead<T> Of(string path, T record) => new(path, record, why: null, asOne: true, held: false);

    /// <summary>No record, for nothing is at <paramref name="path"/>.</summary>
    /// <param name="path">Where it was looked for.</param>
    public static RecordRead<T> None(string path) => new(path, record: null, why: null, asOne: true, held: false);

    /// <summary>What is at <paramref name="path"/> does not read as the record, as <paramref name="why"/> says.</summary>
    /// <param name="path">The file.</param>
    /// <param name="why">Why it does not.</param>
    public static RecordRead<T> NotAsOne(string path, string why) => new(path, record: null, why, asOne: true, held: false);

    /// <summary>This process could not read <paramref name="path"/> at all: <paramref name="failure"/>.</summary>
    /// <param name="path">The file.</param>
    /// <param name="failure">What its reading raised.</param>
    public static RecordRead<T> Failed(string path, Exception failure)
        => new(path, record: null, failure.Message.TrimEnd('.'), asOne: false, held: FileHolds.HeldWhy(failure) is not null);

    /// <summary>The record, why it could not be read, and which trouble that is, for a caller that takes them apart.</summary>
    /// <param name="record"><see cref="Record"/>.</param>
    /// <param name="why"><see cref="Why"/>.</param>
    /// <param name="asOne"><see cref="AsOne"/>.</param>
    public void Deconstruct(out T? record, out string? why, out bool asOne) => (record, why, asOne) = (Record, Why, AsOne);
}

/// <summary>The first line of a record kept as a log: its schema, whose it is, and which log it is.</summary>
/// <param name="Schema">The record's schema, which a log is asked for alone before anything else of it is read (<see cref="SchemaAlone"/>).</param>
/// <param name="Run">The run's name.</param>
/// <param name="Log">
/// The log's own id, made with it and never again: a run taken away and begun again under its name keeps another log at the
/// same path, which a reader that remembers the first tells by it.
/// </param>
internal sealed record EntryLogHead(int Schema, string Run, string Log)
{
    /// <summary>
    /// A new log's id, made with it and never again: the one maker of a log's id, an entry log's (<see cref="Log"/>) and a
    /// stored stream's (<see cref="Agents.StoredStream.LogIdFileName"/>) alike - the logs a reader reads on from a place it
    /// kept, each of which, made or made again by the harness, is a new log under an id of its own.
    /// </summary>
    public static string NewLog() => Guid.NewGuid().ToString("N");

    /// <summary>
    /// The id of the log at <paramref name="path"/>, as its first line says it, for a reading that goes on with it as it is
    /// written (<see cref="LogReadOn"/>); none (<see cref="LogId.None"/>) where it holds no whole line that says one.
    /// </summary>
    /// <param name="fileSystem">Reads the log.</param>
    /// <param name="path">The log.</param>
    public static LogId LogOf(IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        try
        {
            return new LogId(JsonStateFile.EachOfLog<EntryLogHead>(fileSystem, path, (_, why) => new HarnessException(HarnessExit.Refused, why)).Select(read => read.Record?.Log).FirstOrDefault());
        }
        catch (HarnessException unsaid) when (KnownCauses.Answerable(unsaid) && unsaid.ExitCode == HarnessExit.Refused)
        {
            return LogId.None;
        }
    }

    /// <summary>What is wrong with it; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Run) ? "it names no run"
            : string.IsNullOrWhiteSpace(Log) ? "it says not which log it is"
            : null;
}

/// <summary>
/// A record of a run that is written by what changed: a log whose first line says whose it is (<see cref="EntryLogHead"/>)
/// and each line after it one change - the entries it made or changed, whole - appended and on the disk before the write is
/// said to be made. So one change costs what it changes, however much the record holds, and is there whole or not at all: a
/// line a crash tore is set aside by every reader and cut by the next writer. Owned by <see cref="OrchestrationStore"/>,
/// which names its file and holds the run's section around each write.
/// </summary>
/// <remarks>
/// <para>
/// What was read of the log is remembered, with how far: a later read checks that the first line still says the same log,
/// then reads only what was appended since, whichever process appended it, and checks the first line again after it. A log
/// that says another, before or after, or that holds less than was read of it, is read from its start. The harness never
/// writes a log in place under the id it has: one it makes again is a new log (<see cref="Made"/>).
/// </para>
/// <para>
/// An earlier release kept the same record as one document of JSON, written whole at each change, beside where the log goes
/// (<see cref="OrchestratorLayout.EarlierFileOf"/>), where one did - none kept the run's plan whole. Where there is no log
/// that document is the record, read for ever as that release's. The first write turns it: the log is made whole beside its place, put on the disk and moved there
/// (<see cref="AppendLog.Make"/>), every entry of the document one change of it, the change being written is appended - or
/// the log is made of the record as its owner holds it, the change in it - and the document is then taken away. A crash
/// between leaves both, and the log is the record.
/// </para>
/// <para>
/// The log is opened for each write and let go after it, for the engine is not its only writer: a fold, a deletion, a
/// refresh, a rebase or a seed a person runs by hand writes the ledger of the folds whether an engine runs or not, and an
/// amendment writes the plan updates where none does. Each write is made in the run's section.
/// </para>
/// </remarks>
/// <typeparam name="TFile">The record, as its readers hold it.</typeparam>
/// <typeparam name="TLine">One change of it.</typeparam>
/// <param name="fileSystem">The file system it is kept on.</param>
/// <param name="path">The log.</param>
/// <param name="told">Told each wait for another open of the log to let go.</param>
/// <param name="clock">The clock that wait is measured on: its store's.</param>
internal sealed class EntryLog<TFile, TLine>(IFileSystem fileSystem, string path, Action<WaitTold> told, TimeProvider clock)
    where TFile : class, ILoggedRecord<TFile, TLine>
    where TLine : class, ILoggedLine<TFile>
{
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly string _path = path;
    private readonly Action<WaitTold> _told = told;
    private readonly TimeProvider _clock = clock;

    /// <summary>Where an earlier release kept the record, whole; null where none did.</summary>
    private readonly string? _earlier = OrchestratorLayout.EarlierFileOf(path);

    /// <summary>Taken by each reading and each write of this process, which runs several steps at once: never held while a change is decided.</summary>
    private readonly Lock _gate = new();

    private Kept? _kept;

    /// <summary>The log.</summary>
    public string Path => _path;

    /// <summary>Whether an earlier release's document is known not to stand beside the log any more.</summary>
    private bool _turned;

    /// <summary>Whether the log stands, as <see cref="Read"/> last found it: none does where the run holds no record, or an earlier release's document alone.</summary>
    public bool Stands
    {
        get
        {
            lock (_gate)
            {
                return _kept is not null;
            }
        }
    }

    /// <summary>
    /// The record as it stands: the log's, read on from where this process last read it to; where there is no log, an
    /// earlier release's document, as <paramref name="earlier"/> reads it.
    /// </summary>
    /// <param name="earlier">Reads the document of an earlier release, or says it is not there.</param>
    /// <exception cref="UntoldPathException">Where the log's path leads cannot be told past a place, which is named.</exception>
    public RecordRead<TFile> Read(Func<string, RecordRead<TFile>> earlier)
    {
        ArgumentNullException.ThrowIfNull(earlier);

        lock (_gate)
        {
            try
            {
                if (_fileSystem.KindOf(_path) == PathKind.None)
                {
                    _kept = null;

                    var read = _earlier is null ? RecordRead<TFile>.None(_path) : earlier(_earlier);

                    // Where neither is there the log is looked for again: the first write of the record moves the log into
                    // its place, then takes the document away, and may have done both between the two looks.
                    if (read.Record is not null || read.Why is not null || _fileSystem.KindOf(_path) == PathKind.None)
                    {
                        return read;
                    }
                }

                _kept = Newest();
                return RecordRead<TFile>.Of(_path, _kept.File);
            }
            catch (UnreadLineException ex)
            {
                return RecordRead<TFile>.NotAsOne(_path, ex.Message);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or LogCutException { Missing: true })
            {
                // Taken away with its run between the look and the read, or between its first line and the changes after it,
                // where it was said to hold bytes (LogLines.Opened): no record either way.
                _kept = null;
                return RecordRead<TFile>.None(_path);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return RecordRead<TFile>.Failed(_path, ex);
            }
        }
    }

    /// <summary>
    /// Writes <paramref name="line"/> as the next change of the record, on the disk as it returns: appended to the log, which
    /// is made first where the record has none (see the remarks on an earlier release's). Its caller holds the run's section,
    /// and read <paramref name="file"/> in it, so no other writer's line comes between the two. A program that holds the log
    /// is waited for outside the gate a read of this process takes, so such a read is answered at once meanwhile, as every
    /// read outside a section is; the line is appended under it, once the log stands read to where it was opened at.
    /// </summary>
    /// <param name="file">The record as it stands, as <see cref="Read"/> gave it, or before any change where the run holds none.</param>
    /// <param name="line">The change.</param>
    /// <param name="cancellationToken">The stop of the work its caller's section was entered for: it ends a wait for a program that holds the log, raised as a stop.</param>
    /// <param name="also">What is wrong with the change that its writer alone can tell, holding what no line says; null where the record tells all.</param>
    /// <returns>The record with the change taken in.</returns>
    /// <exception cref="InvalidOperationException">The change may not follow what the record holds, and would not read back; nothing was written.</exception>
    public TFile Append(TFile file, TLine line, CancellationToken cancellationToken, Func<TLine, string?>? also = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(line);

        Hold(line, file, also);

        while (true)
        {
            Kept? kept;

            lock (_gate)
            {
                kept = _kept;
            }

            if (kept is null)
            {
                _ = Made(file, cancellationToken);
                continue;
            }

            // What a crash left after the last whole line is cut as the log is opened, so this line begins one: opened outside
            // the gate, a holder waited for there.
            var log = AppendLog.OpenOnceFree(_fileSystem, _path, kept.Read.Bytes, _told, _clock, cancellationToken);

            lock (_gate)
            {
                using (log)
                {
                    // A read made meanwhile that found the log elsewhere than it was opened at is read on from: opened again.
                    if (_kept is not { } now || now.Read != kept.Read)
                    {
                        continue;
                    }

                    log.Append(LineOf(line));
                    _kept = now with { File = now.File.With(line), Read = new LogPlace(log.Length, now.Read.Lines + 1) };
                }

                TakeEarlierAway();
                return _kept.File;
            }
        }
    }

    /// <summary>
    /// Makes the log, which does not stand, of <paramref name="file"/> - with nothing in it where the record holds nothing -
    /// whole on the disk as it returns, and takes an earlier release's document, which <paramref name="file"/> is written in
    /// the place of, away after it. Its caller holds the run's section, and found no log in it (<see cref="Stands"/>). A
    /// program that holds the log's place is waited for outside the gate a read of this process takes, as
    /// <see cref="Append"/>'s is, so such a read is answered at once meanwhile.
    /// </summary>
    /// <param name="file">The record.</param>
    /// <param name="cancellationToken">As <see cref="Append"/>'s: the stop of the work its caller's section was entered for, which ends a wait for a program that holds the log's place.</param>
    /// <param name="also">As <see cref="Append"/>'s, asked of all the record holds as one change.</param>
    /// <returns>The record, as the log's lines come to it.</returns>
    /// <exception cref="InvalidOperationException">What it holds would not read back; nothing was written.</exception>
    public TFile Make(TFile file, CancellationToken cancellationToken, Func<TLine, string?>? also = null)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (file.Whole() is { } whole)
        {
            Hold(whole, TFile.Begun(file.Run), also);
        }

        var made = Made(file, cancellationToken);

        lock (_gate)
        {
            TakeEarlierAway();
            return made.File;
        }
    }

    /// <summary>Holds <paramref name="line"/> to what may follow <paramref name="file"/>, then to what its writer alone can tell of it.</summary>
    /// <exception cref="InvalidOperationException">It would not read back.</exception>
    private void Hold(TLine line, TFile file, Func<TLine, string?>? also)
    {
        if ((line.Problem(file) ?? also?.Invoke(line)) is { } problem)
        {
            throw new InvalidOperationException($"Refusing to write '{_path}', which would not read back: {problem}.");
        }
    }

    /// <summary>
    /// The record as the log says it now: what is remembered of it with what was appended since, or all of it. A log is
    /// told by its id (<see cref="EntryLogHead.Log"/>) and the line feed before the place the reading stopped - a constant
    /// cost however much it holds - asked of the one owner of whether lines read are the log's (<see cref="LogId.Steady{T}"/>):
    /// the id asked before the lines are read, so a log made again is never read on from, and again after them, so lines
    /// read meanwhile of a log made again between the two looks are never taken as the old one's - what that reading met, a
    /// line that reads as no change among it, is answered by the log read from its start, and a reading from its start is
    /// held to the same two looks. The harness never writes a log in place under the id it has: a log it makes, or makes
    /// again, is a new one, made whole beside its place and moved there under an id of its own (<see cref="Made"/>).
    /// </summary>
    /// <exception cref="UnreadLineException">A line of it is no change of the record.</exception>
    private Kept Newest()
    {
        if (_kept is { } kept)
        {
            try
            {
                // Read on from where the reading stopped, where the log is the one read by its id; else from its start.
                if (LogId.Steady(() => new LogId(Head(kept.Head.Bytes).Line.Log), log => OnFrom(kept, log)).Read is { } on)
                {
                    return on.Folded ?? throw on.Unread!;
                }
            }
            catch (LogCutException)
            {
                // It holds less than was read of it, or other lines: read from its start, as any log not read yet.
            }
        }

        var anew = LogId.Steady(() => new LogId(Head().Line.Log), _ => FromStart()).Read;
        return anew.Folded ?? throw anew.Unread!;
    }

    /// <summary>
    /// <paramref name="kept"/> with each change appended since, where the log says it is <paramref name="log"/> and that is
    /// the log read (null where it is another); a line that reads as no change handed back, not raised, for the look at
    /// the id after the lines decides whether it is the log's (<see cref="Newest"/>).
    /// </summary>
    private (Kept? Folded, UnreadLineException? Unread)? OnFrom(Kept kept, LogId log)
        => log == new LogId(kept.Log) ? Fold(kept) : null;

    /// <summary>The log read from its start, its head held to what a head is; a line that reads as no change handed back, as <see cref="OnFrom"/> does.</summary>
    private (Kept? Folded, UnreadLineException? Unread) FromStart()
    {
        var (head, ends) = Head();

        return head.Problem() is { } problem
            ? throw Refused(ends.Lines, problem)
            : Fold(new Kept(TFile.Begun(head.Run), head.Log, ends, ends));
    }

    /// <summary><see cref="Folded"/>, a line that reads as no change handed back rather than raised.</summary>
    private (Kept? Folded, UnreadLineException? Unread) Fold(Kept kept)
    {
        try
        {
            return (Folded(kept), null);
        }
        catch (UnreadLineException ex)
        {
            return (null, ex);
        }
    }

    /// <summary>
    /// The log's head and where it ends (<see cref="First{T}"/>), its schema read first, alone, whatever else its line holds:
    /// a log a later build wrote is said as one, its schema and the one this build reads, before a member of its head this
    /// build does not know is read as a defect of its line - by the remembered read as by the whole one.
    /// </summary>
    /// <param name="through">Where the line was read to before; null where it was not.</param>
    /// <exception cref="UnreadLineException">The line is none, or of a schema this build does not read.</exception>
    private (EntryLogHead Line, LogPlace Ends) Head(long? through = null)
        => First<SchemaAlone>(through).Line.Problem(TFile.LogSchema) is { } later
            ? throw new UnreadLineException(later)
            : First<EntryLogHead>(through);

    /// <summary>
    /// The log's first line, read as a <typeparamref name="T"/>, and where it ends: up to <paramref name="through"/> where
    /// it was read before, and then nothing else of the log.
    /// </summary>
    /// <exception cref="UnreadLineException">It is none, or the log holds no whole line.</exception>
    private (T Line, LogPlace Ends) First<T>(long? through = null)
        where T : class
    {
        foreach (var read in JsonStateFile.EachOfLog<T>(_fileSystem, _path, Refused, through: through))
        {
            if (read.Record is { } first)
            {
                return (first, read.Whole);
            }
        }

        if (_fileSystem.KindOf(_path) == PathKind.None)
        {
            throw new FileNotFoundException($"'{_path}' is not there.", _path);
        }

        throw new UnreadLineException("it holds no first line, which says whose it is");
    }

    /// <summary><paramref name="kept"/> with each change the log holds after what was read of it.</summary>
    private Kept Folded(Kept kept)
    {
        var (file, ends) = (kept.File, kept.Read);

        foreach (var read in JsonStateFile.EachOfLog<TLine>(_fileSystem, _path, Refused, ends))
        {
            // The last line, not whole: a writer's that a crash or a power loss cut off, or one another process is writing now.
            if (read.Record is not { } line)
            {
                break;
            }

            if (line.Problem(file) is { } problem)
            {
                throw Refused(read.Whole.Lines, problem);
            }

            (file, ends) = (file.With(line), read.Whole);
        }

        return kept with { File = file, Read = ends };
    }

    /// <summary>
    /// Makes the log, whole and on the disk before it stands (<see cref="AppendLog.Make"/>): its first line, and
    /// <paramref name="file"/>'s entries as one change where it holds any - outside the gate, a program that holds its place
    /// waited for there - then takes it under the gate as the log this process keeps: an earlier release's document, turned,
    /// may stand beside it still, so it is to be taken away again (<see cref="_turned"/>). The one place both are set, for
    /// <see cref="Make"/> and <see cref="Append"/>'s make alike.
    /// </summary>
    private Kept Made(TFile file, CancellationToken cancellationToken)
    {
        var head = new EntryLogHead(TFile.LogSchema, file.Run, EntryLogHead.NewLog());
        var whole = file.Whole();
        var ends = AppendLog.Make(_fileSystem, _path, whole is null ? [LineOf(head)] : [LineOf(head), LineOf(whole)], cancellationToken);
        var begun = TFile.Begun(file.Run);
        var made = new Kept(whole is null ? begun : begun.With(whole), head.Log, ends[0], ends[^1]);

        lock (_gate)
        {
            _kept = made;
            _turned = false;
        }

        return made;
    }

    /// <summary>
    /// Takes an earlier release's document away once the log, with the change just written, is on the disk. One that cannot
    /// be taken away yet stands beside the log as a crash here would leave it, read by no one, and the next write tries again.
    /// </summary>
    private void TakeEarlierAway()
    {
        if (_turned || _earlier is null)
        {
            return;
        }

        try
        {
            _fileSystem.DeleteFile(_earlier);
            _turned = true;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Another program holds it: the log is the record whatever stands beside it.
        }
    }

    private static string LineOf<T>(T line) => JsonSerializer.Serialize(line, JsonStateFile.LineOptions);

    private static UnreadLineException Refused(int line, string why) => new(string.Create(CultureInfo.InvariantCulture, $"line {line}: {why}"));

    /// <summary>What was read of the log: the record its lines come to, which log it is, where its first line ends and where the reading stopped.</summary>
    private sealed record Kept(TFile File, string Log, LogPlace Head, LogPlace Read);

    /// <summary>Why the log does not read as the record: raised out of its reading, and answered as the record's own trouble.</summary>
    private sealed class UnreadLineException(string why) : Exception(why);
}
