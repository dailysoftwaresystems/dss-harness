using System.Runtime.ExceptionServices;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Execution;

/// <summary>
/// A file kept beside a record an earlier release reads, holding what this build learnt to record of it since - never a
/// member of the record itself, which that release reads strictly and would refuse whole over a member it does not know. The
/// one owner of such a file's name, its read and its write: two releases side by side on one machine keep reading each
/// other's records, and only this build reads what stands beside them.
/// </summary>
/// <remarks>
/// <para>
/// Named by the record's own name and what it holds, ending in no extension a release lists its records by (a directory's
/// <c>.json</c> records, its <c>.owner.json</c> claims), so no listing of an earlier build's meets it. Written whole, before
/// the record it stands beside, taken back where that record then cannot be written and none stands there, and removed with
/// it; a record with nothing beside it - one an earlier build wrote - is read
/// as that build wrote it. What it holds names what of the record it speaks of, so one an earlier build left as it was while
/// it rewrote the record says nothing of what that build wrote.
/// </para>
/// <para>
/// A record kept in a tree's harness directory itself - the run lock, a copy's marker - keeps that file in the directory's
/// sync pieces directory instead (<see cref="Repository.HarnessLayout.SyncPiecesDirectoryName"/>): the managed block of
/// <c>.gitignore</c> an earlier release wrote names the run lock alone of the files there, so a file of a new name beside
/// such a record would be listed by git in every tree whose block that release wrote, and one there never is: 0.6.22's
/// block and every one after it ignores that directory whole, and the directory ignores itself as this build makes it
/// (<see cref="BesideRecord.MakeDirectoryOf"/>), for a tree whose block a release before 0.6.22 wrote. Not the runs directory, which that block ignores whole as well: a user keeps runs on another disk through
/// a link there, which a copy's writes never pass and two checkouts may share, where a file of one fixed name would be both
/// checkouts' at once; nothing makes the sync pieces directory a link, and a sync never sends nor deletes what is in it.
/// Every other record already lies where that block ignores everything, or outside every tree.
/// </para>
/// </remarks>
public static class BesideRecord
{
    /// <summary>
    /// The file beside <paramref name="record"/> that holds <paramref name="kind"/>: named by the record's name and the kind,
    /// in the record's own directory - or, for a record in a tree's harness directory itself, in its sync pieces directory.
    /// </summary>
    /// <param name="record">The record.</param>
    /// <param name="kind">What the file holds, one word: <c>systems</c>, <c>places</c>.</param>
    public static string FileOf(string record, string kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);

