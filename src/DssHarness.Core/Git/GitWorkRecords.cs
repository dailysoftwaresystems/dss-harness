using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// Which git directories the work of each launch on the machine may write, and which each launch seals, kept where every
/// process of the tool's reads them: whether the work writes a git directory is a fact of every launch over it, never of
/// one process's alone - a git directory one process's launch seals may be one another process's launch lets its work
/// write, which the first would never know from its own pins.
/// </summary>
/// <remarks>
/// <para>
/// One file, in the isolation's own directory as the account places it (<see cref="UserState.AccountIsolationDirectory"/>),
/// which no variable of a process moves, so every process of the account keeps its record in the same one, whatever
/// environment each was started with - a service's and the user's shell's alike, but a build handed to this machine, which keeps one of its own (<see cref="FileIn"/>); changed and read under the one lock
/// every file processes decide by is changed under (<see cref="MachineWideFile"/>): a read never meets a rewrite half done, and two launches recording at once each keep the other's record. Each process
/// that launches work keeps one record in it, for its life - what its launches' work wrote stays written once the launch
/// ends - and takes it out as it ends (<see cref="LeaveAll"/>) - united over its launches: the places their work writes, and the git directories they seal. A launch whose work
/// runs without the isolation writes every place. A record whose process has ended, killed before it could take it out, is no longer read, and is swept at the
/// next change; one of another machine's, which cannot be asked whether it still runs, stands.
/// </para>
/// <para>
/// Two versions of the tool work side by side on one account, and each has to know what the other's launches pin and write. So this file
/// holds the keys the oldest release that may stand beside this one reads, and no other: a key that release does not know would refuse
/// every git it runs. What a later version adds to tell of a launch stands beside it, in <see cref="LaunchesName"/> (<see cref="GitLaunch"/>).
/// </para>
/// <para>
/// A git directory counts as sealed only where every live record says so (<see cref="Seals"/>): one record seals it - it,
/// or a git directory it stands in - and none lets the work write it - a place written that it is, or is below. A git
/// directory no live record names, a file that cannot be read, a record with no file to be kept in: each is the work's.
/// </para>
/// <para>
/// A file that cannot be read never counts as one that names no tree and no place: which trees other processes' launches pin, and what
/// their work writes, is then not told, and a git run as if there were none could meet such a tree as its work left it. So whoever asks either is
/// refused, naming the file (<see cref="Pinned"/>, <see cref="Writes"/>). One a power cut left with nothing in it before this machine last started names nobody
/// who still runs, and holds nothing (<see cref="MachineWideFile.ReadHolds{T}"/>). The isolation shows what runs inside it the file as it is, so a process there meets the same trees and is
/// refused alike. On Linux and Windows it cannot ask after a launch recorded outside, which then counts as running (<see cref="ProcessHolders.Stands(IProcessIdentity, IRecordedProcess)"/>):
/// a tree whose launch has ended meanwhile stays pinned there all the same.
/// </para>
/// <para>
/// Inside the isolation of the very launch that pinned a tree, the tool's git meets that tree as it stands, as the work's own git does there: what the isolation
/// keeps from the one it keeps from the other, the mirror's place among it. That it runs there a process tells by the mark recorded with the tree
/// (<see cref="GitWorkPin.Mark"/>, <see cref="HeldTrees"/>).
/// </para>
/// </remarks>
/// <param name="fileSystem">Reads and writes the file, and names each directory whole.</param>
/// <param name="identity">This process, as its record names it, and whether the process of each other record still runs.</param>
/// <param name="file">The file; null where the account's isolation directory cannot be named (<see cref="FileIn"/>), and then no launch of this process pins a git directory, nor reads one sealed.</param>
/// <param name="inAnothers">Whether this process runs inside an isolation that is not this tool's, which a refusal of a denied look then says (<see cref="HeldTrees.Closed"/>); as the system says it where left out.</param>
/// <param name="account">The account's isolation directory, whose locks and trees made every build shares; the file's own directory where left out.</param>
/// <param name="clock">Times the waits for another process's launch, and says since when this process works; the system's where null.</param>
public sealed partial class GitWorkRecords(IFileSystem fileSystem, IProcessIdentity identity, string? file, Func<bool>? inAnothers = null, string? account = null, TimeProvider? clock = null)
{
    private readonly Func<bool> _inAnothers = inAnothers ?? HeldTrees.InAnothers;