        return InSyncPieces(record)
            ? Path.Combine(Path.GetDirectoryName(record)!, Repository.HarnessLayout.SyncPiecesDirectoryName, Path.GetFileName(record) + "." + kind)
            : record + "." + kind;
    }

    /// <summary>
    /// Whether the files beside <paramref name="record"/> lie in its tree's sync pieces directory: a record kept in a tree's
    /// harness directory itself (<see cref="FileOf"/>).
    /// </summary>
    /// <param name="record">The record.</param>
    public static bool InSyncPieces(string record)
        => string.Equals(Path.GetFileName(Path.GetDirectoryName(record)), Repository.HarnessLayout.DirectoryName, StringComparison.Ordinal);

    /// <summary>
    /// The temporary a whole write of <paramref name="path"/> is made in: beside it (<see cref="TemporaryBeside.For(string)"/>)
    /// - or, for a file in a tree's harness directory itself (<see cref="InSyncPieces"/>), in its sync pieces directory, where
    /// one stands, as every file beside such a record is kept there: git ignores the run lock and a copy's marker by their
    /// names alone, and tracks the configuration, so a temporary beside one was listed by any status asked as it was
    /// written, an agent made then given the lock's temporary as work of the main tree's. init's managed block now keeps every
    /// temporary's name out of git, wherever it lies (<see cref="TemporaryBeside.IgnoreRule"/>); this holds for a tree whose block
    /// an earlier release wrote.
    /// </summary>
    /// <param name="path">The file written.</param>
    internal static string TemporaryOf(string path)
    {
        var temporary = TemporaryBeside.For(path);

        if (!InSyncPieces(path))
        {
            return temporary;
        }

        var pieces = Path.Combine(Path.GetDirectoryName(path)!, Repository.HarnessLayout.SyncPiecesDirectoryName);

        // A link may lead to another volume, which no rename crosses: such a directory takes none.
        return Directory.Exists(pieces) && !LinkPaths.IsLinkAt(pieces) ? Path.Combine(pieces, Path.GetFileName(temporary)) : temporary;
    }

    /// <summary>
    /// The ignore file of the sync pieces directory the files beside <paramref name="record"/> lie in (<see cref="InSyncPieces"/>),
    /// whose one rule (<see cref="Repository.HarnessLayout.SelfIgnoreRule"/>) keeps that directory, itself included, out of
    /// git: made with the directory by this build (<see cref="MakeDirectoryOf"/>), so a tree whose managed block a release
    /// before 0.6.22 wrote - naming the lock and the runs directory, never this one - lists none of its files either.
    /// </summary>
    /// <param name="record">The record, in a tree's harness directory itself.</param>
    public static string IgnoreFileOf(string record)
        => Path.Combine(Path.GetDirectoryName(record)!, Repository.HarnessLayout.SyncPiecesDirectoryName, ".gitignore");

    /// <summary>
    /// Makes the directory the files beside <paramref name="record"/> lie in, where it is not there - and where it is a
    /// tree's sync pieces directory, its ignore file with it where that is not there (<see cref="IgnoreFileOf"/>): the one
    /// owner of that directory's making for a file beside a record, so whatever block a release wrote, git lists none of it.
    /// The ignore file keeps the directory from being removed as empty by a sync's clearing of its pieces, which removes it
    /// only where nothing is left in it - as a file beside a record there keeps it alike.
    /// </summary>
    /// <param name="fileSystem">Makes them.</param>
    /// <param name="record">The record.</param>
    public static void MakeDirectoryOf(IFileSystem fileSystem, string record)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(record);

        fileSystem.CreateDirectory(Path.GetDirectoryName(FileOf(record, RecordedSystems.Kind))!);

        if (InSyncPieces(record) && !fileSystem.FileExists(IgnoreFileOf(record)))
        {
            fileSystem.WriteAllTextAtomic(IgnoreFileOf(record), Repository.HarnessLayout.SelfIgnoreRule, CancellationToken.None);
        }
    }

    /// <summary>What the file beside <paramref name="record"/> holds of <paramref name="kind"/>; none where no such file stands there.</summary>
    /// <typeparam name="T">One item it holds.</typeparam>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="record">The record it stands beside.</param>
    /// <param name="kind">What it holds.</param>
    /// <exception cref="BesideRecordUnreadException">
    /// It does not read as this build writes it: said naming it, never as its record, with what removing it does - the one
    /// owner of those words, whatever reader meets it.
    /// </exception>
    /// <exception cref="IOException">It could not be read, raised as the system raised it, which names it.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static IReadOnlyList<T> Read<T>(IFileSystem fileSystem, string record, string kind)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var file = FileOf(record, kind);

        if (!MachineWideFile.TryRead<List<T>>(fileSystem, file, out var held, out var unread))
        {
            if (unread is JsonException json)
            {
                throw new BesideRecordUnreadException(file, record, kind, json);
            }

            // Raised as it was met, the system's words naming the file.
            ExceptionDispatchInfo.Throw(unread);
        }

        return held ?? [];
    }

    /// <summary>
    /// What the file beside <paramref name="record"/> holds of <paramref name="kind"/>, as <see cref="Read{T}(IFileSystem, string, string)"/>
    /// reads it, indexed once as read by the key <paramref name="keyOf"/> gives each item (<see cref="BesideIndex{T, TKey}"/>): the
    /// one way a reader that looks items up by what of the record they speak of reaches them, so none holds a list it could scan
    /// once per entry of the record.
    /// </summary>
    /// <typeparam name="T">One item it holds.</typeparam>
    /// <typeparam name="TKey">What an item names, compared as written.</typeparam>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="record">The record it stands beside.</param>
    /// <param name="kind">What it holds.</param>
    /// <param name="keyOf">The key an item names.</param>
    /// <exception cref="BesideRecordUnreadException">It does not read as this build writes it, said naming it.</exception>
    /// <exception cref="IOException">It could not be read, raised as the system raised it.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static BesideIndex<T, TKey> Indexed<T, TKey>(IFileSystem fileSystem, string record, string kind, Func<T, TKey> keyOf)
        where T : class
        where TKey : notnull
        => new(Read<T>(fileSystem, record, kind), keyOf);

    /// <summary>
    /// <see cref="Indexed{T, TKey}(IFileSystem, string, string, Func{T, TKey})"/>, refused as <paramref name="refusal"/> says
    /// where it cannot be read (<see cref="MachineWideFile.Read{T}"/>): for a record refused alike where it cannot be. Where it
    /// does not read as this build's JSON, the refusal ends saying what removing it does (<see cref="Removing"/>) - never what
    /// removing the record would, which it is not. The systems of processes that ended with their machine are none
    /// (<see cref="MachineWideFile.ReadHolds{T}"/>); a copy's places are no hold, and are never read as none.
    /// </summary>
    /// <typeparam name="T">One item it holds.</typeparam>
    /// <typeparam name="TKey">What an item names, compared as written.</typeparam>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="record">The record it stands beside.</param>
    /// <param name="kind">What it holds.</param>
    /// <param name="keyOf">The key an item names.</param>
    /// <param name="refusal">Says the refusal, from why it could not be read, naming the file beside the record.</param>
    /// <exception cref="HarnessException">It could not be read, or not as this build writes it.</exception>
    public static BesideIndex<T, TKey> Indexed<T, TKey>(IFileSystem fileSystem, string record, string kind, Func<T, TKey> keyOf, Func<Exception, string> refusal)
        where T : class
        where TKey : notnull
        => new(
            (string.Equals(kind, RecordedSystems.Kind, StringComparison.Ordinal)
                ? MachineWideFile.ReadHolds<List<T>>(fileSystem, FileOf(record, kind), refusal, Removing(kind))
                : MachineWideFile.Read<List<T>>(fileSystem, FileOf(record, kind), refusal, Removing(kind))) ?? [],
            keyOf);

    /// <summary>
    /// What removing the file beside a record holding <paramref name="kind"/> does, as a refusal of that file that cannot be
    /// read says it: the one owner of those words, so no such file is ever told the remedy of its record.
    /// </summary>
    /// <param name="kind">
    /// What it holds: <see cref="RecordedSystems.Kind"/>, <see cref="Sync.HostCopyRecord.PlacesKind"/>,
    /// <see cref="Sync.LocalSyncTransport.OriginKind"/>, <see cref="Orchestration.OrchestrationStore.ChangesKeptKind"/> or
    /// <see cref="SystemsClaim.Kind"/>.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">No file of that kind is kept beside a record.</exception>
    public static string Removing(string kind) => kind switch
    {
        RecordedSystems.Kind => "Removing it keeps the record, each process it names then judged by its machine's name, as a release before this one judges it.",
        Sync.HostCopyRecord.PlacesKind => "Removing it forgets no copy, only each one's place on Windows: a copy a WSL distribution synced is then told by its tree as that distribution spells it.",
        Sync.LocalSyncTransport.OriginKind => "Removing it keeps the marker, which still tells a copy this tool made; only the machine of the tree it is a copy of and its place on Windows are then untold, as an earlier release's marker leaves them.",
        Orchestration.OrchestrationStore.ChangesKeptKind => "Removing it keeps the agent's record, its own changes then no longer said to be kept, as a release before this one leaves them.",
        _ when string.Equals(kind, SystemsClaim.Kind, StringComparison.Ordinal) => "Removing it lets the next change of the record go on; removed while a change of the record still holds it, two changes of the record would each write over the other's.",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "No file of that kind is kept beside a record."),
    };

    /// <summary>
    /// Writes the file beside <paramref name="record"/> holding <paramref name="items"/> of <paramref name="kind"/>, whole, and
    /// then the record itself by <paramref name="written"/>: its directory made where it is not there - a sync pieces directory
    /// no sync has made yet, for a record in a tree's harness directory itself. Where the record could not be written and none
    /// stands there, the file beside it is taken back, so a write that failed leaves nothing of the record it was for
    /// (<see cref="TakeBack"/>). Where an earlier record stands, the file stays, for that record is still told by it of
    /// whatever both name; what only the earlier record names is untold until its next write - a process of it judged by its
    /// machine's name.
    /// </summary>
    /// <typeparam name="T">One item it holds.</typeparam>
    /// <param name="fileSystem">Writes it.</param>
    /// <param name="record">The record it stands beside.</param>
    /// <param name="kind">What it holds.</param>
    /// <param name="items">What it holds.</param>
    /// <param name="written">Writes the record itself, once the file beside it is written.</param>
    /// <param name="cancellationToken">The stop of the work the record is written for.</param>
    public static void Write<T>(IFileSystem fileSystem, string record, string kind, IReadOnlyList<T> items, Action written, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(written);

        MakeDirectoryOf(fileSystem, record);
        JsonStateFile.Write(fileSystem, FileOf(record, kind), items, cancellationToken);

        try
        {
            written();
        }
        catch (Exception unwritten)
        {
            TakeBack(unwritten, fileSystem, record, kind, () => Remove(fileSystem, record, kind));
            throw;
        }
    }

    /// <summary>
    /// Takes back the file beside <paramref name="record"/> holding <paramref name="kind"/>, once <paramref name="unwritten"/>
    /// ended the record's own write, where no record stands there: nothing raised where it is gone, or where a record stands,
    /// for the caller to raise <paramref name="unwritten"/> as it came. What taking it back met is said beside that ending,
    /// never in its place, by the one rule of what is taken back of a write that ended (<see cref="TemporaryBeside.TakeBackMade"/>):
    /// where it was a file failure, a file failure stays one, so whoever names the record's file to it still does, and a stop
    /// stays a stop; a place the harness cannot look into, or a defect, is raised beside the ending, a place ending a file
    /// failure refused (<see cref="HarnessExit.Refused"/>), no file failure any more.
    /// </summary>
    /// <param name="unwritten">What ended the record's write.</param>
    /// <param name="fileSystem">Tells whether a record stands.</param>
    /// <param name="record">The record.</param>
    /// <param name="kind">What the file beside it holds.</param>
    /// <param name="remove">Removes the file beside it, in the way its writer reaches it; nothing where none is there.</param>
    internal static void TakeBack(Exception unwritten, IFileSystem fileSystem, string record, string kind, Action remove)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(remove);

        TemporaryBeside.TakeBackMade(
            unwritten,
            left => TemporaryBeside.UnremovedAs(FileOf(record, kind), $"written to stand beside '{record}'", left),
            () =>
            {
                if (fileSystem.KindOf(record) == PathKind.None)
                {
                    remove();
                }
            });
    }

    /// <summary>Removes the file beside <paramref name="record"/> holding <paramref name="kind"/>, where one stands: done wherever the record itself is removed.</summary>
    /// <param name="fileSystem">Removes it.</param>
    /// <param name="record">The record it stands beside.</param>
    /// <param name="kind">What it holds.</param>
    public static void Remove(IFileSystem fileSystem, string record, string kind)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var beside = FileOf(record, kind);

        if (fileSystem.KindOf(beside) != PathKind.None)
        {
            FileHolds.RemoveRecord(fileSystem, beside);
        }
    }
}

/// <summary>
/// A file beside a record that does not read as this build writes it (<see cref="BesideRecord.Read{T}(IFileSystem, string, string)"/>):
/// its words name that file, never the record - whose remedy is not its own - and say what removing it does
/// (<see cref="BesideRecord.Removing"/>), for every reader of such a file to say, or refuse with, as it says any other.
/// </summary>
public sealed class BesideRecordUnreadException : JsonException
{
    /// <summary>The file beside <paramref name="record"/> holding <paramref name="kind"/>, at <paramref name="file"/>, that <paramref name="unread"/> says does not read.</summary>
    /// <param name="file">The file.</param>
    /// <param name="record">The record it stands beside.</param>
    /// <param name="kind">What it holds.</param>
    /// <param name="unread">Why it does not read.</param>
    public BesideRecordUnreadException(string file, string record, string kind, JsonException unread)
        : base(
            $"'{file}', beside '{record}', does not read as this build writes it: {ReportText.Sentence(unread?.Message ?? string.Empty)} {BesideRecord.Removing(kind)}",
            unread)
    {
        File = file;
        Why = ReportText.Sentence(unread?.Message ?? string.Empty);
    }

    /// <summary>The file beside the record.</summary>
    public string File { get; }

    /// <summary>Why it does not read, as a sentence: for a reader that names the file in words of its own.</summary>
    public string Why { get; }
}