    private readonly Lock _reading = new();

    /// <summary>The file as last read, with how it stood then; null before any read, or where none was there.</summary>
    private (FileStanding Standing, GitWorkRecordFile? File)? _read;

    /// <summary>The file's name, in the isolation's own directory.</summary>
    public const string FileName = "git-directories.json";

    /// <summary>The directory, in the isolation's own, that holds the lock of every mirror's place (<see cref="MirrorLock"/>).</summary>
    public const string LocksName = "mirror-locks";

    /// <summary>
    /// The directory the lock of every mirror's place is kept in (<see cref="MirrorLock"/>), in the account's isolation
    /// directory beside this file, so every process of the account holds the same lock for a place: the tool's own state,
    /// which every launch's isolation hides, so no launch's work opens a lock to hold it - whichever tree the launch works
    /// over, and whichever process launched it. Null where no file can be named, and then no launch of this process pins.
    /// </summary>
    public string? Locks => file is null ? null : LocksIn(account ?? Path.GetDirectoryName(file)!);

    /// <summary>The directory of the mirrors' locks in the account's isolation directory <paramref name="isolationDirectory"/> (<see cref="Locks"/>).</summary>
    /// <param name="isolationDirectory">The account's isolation directory (<see cref="UserState.AccountIsolationDirectory"/>).</param>
    public static string LocksIn(string isolationDirectory) => Path.Combine(isolationDirectory, LocksName);

    /// <summary>Makes the directory the mirrors' locks are kept in (<see cref="Locks"/>), where no launch has made it yet.</summary>
    /// <exception cref="HarnessException">It could not be made.</exception>
    internal void MakeLocks()
    {
        if (Locks is { } locks)
        {
            MachineWideFile.Written($"The directory of the mirrors' locks '{locks}'", "No git runs over a tree the tool made until it can be.", () => fileSystem.CreateDirectory(locks));
        }
    }

    /// <summary>The record of the trees the tool made, beside this file; null where no file can be named.</summary>
    internal MadeTrees? Made => file is null ? null : field ??= new MadeTrees(fileSystem, Path.Combine(account ?? Path.GetDirectoryName(file)!, MadeTrees.DirectoryName), Native, _inAnothers);

    /// <summary>Tells one directory from another, and puts what changed in one on the disk, for that record; the system's where null.</summary>
    internal IHeldNative? Native { get; init; }

    /// <summary>
    /// The file, as <see cref="UserState.AccountIsolationDirectory"/> places it - by the account's home as the system keeps
    /// it, never by a variable of this process's; null where the system keeps no home for the account. A build handed to this machine keeps it among its
    /// own records (<paramref name="own"/>), for the release beside it could not read one written newer: neither then knows what the other's launches
    /// pin, and what keeps the two out of one tree is the hold on a host's copy, which both read.
    /// </summary>
    /// <param name="host">This machine: its account's home and its system.</param>
    /// <param name="own">Where this build keeps its own records (<see cref="UserState.Own"/>); null where it is not one handed over.</param>
    public static string? FileIn(IHostPlatform host, string? own = null)
        => UserState.AccountIsolationDirectory(host) is { } directory ? Path.Combine(own ?? directory, FileName) : null;