/// <summary>
/// The systems the processes a record names run on (<see cref="IRecordedProcess.System"/>), kept beside it
/// (<see cref="BesideRecord"/>): Windows and its WSL, one name and two systems, both read such a record, and a build before
/// systems were recorded reads it strictly.
/// </summary>
/// <remarks>
/// Each process it tells is named by its machine, its process id and its stamp, so one an earlier build left beside a record
/// it has since rewritten tells nothing of a process it does not name, and a process it does not name is untold, judged by
/// its machine's name as before (<see cref="ProcessHolders"/>). A record with nothing beside it is untold alike. Written
/// before the record, so a reader that finds a record of this build's finds its system with it; one that reads the file
/// beside it before the record is written reads the record it replaces, which it does not name, as untold.
/// </remarks>
public sealed class RecordedSystems
{
    /// <summary>What the file beside a record holds, as its name says it (<see cref="BesideRecord.FileOf"/>).</summary>
    public const string Kind = "systems";

    /// <summary>A record nothing stands beside: every process it names untold.</summary>
    public static RecordedSystems Untold { get; } = new(new([], KeyOf));

    /// <summary>Each process told, indexed once as read by the machine's name, process id and stamp that name it.</summary>
    private readonly BesideIndex<SystemOfProcess, (string Machine, int ProcessId, string? ProcessStamp)> _told;

    private RecordedSystems(BesideIndex<SystemOfProcess, (string Machine, int ProcessId, string? ProcessStamp)> told) => _told = told;

    /// <summary>The key each process told is looked up by: the machine's name, process id and stamp that name it.</summary>
    private static (string Machine, int ProcessId, string? ProcessStamp) KeyOf(SystemOfProcess process)
        => (process.Machine, process.ProcessId, process.ProcessStamp);

    /// <summary>The file beside the record <paramref name="record"/> that tells its processes' systems.</summary>
    /// <param name="record">The record.</param>
    public static string FileOf(string record) => BesideRecord.FileOf(record, Kind);

    /// <summary>The systems the file beside <paramref name="record"/> tells; <see cref="Untold"/> where none stands there.</summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="record">The record it stands beside.</param>
    /// <exception cref="BesideRecordUnreadException">It does not read as this build writes it, said naming it.</exception>
    /// <exception cref="IOException">It could not be read, raised as the system raised it.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static RecordedSystems Read(IFileSystem fileSystem, string record)
        => new(BesideRecord.Indexed<SystemOfProcess, (string, int, string?)>(fileSystem, record, Kind, KeyOf));

    /// <summary>
    /// The systems the file beside <paramref name="record"/> tells, refused as <paramref name="refusal"/> says where it cannot
    /// be read (<see cref="BesideRecord.Indexed{T, TKey}(IFileSystem, string, string, Func{T, TKey}, Func{Exception, string})"/>).
    /// </summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="record">The record it stands beside.</param>
    /// <param name="refusal">Says the refusal, from why it could not be read, naming the file beside the record; what removing it does is said after it (<see cref="BesideRecord.Removing"/>).</param>
    /// <exception cref="HarnessException">It could not be read, or not as this build writes it.</exception>
    public static RecordedSystems Read(IFileSystem fileSystem, string record, Func<Exception, string> refusal)
        => new(BesideRecord.Indexed<SystemOfProcess, (string, int, string?)>(fileSystem, record, Kind, KeyOf, refusal));

    /// <summary>
    /// Writes the file beside <paramref name="record"/>, telling the system of each of <paramref name="processes"/> that
    /// records one, then the record itself by <paramref name="written"/>: taken back where that fails and no record stands
    /// there (<see cref="BesideRecord.Write"/>).
    /// </summary>
    /// <param name="fileSystem">Writes it.</param>
    /// <param name="record">The record it stands beside, its directory already there.</param>
    /// <param name="processes">The processes the record will name.</param>
    /// <param name="written">Writes the record itself, once the file beside it is written.</param>
    /// <param name="cancellationToken">The stop of the work the record is written for.</param>
    public static void Write(IFileSystem fileSystem, string record, IEnumerable<IRecordedProcess> processes, Action written, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(processes);

        BesideRecord.Write(
            fileSystem,
            record,
            Kind,
            [.. processes
                .Where(process => process.System is not null)
                .Select(process => new SystemOfProcess(process.Machine, process.ProcessId, process.ProcessStamp, process.System!))
                .Distinct()],
            written,
            cancellationToken);
    }