    /// <summary>
    /// Records, before the launch's work starts, that it seals <paramref name="sealedDirectories"/>, writes
    /// <paramref name="writes"/> and pins <paramref name="pins"/>, into this process's record; where no file can be named,
    /// nothing - no launch of this process pins then (<see cref="FileIn"/>).
    /// </summary>
    /// <param name="sealedDirectories">The git directories the launch pins that its work writes no part of, each whole as the system names it.</param>
    /// <param name="writes">The places the launch's work writes, each whole; null where it writes every place, as a launch without the isolation does.</param>
    /// <param name="pins">The trees the launch pins, as it pins them (<see cref="GitDirectoryPins.Pin"/>): for every other process's gits to meet them as this one's do (<see cref="Pinned"/>); none where null.</param>
    /// <exception cref="HarnessException">The file could not be read or written: no launch's work starts until it can be.</exception>
    public void Record(IReadOnlyList<string> sealedDirectories, IReadOnlyList<string>? writes, IReadOnlyList<GitWorkPin>? pins = null)
    {
        ArgumentNullException.ThrowIfNull(sealedDirectories);

        if (file is not { } path)
        {
            return;
        }

        var named = $"The record of the git directories each launch's work writes '{path}'";

        MachineWideFile.Written(named, Unwritten, () => fileSystem.CreateDirectory(Path.GetDirectoryName(path)!));
        MachineWideFile.Update(fileSystem, path, MachineWideFile.Window, () =>
        {
            var read = MachineWideFile.ReadHolds<GitWorkRecordFile>(fileSystem, path, ex => Unread(path, ex), Remove);
            var mine = new GitWorkRecord(identity.CurrentMachine, identity.CurrentId, identity.Current, [.. sealedDirectories], writes is null ? null : [.. writes], identity.CurrentSystem)
            {
                Pins = pins is null ? null : [.. pins],
                NamesGit = true,
            };
            var kept = new List<GitWorkRecord>();

            foreach (var record in read?.Records ?? [])
            {
                if (Mine(record))
                {
                    mine = United(record, mine);
                }
                else if (identity.Stands(record))
                {
                    kept.Add(record);
                }
            }

            kept.Add(mine);
            Recorded[this] = true;
            MachineWideFile.Written(named, Unwritten, () => JsonStateFile.Write(fileSystem, path, new GitWorkRecordFile(kept), CancellationToken.None));
            Began(path);

            return true;
        });
    }

    /// <summary>The records this process wrote of itself, which it takes out as it ends.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<GitWorkRecords, bool> Recorded = new();

    /// <summary>
    /// Takes this process's record out of every file it wrote one in, for the program's own end alone: a command served beside others in
    /// one process leaves the record they share.
    /// </summary>
    public static void LeaveAll()
    {
        foreach (var records in Recorded.Keys)
        {
            // Why one stayed is said to nobody: nothing hangs on it, and what ends the command is its own.
            _ = records.Leave();
        }
    }

    /// <summary>
    /// Takes this process's record out, and those of processes that have ended: none of its launches runs, and no more begins. Where the
    /// file cannot be read or changed, or another process holds it longer than <see cref="LeavesWithin"/>, it stays as it is: a record
    /// whose process has ended is read by nobody, and the command's own ending is neither held up by it nor replaced.
    /// </summary>
    /// <returns>What kept it there, a place on the way that cannot be told among it; null where it is out, or there was none.</returns>
    internal Exception? Leave()
    {
        _ = Recorded.TryRemove(this, out _);

        if (file is not { } path)
        {
            return null;
        }

        try
        {
            _ = MachineWideFile.Update(fileSystem, path, LeavesWithin, () =>
            {
                Left(path);

                if (MachineWideFile.TryRead<GitWorkRecordFile>(fileSystem, path, out var read, out _) && read?.Records is { } records)
                {
                    List<GitWorkRecord> kept = [.. records.Where(record => !Mine(record) && identity.Stands(record))];

                    if (kept.Count < records.Count)
                    {
                        MachineWideFile.Written($"The record of the git directories each launch's work writes '{path}'", Unwritten, () => JsonStateFile.Write(fileSystem, path, new GitWorkRecordFile(kept), CancellationToken.None));
                    }
                }

                return true;
            });

            return null;
        }
        catch (Exception ex) when (KnownCauses.Answerable(ex) || KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            // The next change of the file by any process sweeps it.
            return ex;
        }
    }

    /// <summary>How long a process that ends waits for another's change of the file.</summary>
    private static readonly TimeSpan LeavesWithin = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Whether <paramref name="gitDirectory"/> is sealed by every launch that runs: a live record seals it, or a git
    /// directory it stands in, and none lets its work write it, or a place it is below; never where no file is, or it cannot
    /// be read, nor where where the git directory leads cannot be told (<see cref="Whole"/>).
    /// </summary>
    /// <param name="gitDirectory">A pinned tree's git directory that holds its configuration: its common one.</param>
    public bool Seals(string gitDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gitDirectory);

        if (file is not { } path)
        {
            return false;
        }

        string whole;

        try
        {
            whole = Whole(gitDirectory);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }

        if (Current(path).File is not { } read)
        {
            return false;
        }

        var live = read.Records.Where(Live).ToList();