    /// <summary>
    /// Removes <paramref name="record"/>, then the file beside it that tells its processes' systems, where one stands: the one
    /// removal of a record this tool wrote of a process - a run's or a side-task's owner, a claim's, a child session's, packs' -
    /// so neither is left without the other. Each once no other program's open of it forbids that
    /// (<see cref="FileHolds.RemoveRecord"/>), for such a record goes as the work it was written for ends.
    /// </summary>
    /// <param name="fileSystem">Removes them.</param>
    /// <param name="record">The record.</param>
    /// <param name="told">Told each wait; the running operation's teller (<see cref="Waits.Told"/>) where null.</param>
    /// <param name="clock">Times the waits; the system's where null.</param>
    public static void RemoveWithRecord(IFileSystem fileSystem, string record, Action<WaitTold>? told = null, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(record);

        foreach (var file in new[] { record, FileOf(record) })
        {
            if (fileSystem.KindOf(file) == PathKind.None)
            {
                continue;
            }

            FileHolds.RemoveRecord(fileSystem, file, told, clock);
        }
    }

    /// <summary>Removes the file beside <paramref name="record"/> that tells its processes' systems, where one stands.</summary>
    /// <param name="fileSystem">Removes it.</param>
    /// <param name="record">The record it stands beside.</param>
    public static void Remove(IFileSystem fileSystem, string record) => BesideRecord.Remove(fileSystem, record, Kind);

    /// <summary>
    /// The system <paramref name="process"/> runs on, as the file beside its record tells it; <see langword="null"/> where it
    /// names no such process.
    /// </summary>
    /// <param name="process">A process its record names, as the record was read.</param>
    public string? Of(IRecordedProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);

        return _told.Of((process.Machine, process.ProcessId, process.ProcessStamp))?.System;
    }
}

/// <summary>One process a record names, with the system it runs on, as the file beside the record tells it (<see cref="RecordedSystems"/>).</summary>
/// <param name="Machine">The machine it runs on, by its name, as its record names it.</param>
/// <param name="ProcessId">Its process id.</param>
/// <param name="ProcessStamp">What tells it from another that inherits its id, as its record has it; none where it has none.</param>
/// <param name="System">The system it runs on (<see cref="IProcessIdentity.CurrentSystem"/>).</param>
/// <remarks>It names a process with the same machine's name, process id and stamp, each as written (<see cref="RecordedSystems.Of"/>).</remarks>
public sealed record SystemOfProcess(string Machine, int ProcessId, string? ProcessStamp, string System);

/// <summary>
/// What a file beside a record holds (<see cref="BesideRecord"/>), indexed once as it is read by the key each item names
/// what of the record it speaks of by - the first item of a key, where two name one - so each lookup is one: a reader of a
/// record of many entries and the file beside it is linear in how many there are, never one scan of the file per entry.
/// </summary>
/// <typeparam name="T">One item the file holds.</typeparam>
/// <typeparam name="TKey">What an item names, compared as written.</typeparam>
/// <param name="items">What the file holds.</param>
/// <param name="keyOf">The key an item names.</param>
public sealed class BesideIndex<T, TKey>(IEnumerable<T> items, Func<T, TKey> keyOf)
    where T : class
    where TKey : notnull
{
    private readonly Dictionary<TKey, T> _byKey = Indexed(items, keyOf);

    /// <summary>The item that names <paramref name="key"/>; <see langword="null"/> where none does.</summary>
    /// <param name="key">What of the record is asked after.</param>
    public T? Of(TKey key) => _byKey.GetValueOrDefault(key);

    private static Dictionary<TKey, T> Indexed(IEnumerable<T> items, Func<T, TKey> keyOf)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(keyOf);

        var byKey = new Dictionary<TKey, T>();

        foreach (var item in items)
        {
            byKey.TryAdd(keyOf(item), item);
        }

        return byKey;
    }
}