        return live.Any(record => record.Sealed.Any(directory => Within(directory, whole)))
            && !live.Any(record => record.Writes is null || WritesIt(record, whole));
    }

    /// <summary>
    /// Whether <paramref name="gitDirectory"/> would count as sealed (<see cref="Seals"/>) but for a live launch whose work ran
    /// without the isolation, of this process or another: no launch's work writes it by a place it names.
    /// </summary>
    /// <param name="gitDirectory">A pinned tree's common git directory.</param>
    public bool UnsealedByWorkOutsideAlone(string gitDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gitDirectory);

        try
        {
            return file is { } path && Whole(gitDirectory) is var whole && Current(path).File is { } read
                && read.Records.Where(Live).ToList() is var live
                && live.Any(record => record.Writes is null)
                && live.Any(record => record.Sealed.Any(directory => Within(directory, whole)))
                && !live.Any(record => WritesIt(record, whole));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }
    }

    /// <summary>The processes of the live records whose work ran without the isolation, this one among them, each once.</summary>
    /// <exception cref="HarnessException">The file could not be read (<see cref="UnreadByAGit"/>).</exception>
    public IReadOnlyList<int> OutsideProcesses()
        => [.. (Read()?.Records ?? []).Where(record => record.Writes is null && identity.Stands(record)).Select(record => record.ProcessId).Distinct().Order()];

    /// <summary>
    /// Each tree a live launch of another process of the tool's pinned, as its record names it (<see cref="GitWorkRecord.Pins"/>),
    /// read as the records stand now - once for each change of them: so every git of this process's in it meets it as the
    /// launching process's gits do, over its mirror, never as it stands, which that launch's work writes
    /// (<see cref="GitDirectoryPins"/>). None where no file is.
    /// </summary>
    /// <exception cref="HarnessException">The file could not be read (<see cref="UnreadByAGit"/>).</exception>
    public IReadOnlyList<GitWorkPin> Pinned()
    {
        if (Read() is not { } read)
        {
            return [];
        }

        return [.. read.Records
            .Where(record => record.Pins is { Count: > 0 } && !Mine(record) && Live(record))
            .SelectMany(record => record.Pins!)];
    }

    /// <summary>
    /// What the work of each live launch of every process's writes - this process's own record among them - as each record
    /// names it (<see cref="GitWorkRecord.Writes"/>): a list of whole places, or null where a launch's work writes every
    /// place, as one without the isolation does. Read as the records stand now, once for each change of them; none where no
    /// file is. What <see cref="GitDirectoryPins.WorkWrites"/> answers from, with every pin.
    /// </summary>
    /// <exception cref="HarnessException">The file could not be read (<see cref="UnreadByAGit"/>).</exception>
    public IReadOnlyList<IReadOnlyList<string>?> Writes()
    {
        if (Read() is not { } read)
        {
            return [];
        }

        return [.. read.Records
            .Where(Live)
            .Select(record => record.Writes)];
    }

    /// <summary>Whether <paramref name="record"/> is this process's own (<see cref="ProcessHolders.IsThisProcess(IProcessIdentity, IRecordedProcess)"/>).</summary>
    private bool Mine(GitWorkRecord record) => identity.IsThisProcess(record);

    /// <summary>How the file stands now: written anew by each launch of every process, so one that began and ended since is told by it; null where none is there.</summary>
    /// <exception cref="IOException">It could not be looked at.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look at it.</exception>
    internal FileStanding? Standing() => file is { } path ? fileSystem.StandingOf(path) : null;

    /// <summary>What the file holds as it stands (<see cref="Current"/>); null where none is there, or none can be named.</summary>
    /// <exception cref="HarnessException">It could not be read (<see cref="UnreadByAGit"/>).</exception>
    private GitWorkRecordFile? Read()
    {
        if (file is not { } path)
        {
            return null;
        }

        var (read, unread) = Current(path);

        return unread is null ? read : throw unread;
    }

    /// <summary>
    /// The file at <paramref name="path"/> as it stands: read and parsed once for each change - every change is the file
    /// written anew whole (<see cref="JsonStateFile"/>), so one that stands as it stood when last read, its length,
    /// its write and its making alike (<see cref="IFileSystem.StandingOf"/>), holds what that read found - else under the
    /// lock every change is made under, as every read of it is. So a pin answered many times over, a sync's includes among
    /// them, costs a look at the file each and one read for each change. No file where none is there; and the refusal of it, where it cannot be read - asked again at the next look, for what kept it from being read may pass.
    /// </summary>
    private (GitWorkRecordFile? File, HarnessException? Unread) Current(string path)
    {
        FileStanding? standing = null;
        var looked = true;
        var closed = false;

        try
        {
            standing = fileSystem.StandingOf(path);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Read all the same, which says why it cannot be: never kept, for what it stands as is not told. Without its lock where an isolation that is not this tool's denied it, which
            // may keep the lock from this process too.
            looked = false;
            closed = HeldTrees.ClosedBy(ex, _inAnothers);
        }

        if (looked && standing is null)
        {
            return (null, null);
        }

        lock (_reading)
        {
            if (looked && _read is { } kept && kept.Standing == standing)
            {
                return (kept.File, null);
            }
        }

        // Looked at before the read: a change that lands between the two stands otherwise at the next look, which reads it.
        var (read, refused) = closed ? Held() : MachineWideFile.Update(fileSystem, path, MachineWideFile.Window, Held);

        if (refused is not null)
        {
            return (null, refused);
        }

        if (standing is not null)
        {
            lock (_reading)
            {
                _read = (standing, read);
            }
        }

        return (read, null);

        (GitWorkRecordFile? File, HarnessException? Unread) Held()
        {
            var why = MachineWideFile.RefusedHolds<GitWorkRecordFile>(fileSystem, path, ex => HeldTrees.Closed(UnreadByAGit(path, ex), ex, _inAnothers), Remove, out var held);

            return (held, why);
        }
    }

    /// <summary>Why no launch's work starts while the file cannot be written.</summary>
    public const string Unwritten = "No launch's work starts until it can be written.";

    /// <summary>
    /// What to do about the record where it does not read as this build's JSON - and only there (<see cref="MachineWideFile.Read{T}"/>):
    /// one the disk would not give is kept, as whoever holds it or the disk may give it again.
    /// </summary>
    public const string Remove = $"A newer {ToolPackage.Command} on this machine may have written it: then update this one to the same version. Else remove the file once no agent's work runs on this machine.";

    /// <summary>
    /// Why no launch's work starts where <paramref name="path"/> cannot be read: a change would write over the records of
    /// every other process's launches, and nothing reads it as none. What to do about one that does not read is said after
    /// it, by the reader (<see cref="Remove"/>).
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="unread">Why it could not be read.</param>
    public static string Unread(string path, Exception unread)
    {
        ArgumentNullException.ThrowIfNull(unread);

        return $"The record of the git directories each launch's work writes '{path}' could not be read: {ReportText.Sentence(unread.Message)} "
            + "No launch's work starts until it can be read.";
    }

    /// <summary>
    /// Why no git of this tool runs where <paramref name="path"/> cannot be read: one in a tree the work of another process's launch writes
    /// would meet it as that work left it. What to do about one that does not read is said after it (<see cref="Remove"/>).
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="unread">Why it could not be read.</param>
    public static string UnreadByAGit(string path, Exception unread)
    {
        ArgumentNullException.ThrowIfNull(unread);

        return $"The record of the git directories each launch's work writes '{path}' could not be read: {ReportText.Sentence(unread.Message)} "
            + "Which trees the agents' work writes is not told, so no git of this tool runs until it can be read.";
    }

    /// <summary>
    /// Two records of this process's, united: what either seals, what either writes - every place where either writes every
    /// place - and what either pins, a tree pinned by both as the later pinned it, its git directory the work's where either
    /// said so and what the work writes united, as this process's own pins are (<see cref="GitDirectoryPins.Pin"/>). A git
    /// directory one seals below a place the other writes with no seal of its own is named among what is written, so the
    /// seal of the one never speaks for the other.
    /// </summary>
    private static GitWorkRecord United(GitWorkRecord was, GitWorkRecord now)
    {
        var pins = new Dictionary<string, GitWorkPin>(PathCase.Comparer);

        foreach (var pin in (was.Pins ?? []).Concat(now.Pins ?? []))
        {
            pins[pin.Tree] = pins.TryGetValue(pin.Tree, out var pinnedBefore)
                && string.Equals(pinnedBefore.GitDirectory, pin.GitDirectory, PathCase.Compared) && string.Equals(pinnedBefore.CommonDirectory, pin.CommonDirectory, PathCase.Compared)
                    ? pin with
                    {
                        WritesGit = pin.WritesGit || pinnedBefore.WritesGit,
                        Written = pinnedBefore.Written is { } earlier && pin.Written is { } later ? [.. earlier.Union(later, PathCase.Comparer)] : null,
                    }
                    : pin;
        }

        return now with
        {
            Sealed = [.. was.Sealed.Union(now.Sealed, PathCase.Comparer)],
            Writes = was.Writes is { } before && now.Writes is { } after
                ? [.. before.Union(after, PathCase.Comparer).Union(Unsealed(was, now), PathCase.Comparer).Union(Unsealed(now, was), PathCase.Comparer)]
                : null,
            NamesGit = was.NamesGit && now.NamesGit,
            Pins = was.Pins is null && now.Pins is null ? null : [.. pins.Values],
        };
    }

    /// <summary>What <paramref name="sealing"/> seals that <paramref name="writing"/> writes by a place above it and seals no part of the way to: each walked up once.</summary>
    private static IEnumerable<string> Unsealed(GitWorkRecord writing, GitWorkRecord sealing)
    {
        var written = Set(writing.Writes ?? []);
        var held = Set(writing.Sealed);

        return sealing.Sealed.Where(directory => ByAPlaceAbove(directory, written, held));
    }

    /// <summary>
    /// Whether the work of <paramref name="record"/> writes the git directory <paramref name="whole"/>, or git's own files in it
    /// (<see cref="GitsOwn"/>), by a place it names. A place above the directory counts only where the record seals no
    /// directory below that place on the way, itself among them: a toolchain's work writes a tree and nothing of its git directory, which its
    /// launch seals whole. A launch whose work does write a git directory in a place it writes names that directory
    /// (<see cref="Agents.Isolation.AgentIsolation"/>), as <see cref="GitWorkRecord.NamesGit"/> says it does; in a record that does not say
    /// so, every place above counts.
    /// </summary>
    private static bool WritesIt(GitWorkRecord record, string whole)
    {
        var written = Set(record.Writes ?? []);
        var held = Set(record.NamesGit ? record.Sealed ?? [] : []);
        var at = Path.TrimEndingDirectorySeparator(whole);

        return ByAPlaceAbove(at, written, held)
            || written.Any(place => Within(at, place) && GitsOwn.Contains(place[(at.Length + 1)..].Split(Path.DirectorySeparatorChar, 2)[0]));
    }

    /// <summary>
    /// What a git directory holds of its own, by name, a write of which is a write of it: never its <c>worktrees</c> and its
    /// <c>modules</c>, which hold the git directories of others - a linked worktree's, a submodule's - each written by a
    /// launch over that tree alone.
    /// </summary>
    private static readonly HashSet<string> GitsOwn = new(StringComparer.OrdinalIgnoreCase)
    {
        "HEAD", "commondir", "config", "config.worktree", "hooks", "index", "info", "logs", "objects", "packed-refs", "refs", "reftable",
    };

    /// <summary>Whether <paramref name="directory"/>, or a place above it, is among <paramref name="written"/>, met before one that is sealed and not written itself (<paramref name="held"/>), going up.</summary>
    private static bool ByAPlaceAbove(string directory, HashSet<string> written, HashSet<string> held)
    {
        foreach (var place in Above(directory))
        {
            if (written.Contains(place))
            {
                return true;
            }

            if (held.Contains(place))
            {
                return false;
            }
        }

        return false;
    }

    private static HashSet<string> Set(IEnumerable<string> places) => new(places.Select(Path.TrimEndingDirectorySeparator), PathCase.Comparer);

    /// <summary><paramref name="place"/> and every directory above it, the nearest first.</summary>
    private static IEnumerable<string> Above(string place)
    {
        for (string? at = Path.TrimEndingDirectorySeparator(place); at is not null; at = Path.GetDirectoryName(at))
        {
            yield return at;
        }
    }

    /// <summary>Whether <paramref name="directory"/> is <paramref name="root"/> or below it, as the system compares names.</summary>
    private static bool Within(string root, string directory)
        => PathContainment.IsInsideOrSame(Path.TrimEndingDirectorySeparator(root), directory, PathCase.Compared);

    /// <summary>
    /// <paramref name="directory"/> whole, as the system names it - every link on the way followed, as each launch names the
    /// places its work writes and the git directories it seals: the one resolution a place is compared to those by
    /// (<see cref="GitDirectoryPins.WorkWrites"/>). As given where links on the way lead round to each other, where the
    /// system opens nothing either (<see cref="LinkCycleException"/>, raised only once every place the walk took still
    /// stands where it was judged); where it leads cannot be told otherwise it is raised,
    /// never answered as given, for each caller to weigh as the unsafe answer would not: written, and not sealed.
    /// </summary>
    /// <exception cref="UntoldPathException">
    /// Where it leads met a place the walk could not see past - a step this process may not pass, a link that cannot be
    /// followed here, a root not held: never
    /// compared as given, but raised, naming the place.
    /// </exception>
    /// <exception cref="IOException">
    /// Where it leads cannot be told otherwise: its text is no path the system takes, or a place on the way moved while it was
    /// judged.
    /// </exception>
    internal string Whole(string directory)
    {
        try
        {
            return Path.TrimEndingDirectorySeparator(fileSystem.ResolveLinks(directory));
        }
        catch (LinkCycleException)
        {
            return Path.TrimEndingDirectorySeparator(directory);
        }
    }
}

/// <summary>The file of every launching process's record (<see cref="GitWorkRecords"/>).</summary>
/// <param name="Records">One record for each process that launches work.</param>
public sealed record GitWorkRecordFile(IReadOnlyList<GitWorkRecord> Records);

/// <summary>One process's record of what its launches seal and what their work writes (<see cref="GitWorkRecords"/>).</summary>
/// <param name="Machine">The machine the process runs on.</param>
/// <param name="ProcessId">Its id.</param>
/// <param name="ProcessStamp">What tells it from a later process given its id; null where the system would not say.</param>
/// <param name="Sealed">The git directories its launches pin that their work writes no part of, each whole.</param>
/// <param name="Writes">
/// The places its launches' work writes, each whole; left out where one writes every place, as a launch without the isolation
/// does - those an isolated launch beside it writes then stand in what it pins (<see cref="GitWorkPin.Written"/>).
/// </param>
/// <param name="System">
/// The system it runs on (<see cref="IProcessIdentity.CurrentSystem"/>), which tells whether this system's process table can say it still runs
/// where Windows and its WSL - one name, two systems - both read the record; left out by a build before systems were
/// recorded, whose process is told by its machine's name.
/// </param>
public sealed record GitWorkRecord(
    string Machine,
    int ProcessId,
    string? ProcessStamp,
    IReadOnlyList<string> Sealed,
    IReadOnlyList<string>? Writes = null,
    string? System = null) : IRecordedProcess
{
    /// <summary>
    /// Whether each of its launches named the git directory its work writes below a place it writes, so a seal beside such a
    /// place holds; left out by a version that did not, whose every place above a git directory is taken for one that writes it.
    /// </summary>
    public bool NamesGit { get; init; }

    /// <summary>The trees its launches pin, as each pinned them (<see cref="GitWorkRecords.Pinned"/>); left out where none, as a record an earlier version wrote holds none.</summary>
    public IReadOnlyList<GitWorkPin>? Pins { get; init; }
}

/// <summary>One tree a launch pins, as its process's record names it (<see cref="GitWorkRecord.Pins"/>), and as <see cref="GitDirectoryPins.Pin"/> takes it.</summary>
/// <param name="Tree">The tree's root, absolute.</param>
/// <param name="GitDirectory">Its own git directory.</param>
/// <param name="CommonDirectory">The common directory it shares.</param>
/// <param name="WritesGit">Whether the launch's work writes the git directory that holds the tree's configuration.</param>
/// <param name="Hidden">The places the launch's isolation hides.</param>
/// <param name="Written">The places the launch's work writes, each whole; left out where every place is taken for one it writes.</param>
/// <param name="Mark">What tells a process inside the launch's isolation that the tree is its own launch's (<see cref="HeldTrees"/>): one for each tree a process pins, for its life; left out where none was given.</param>
public sealed record GitWorkPin(string Tree, string GitDirectory, string CommonDirectory, bool WritesGit, IReadOnlyList<IsolatedPath> Hidden, IReadOnlyList<string>? Written = null, string? Mark = null);
