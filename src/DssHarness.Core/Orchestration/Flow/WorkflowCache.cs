using System.Security.Cryptography;
using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One file of a cached workflow directory: its path in the repository, and the git hash of its content.</summary>
/// <param name="Path">The file's path in the repository, forward slashes.</param>
/// <param name="Blob">The git hash of the file's content - the name its content is cached under.</param>
/// <param name="Mode">The file's git mode, as the repository's tree says it: <c>100644</c>, or <c>100755</c> for one that runs.</param>
public sealed record WorkflowCacheFile(string Path, string Blob, string Mode);

/// <summary>
/// One directory of one repository, at one commit, in the workflow cache: every file under it with the git hash of
/// each, beside when it was fetched and when a run last used it. Which ref resolved to it, and when, is the cache's
/// record of resolutions (<see cref="WorkflowCacheResolution"/>), kept apart: one commit may be the resolution of many
/// refs, and one ref of many commits over time.
/// </summary>
/// <param name="Host">The repository's host.</param>
/// <param name="Owner">The repository's owner.</param>
/// <param name="Repo">The repository's name.</param>
/// <param name="Commit">The commit the directory was fetched at, 40 hex characters.</param>
/// <param name="Path">The directory's path in the repository, forward slashes.</param>
/// <param name="FetchedAt">When the directory was fetched.</param>
/// <param name="LastUsedAt">When a run last resolved a use to this entry.</param>
/// <param name="Files">Every file under the directory, with the git hash of each.</param>
public sealed record WorkflowCacheEntry(
    string Host,
    string Owner,
    string Repo,
    string Commit,
    string Path,
    DateTimeOffset FetchedAt,
    DateTimeOffset LastUsedAt,
    IReadOnlyList<WorkflowCacheFile> Files)
{
    /// <summary>The repository the entry's directory is in, as a line about it says it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Repository => $"{Host}/{Owner}/{Repo}";
}

/// <summary>
/// One resolution of a ref the cache recorded: the ref a use named, the commit the forge answered for it, whether the
/// ref was a branch, and when - the newest of each ref's, kept on every resolution that reached the forge, a cache hit
/// included, so an offline <c>last-resolved</c> stands at the commit the ref last resolved to and no other.
/// </summary>
/// <param name="Host">The repository's host.</param>
/// <param name="Owner">The repository's owner.</param>
/// <param name="Repo">The repository's name.</param>
/// <param name="Path">The workflow's directory in the repository.</param>
/// <param name="Ref">The ref the use named: a tag, or a branch where the pin allows one.</param>
/// <param name="Commit">The commit it resolved to.</param>
/// <param name="Branch">Whether the ref was a branch, which moves.</param>
/// <param name="ResolvedAt">When it resolved to it.</param>
public sealed record WorkflowCacheResolution(
    string Host,
    string Owner,
    string Repo,
    string Path,
    string Ref,
    string Commit,
    bool Branch,
    DateTimeOffset ResolvedAt);

/// <summary>
/// A file of the cache's own that does not read as it writes it, and why - said, and never taken for one that is not there
/// (<see cref="WorkflowCacheNotRemoved"/> for one a pruning could not remove).
/// </summary>
/// <param name="File">The file.</param>
/// <param name="Why">Why it could not be read.</param>
public sealed record WorkflowCacheUnread(string File, string Why);

/// <summary>
/// One entry as the cache's list says it: the entry, the bytes its blobs take, the blobs of it not there, those that could
/// not be looked at, and the refs whose newest resolution it is.
/// </summary>
/// <param name="Entry">The entry.</param>
/// <param name="Bytes">The bytes its blobs take on disk.</param>
/// <param name="Missing">How many of its files' blobs are not there.</param>
/// <param name="Unlooked">Each of its files' blobs that could not be looked at, and why: it may be there, so it is never counted among those that are not.</param>
/// <param name="Resolutions">The refs whose newest resolution is this entry's commit.</param>
public sealed record WorkflowCacheListed(WorkflowCacheEntry Entry, long Bytes, int Missing, IReadOnlyList<WorkflowCacheUnread> Unlooked, IReadOnlyList<WorkflowCacheResolution> Resolutions);

/// <summary>What the cache holds: every entry it could read, and every one of its files it could not.</summary>
/// <param name="Entries">Each entry, by repository and path.</param>
/// <param name="Unread">Each entry or resolution file that does not read as the cache writes it, and why.</param>
public sealed record WorkflowCacheListing(IReadOnlyList<WorkflowCacheListed> Entries, IReadOnlyList<WorkflowCacheUnread> Unread);

/// <summary>
/// A file a pruning was to remove and could not, and the file failure the disk raised for it: kept as it came, so the code
/// the pruning ends in is its one owner's (<see cref="WorkflowCachePruning.ExitCode"/>), never chosen here.
/// </summary>
/// <param name="File">The file.</param>
/// <param name="Met">What the removal raised: a file failure (<see cref="KnownCauses.FileFailure"/>).</param>
public sealed record WorkflowCacheNotRemoved(string File, Exception Met)
{
    /// <summary>Why it could not be removed: the failure's own words, said as a clause.</summary>
    public string Why => Met.Message.TrimEnd('.');
}

/// <summary>What a pruning removed, and what it could not.</summary>
/// <param name="Entries">How many entries it removed.</param>
/// <param name="Blobs">How many blobs it removed, that no entry left held.</param>
/// <param name="NotRemoved">Each file it was to remove and could not, with what the disk raised for it.</param>
/// <param name="Unread">
/// Each entry or resolution file that does not read as the cache writes it: while one is there, no blob is removed, for
/// which blobs it holds cannot be told.
/// </param>
/// <param name="Stopped">
/// What ended the pruning part way, once it had removed or met anything - a record or a listing the disk would not give, a
/// place on the cache's way the walk could not see past, the cache's lock that could not be opened - in its own code and
/// words: what it removed, could not and did not read before it still said; <see langword="null"/> where it went to its end.
/// </param>
public sealed record WorkflowCachePruning(
    int Entries,
    int Blobs,
    IReadOnlyList<WorkflowCacheNotRemoved> NotRemoved,
    IReadOnlyList<WorkflowCacheUnread> Unread,
    Exception? Stopped = null)
{
    /// <summary>Whether the pruning did all it was to: it went to its end, nothing it was to remove stayed, and nothing went unread.</summary>
    public bool Whole => Stopped is null && NotRemoved.Count == 0 && Unread.Count == 0;

    /// <summary>
    /// The code the pruning ends in: success where it is whole; where it stopped part way or a file could not be removed, the
    /// code of what stopped it and of what the disk raised for each, read together by their one owner (<see cref="KnownCauses.CodeOfWhatStopped(Exception)"/> over
    /// <see cref="KnownCauses.Together"/>) - in its own code: a file failure the harness met (<see cref="HarnessExit.FileFailed"/>),
    /// or the lock's, or a place on the cache's way refused naming it - never a code chosen here, and never the cache's own
    /// failure, whatever went unread beside it; and where only a file of the
    /// cache's own went unread, the cache's own failure (<see cref="WorkflowCache.FailedExit"/>). Work linear in what could
    /// not be removed: each read once.
    /// </summary>
    public int ExitCode
        => Whole ? HarnessExit.Success
            : Stopped is not null || NotRemoved.Count > 0
                ? KnownCauses.CodeOfWhatStopped(KnownCauses.Together([.. (Stopped is null ? [] : new Exception[] { Stopped }), .. NotRemoved.Select(file => file.Met)]))
            : WorkflowCache.FailedExit;
}

/// <summary>
/// The hash cache of remote workflows, in this user's own directory for this tool: a directory's files by the git
/// hash of each, kept as the bytes the forge gave and shared by whatever entries hold them; the entries themselves -
/// one for a host, a repository, a commit and a path - read strictly and held to the key they were looked up by; and
/// the newest resolution of each ref. Each blob is hashed again as it is read, so a blob changed on disk is refused and
/// fetched again, never silently run. A run keeps its own copy of the remote workflows it began with, in the same
/// shape under its own directory (<see cref="OrchestratorLayout.RemoteWorkflowsDirectory"/>), which no pruning reaches.
/// </summary>
/// <remarks>
/// One machine-wide lock orders what a pruning decides against what a fetch and a use record, and it is held for one
/// record, or one batch of a pruning's removals, at a time - never across a fetch's blobs or a whole pruning, so another
/// process waits for it a moment, and a wait that lasts is told every five minutes while its holder lives. A blob is named
/// by its content, so it is written outside the lock, before its entry; the entry is written under the lock only once
/// every blob it names is there, written again where a pruning took it meanwhile - so a pruning, which reads under the
/// lock which blobs the entries hold before it removes one, never takes a blob an entry holds. A use is recorded under
/// the lock with the look that its entry is still there (<see cref="Hold"/>), so an entry a pruning removed as it was
/// read is fetched again, never answered as held.
/// </remarks>
public sealed class WorkflowCache
{
    /// <summary>The name of the cache's directory under this user's own directory for this tool.</summary>
    public const string DirectoryName = "workflow-cache";

    /// <summary>
    /// The code every failure of the cache's own ends with (<see cref="Unworked"/>): its directory that cannot be named, a
    /// record of its own that does not hold what it writes there. Incomplete - nothing a
    /// command was asked about failed, and running it again once the cache can be worked on finishes it - and never a
    /// refusal or a configuration's code, which a resolution of a remote use takes for the source's own
    /// (<see cref="WorkflowResolution.Fetch"/>): a cache that could not be worked on is never said as a problem of the
    /// definition's. A file of it the disk would not give or write is no failure of the cache's own: a file failure the
    /// harness met (<see cref="HarnessExit.FileFailed"/>), as it is wherever it is met. Nor is its lock (<see cref="Locked"/>):
    /// one another process holds is waited for while that process lives, and one that could not be opened ends in the code
    /// its opening gives.
    /// </summary>
    public const int FailedExit = HarnessExit.Incomplete;

    /// <summary>
    /// The cache's own failure, saying <paramref name="message"/>, in its own code (<see cref="FailedExit"/>) and marked as
    /// its own (<see cref="HarnessException.CachesOwn"/>): the one maker of it, so a resolution that reads the cache past
    /// asks the mark, never the code.
    /// </summary>
    /// <param name="message">What failed, and what it leaves.</param>
    /// <param name="inner">What was met, where something was.</param>
    internal static HarnessException Unworked(string message, Exception? inner = null) => new(FailedExit, message, inner) { CachesOwn = true };

    /// <summary>
    /// The fewest blobs a pruning looks at under one holding of the lock, the entries read again before each batch - a
    /// floor, never a bound: a holding looks at as many blobs as it read records, the entries and the files they name
    /// together, and at least these, so the readings of the entries cost no more than the blobs looked at, and what the lock
    /// is taken for is a moment's work where the cache holds little. Every blob is looked at, however many.
    /// </summary>
    public const int BlobsPerHold = 256;

    /// <summary>The git modes a cached file may have: a plain file, and one that runs.</summary>
    public static IReadOnlyList<string> FileModes { get; } = ["100644", "100755"];

    /// <summary>UTF-8 that refuses what is not UTF-8, rather than read it as something else.</summary>
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly IFileSystem _fileSystem;
    private readonly Lazy<string> _root;

    /// <summary>The cache under the directory <paramref name="root"/> names, asked the first time the cache is used.</summary>
    /// <param name="fileSystem">Reads and writes the cache.</param>
    /// <param name="root">
    /// Names the cache's own directory - <c>workflow-cache</c> under this user's directory for this tool
    /// (<see cref="DefaultDirectory"/>) - asked at first use, so a process with no home of its own still runs every
    /// workflow that names nothing remote; it raises <see cref="DirectoryNotFoundException"/> where no directory can be named.
    /// </param>
    public WorkflowCache(IFileSystem fileSystem, Func<string> root)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(root);

        _fileSystem = fileSystem;
        _root = new Lazy<string>(() => Named(root), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>The cache under <paramref name="root"/>.</summary>
    /// <param name="fileSystem">Reads and writes the cache.</param>
    /// <param name="root">The cache's own directory.</param>
    public WorkflowCache(IFileSystem fileSystem, string root)
        : this(fileSystem, () => root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
    }

    /// <summary>
    /// The cache's own directory, where every entry, blob and resolution of it lands - named the first time it is asked.
    /// </summary>
    /// <exception cref="HarnessException">No directory of this user's own could be named (<see cref="FailedExit"/>).</exception>
    public string Directory => _root.Value;

    /// <summary>
    /// The cache's own directory, as a command that resolved a remote use names it on every exit; null where no directory
    /// of this user's own can be named - which the failure that stopped the command says.
    /// </summary>
    public string? DirectoryIfNamed
    {
        get
        {
            try
            {
                return Directory;
            }
            catch (HarnessException caught) when (KnownCauses.Answerable(caught))
            {
                return null;
            }
        }
    }

    /// <summary>The cache's directory for this user: <c>workflow-cache</c> under this user's own directory for this tool.</summary>
    /// <exception cref="DirectoryNotFoundException">No directory of this user's own could be named.</exception>
    public static string DefaultDirectory() => UserState.File(DirectoryName);

    /// <summary>
    /// The copy a run keeps of the remote workflows it began with, in the cache's own shape under the run's directory
    /// (<see cref="OrchestratorLayout.RemoteWorkflowsDirectory"/>): kept by <see cref="Keep(WorkflowCacheEntry, IReadOnlyDictionary{string, byte[]})"/> from what the check that let
    /// a session begin read and hashed, read by the run's steps as they run, and reached by no pruning.
    /// </summary>
    /// <param name="fileSystem">Reads and writes the copy.</param>
    /// <param name="run">The run.</param>
    public static WorkflowCache OfRun(IFileSystem fileSystem, OrchestratorLayout run)
    {
        ArgumentNullException.ThrowIfNull(run);

        return new WorkflowCache(fileSystem, run.RemoteWorkflowsDirectory);
    }

    /// <summary>The cache's directory for this user, or null where no directory of this user's own can be named.</summary>
    public static string? DefaultDirectoryIfNamed()
    {
        try
        {
            return DefaultDirectory();
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// The entry for <paramref name="host"/>/<paramref name="owner"/>/<paramref name="repo"/> at
    /// <paramref name="commit"/>, for the directory <paramref name="path"/>, where the cache holds one; null where it holds
    /// none.
    /// </summary>
    /// <exception cref="HarnessException">
    /// The entry is there and does not read as an entry, or is not the entry of the key it is filed under
    /// (<see cref="FailedExit"/>); or the disk would not give it (<see cref="HarnessExit.FileFailed"/>) - never taken for
    /// one that is not there.
    /// </exception>
    public WorkflowCacheEntry? Find(string host, string owner, string repo, string commit, string path)
        => Held(EntryFile(host, owner, repo, commit, path), host, owner, repo, commit, path);

    /// <summary>
    /// The entry that holds a remote workflow by its name - <c>remote/&lt;host&gt;/&lt;owner&gt;/&lt;repo&gt;/&lt;commit&gt;/&lt;dir&gt;</c>:
    /// the entry of its own directory, else of the nearest directory above it at the same commit, which holds every
    /// file under it (<see cref="WorkflowRemote.HeldUnder"/>) - the place a workflow a relative use inside a remote one
    /// names is read in. Null where the name is no remote workflow's, or the cache holds none.
    /// </summary>
    /// <param name="workflow">A remote workflow's name, as the run resolved it.</param>
    /// <exception cref="HarnessException">The entry is there and could not be read (<see cref="Find"/>).</exception>
    public WorkflowCacheEntry? FindNamed(string workflow)
    {
        foreach (var (host, owner, repo, commit, directory) in WorkflowRemote.HeldUnder(workflow))
        {
            if (Find(host, owner, repo, commit, directory) is { } entry)
            {
                return entry;
            }
        }

        return null;
    }

    /// <summary>
    /// The newest resolution the cache recorded of <paramref name="ref"/> for the directory <paramref name="path"/> of
    /// the repository, where it recorded one; null where it recorded none. What an offline <c>last-resolved</c> stands
    /// at, and what a command run under an agent, which never reaches the forge, resolves a ref by.
    /// </summary>
    /// <param name="host">The repository's host.</param>
    /// <param name="owner">The repository's owner.</param>
    /// <param name="repo">The repository's name.</param>
    /// <param name="path">The directory's path in the repository.</param>
    /// <param name="ref">The ref.</param>
    /// <exception cref="HarnessException">
    /// The record is there and does not read as one, or is not the record of the key it is filed under (<see cref="FailedExit"/>);
    /// or the disk would not give it (<see cref="HarnessExit.FileFailed"/>).
    /// </exception>
    public WorkflowCacheResolution? LastResolved(string host, string owner, string repo, string path, string @ref)
    {
        var file = ResolutionFile(host, owner, repo, path, @ref);
        var resolution = Read<WorkflowCacheResolution>(file, "resolution");

        if (resolution is null)
        {
            return null;
        }

        return resolution.Host.Equals(host, StringComparison.OrdinalIgnoreCase)
            && resolution.Owner == owner && resolution.Repo == repo && resolution.Path == path && resolution.Ref == @ref
            && WorkflowRemoteSource.IsCommit(resolution.Commit)
                ? resolution
                : throw Unworked($"the workflow cache's resolution '{file}' is not the record of '{host}/{owner}/{repo}/{path}@{@ref}' it is filed under; it was not read");
    }

    /// <summary>
    /// Writes an entry and every file of it, each private to this user, and the resolution that led to it, where one did:
    /// the blobs first, outside the cache's lock - each is named by its content, so two processes that write one write the
    /// same bytes - then, under the lock, every blob the entry names written again where a pruning took it meanwhile, and
    /// the entry and its resolution, so no entry is ever recorded over a blob that is not there.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="contents">Each file's bytes, by its path as the entry names it.</param>
    /// <param name="resolution">The resolution of a ref that led to the entry; null where a commit was named.</param>
    /// <exception cref="HarnessException">
    /// Something of it could not be written (<see cref="HarnessExit.FileFailed"/>), or the cache's lock could not be opened, in the code its opening gives (<see cref="DssHarness.Core.Platform.MachineWideMutex.Open(string, string)"/>): nothing of
    /// the fetch is used.
    /// </exception>
    public void Write(WorkflowCacheEntry entry, IReadOnlyDictionary<string, byte[]> contents, WorkflowCacheResolution? resolution)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(contents);

        var blobs = entry.Files.DistinctBy(file => file.Blob, StringComparer.Ordinal).ToList();

        foreach (var file in blobs)
        {
            WriteBlob(file.Blob, contents[file.Path]);
        }

        Locked(() =>
        {
            foreach (var file in blobs.Where(file => !BlobThere(file.Blob)))
            {
                WriteBlob(file.Blob, contents[file.Path]);
            }

            WriteRecord(EntryFile(entry.Host, entry.Owner, entry.Repo, entry.Commit, entry.Path), entry, "Nothing of the fetch was cached.");

            if (resolution is not null)
            {
                WriteRecord(ResolutionFile(resolution.Host, resolution.Owner, resolution.Repo, resolution.Path, resolution.Ref), resolution, "The fetch was cached, and its resolution was not recorded.");
            }

            return true;
        });
    }

    /// <summary>
    /// Keeps <paramref name="entry"/> and every file of it whole in this cache - as a run keeps, under its own directory,
    /// the remote workflows it began with: an entry it holds already, every blob of it there and hashing to what it names,
    /// stays as it is, and one it does not is written (<see cref="Write"/>). What a run keeps is what it reads as it runs,
    /// and no pruning of the user's cache reaches it.
    /// </summary>
    /// <param name="entry">The entry, as a resolution read it.</param>
    /// <param name="contents">Each file's bytes, by its path as the entry names it, as the resolution read and hashed them.</param>
    /// <exception cref="HarnessException">Something of it could not be written (<see cref="HarnessExit.FileFailed"/>), or the cache's lock could not be opened, in the code its opening gives (<see cref="DssHarness.Core.Platform.MachineWideMutex.Open(string, string)"/>).</exception>
    public void Keep(WorkflowCacheEntry entry, IReadOnlyDictionary<string, byte[]> contents)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(contents);

        WorkflowCacheEntry? held;

        try
        {
            held = Find(entry.Host, entry.Owner, entry.Repo, entry.Commit, entry.Path);
        }
        catch (HarnessException caught) when (KnownCauses.Answerable(caught))
        {
            // A record that does not read, or that could not be read at all, is written over by the whole entry: whatever it
            // held, the entry kept is the one resolved now, and a disk that still refuses fails the write, which says why.
            held = null;
        }

        if (held is not null && held.Files.SequenceEqual(entry.Files) && held.Files.All(file => Blob(held, file).Bytes is not null))
        {
            return;
        }

        Write(entry, contents, resolution: null);
    }

    /// <summary>
    /// Keeps every remote workflow <paramref name="resolutions"/> resolved whole in this cache (<see cref="Keep(WorkflowCacheEntry, IReadOnlyDictionary{string, byte[]})"/>), as the
    /// resolution read and hashed each - what a run's own copy is filled with at each session's start, from the check that
    /// let the session begin.
    /// </summary>
    /// <param name="resolutions">The remote workflows a check resolved.</param>
    /// <exception cref="HarnessException">Something of them could not be written (<see cref="HarnessExit.FileFailed"/>), or the cache's lock could not be opened, in the code its opening gives (<see cref="DssHarness.Core.Platform.MachineWideMutex.Open(string, string)"/>).</exception>
    public void Keep(IEnumerable<WorkflowRemoteResolution> resolutions)
    {
        ArgumentNullException.ThrowIfNull(resolutions);

        foreach (var resolution in resolutions)
        {
            Keep(resolution.Entry, resolution.Files);
        }
    }

    /// <summary>
    /// Records that a run used <paramref name="entry"/> now, and the resolution that led to it where one did, in one step
    /// under the cache's lock with the look that the entry is still there: the entry as it reads now, its use dated, for
    /// the pruning that removes what no run used for its days - or null, nothing written, where a pruning removed it
    /// since it was read, and the resolution then fetches it again rather than answer for an entry the cache no longer
    /// holds.
    /// </summary>
    /// <param name="entry">The entry a run resolved a use to.</param>
    /// <param name="resolution">The resolution of a ref that led to it; null where a commit was named.</param>
    /// <param name="now">Now.</param>
    /// <exception cref="HarnessException">
    /// It could not be read or written (<see cref="HarnessExit.FileFailed"/>), does not read as the cache writes it
    /// (<see cref="FailedExit"/>), or the cache's lock could not be opened, in the code its opening gives (<see cref="DssHarness.Core.Platform.MachineWideMutex.Open(string, string)"/>): what was read stands, and only the use's date and the
    /// resolution were not kept.
    /// </exception>
    public WorkflowCacheEntry? Hold(WorkflowCacheEntry entry, WorkflowCacheResolution? resolution, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return Locked(() =>
        {
            var file = EntryFile(entry.Host, entry.Owner, entry.Repo, entry.Commit, entry.Path);

            if (Held(file, entry.Host, entry.Owner, entry.Repo, entry.Commit, entry.Path) is not { } held)
            {
                return null;
            }

            var used = held with { LastUsedAt = now };

            WriteRecord(file, used, "What was read stands; a pruning may count the entry unused.");

            if (resolution is not null)
            {
                WriteRecord(ResolutionFile(resolution.Host, resolution.Owner, resolution.Repo, resolution.Path, resolution.Ref), resolution, "What was read stands; an offline last-resolved does not stand at this resolution.");
            }

            return used;
        });
    }

    /// <summary>
    /// Every entry the cache holds, for <c>workflow-cache list</c>, each with the resolutions that name it - grouped once by
    /// the entry each names (<see cref="ByEntry"/>), so a listing is linear in the entries and the resolutions - and every
    /// file of its own that does not read as it writes it, the cache's own failure, said.
    /// </summary>
    /// <exception cref="HarnessException">
    /// No directory of this user's own could be named (<see cref="FailedExit"/>); or the disk would not give a record of
    /// it (<see cref="HarnessExit.FileFailed"/>), a file failure the harness met - never said as one that does not read.
    /// </exception>
    public WorkflowCacheListing List()
    {
        var unread = new List<WorkflowCacheUnread>();
        var resolutions = ByEntry(Records<WorkflowCacheResolution>("resolutions", "resolution", unread));
        var entries = new List<WorkflowCacheListed>();

        foreach (var (file, entry) in Records<WorkflowCacheEntry>("entries", "entry", unread))
        {
            var problem = EntryProblem(entry, entry.Host, entry.Owner, entry.Repo, entry.Commit, entry.Path)
                ?? (System.IO.Path.GetFileName(file) == System.IO.Path.GetFileName(EntryFile(entry.Host, entry.Owner, entry.Repo, entry.Commit, entry.Path))
                    ? null
                    : "it is filed under a name that is not its own");

            if (problem is not null)
            {
                unread.Add(new WorkflowCacheUnread(file, problem));
                continue;
            }

            var (bytes, missing, unlooked) = Measured(entry);
            var newest = ResolutionsOf(resolutions, entry)
                .Select(record => record.Value)
                .OrderBy(resolution => resolution.Ref, StringComparer.Ordinal)
                .ToList();

            entries.Add(new WorkflowCacheListed(entry, bytes, missing, unlooked, newest));
        }

        return new WorkflowCacheListing(
            [.. entries.OrderBy(listed => listed.Entry.Repository, StringComparer.Ordinal).ThenBy(listed => listed.Entry.Path, StringComparer.Ordinal).ThenBy(listed => listed.Entry.Commit, StringComparer.Ordinal)],
            [.. unread.OrderBy(file => file.File, StringComparer.Ordinal)]);
    }

    /// <summary>
    /// Removes the entries no run used and none fetched for <paramref name="unusedDays"/> days, the resolutions that named
    /// them, and the blobs no entry left holds - every blob an entry the cache keeps holds kept, and no blob removed at all
    /// where an entry could not be read, for which blobs that one holds cannot be told. Answers what it removed, what it
    /// could not and what of its own does not read as it writes it, for <c>workflow-cache prune</c>.
    /// </summary>
    /// <remarks>
    /// The lock is taken for one entry at a time, the entry read again under it so a use recorded since the listing keeps
    /// it, and for one batch of blobs at a time, what every entry holds read again under it before any blob of the batch
    /// goes - so a fetch is never held off for longer than one of them, and an entry a fetch records between two batches
    /// keeps its blobs. Linear in what the cache holds: the resolutions are grouped once by the entry they name, so each
    /// stale entry reads only its own; and a batch looks at as many blobs as the records read before it - the entries and
    /// the files they name - and at least <see cref="BlobsPerHold"/>, so every reading of the entries together costs no more
    /// than the entries, the files they name and the blobs.
    /// </remarks>
    /// <param name="unusedDays">
    /// The days an entry may go unused before it is pruned: 0 or more, any number - days reaching back past the clock's
    /// start put the cut-off there, before which no entry's date is.
    /// </param>
    /// <param name="asOf">Now, as the caller knows it.</param>
    /// <exception cref="HarnessException">
    /// No directory of this user's own could be named (<see cref="FailedExit"/>); or, before the pruning removed or met
    /// anything, the cache's lock could not be opened, in the code its opening gives (<see cref="DssHarness.Core.Platform.MachineWideMutex.Open(string, string)"/>), or the disk would not give a
    /// record of it (<see cref="HarnessExit.FileFailed"/>), a file failure the harness met - never said as one that does not
    /// read. Met once it had removed or met anything, either is answered as what stopped it
    /// (<see cref="WorkflowCachePruning.Stopped"/>), beside what it did, as is a listing the disk would not give.
    /// </exception>
    /// <exception cref="IOException">Before the pruning removed or met anything, a listing of the cache the disk would not give.</exception>
    /// <exception cref="UnauthorizedAccessException">Before the pruning removed or met anything, a listing of the cache this user may not read.</exception>
    /// <exception cref="UntoldPathException">Before the pruning removed or met anything, a place on the cache's way the walk could not see past.</exception>
    public WorkflowCachePruning Prune(int unusedDays, DateTimeOffset asOf)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(unusedDays);

        var cutoff = Cutoff(unusedDays, asOf);
        bool Stale(WorkflowCacheEntry entry) => entry.LastUsedAt < cutoff && entry.FetchedAt < cutoff;

        var unread = new List<WorkflowCacheUnread>();
        var notRemoved = new List<WorkflowCacheNotRemoved>();
        var entries = 0;
        var blobs = 0;

        try
        {
            Pruned();
        }
        catch (Exception met) when ((KnownCauses.Answerable(met) || KnownCauses.FileFailureOrUntoldPlace(met)) && entries + blobs + notRemoved.Count + unread.Count > 0)
        {
            // Stopped once it removed or met anything - a refusal of the tool's, a listing or a record the disk would not
            // give, a place it could not see past: what it did is said beside what stopped it, never lost with it.
            return new WorkflowCachePruning(entries, blobs, notRemoved, unread, met);
        }

        return new WorkflowCachePruning(entries, blobs, notRemoved, unread);

        void Pruned()
        {
            // The resolutions are listed once, grouped by the entry each names; each is read again under the lock before it goes.
            var resolutions = ByEntry(Records<WorkflowCacheResolution>("resolutions", "resolution", unread));

            foreach (var (file, listed) in Records<WorkflowCacheEntry>("entries", "entry", unread))
            {
                if (EntryProblem(listed, listed.Host, listed.Owner, listed.Repo, listed.Commit, listed.Path) is { } problem)
                {
                    unread.Add(new WorkflowCacheUnread(file, problem));
                    continue;
                }

                if (!Stale(listed))
                {
                    continue;
                }

                Locked(() =>
                {
                    // Decided again on the entry as it reads now: one used, or fetched again, since it was listed is kept,
                    // and one already gone is nothing to remove. One that no longer reads as the cache writes it is said, and
                    // may hold any blob; one the disk would not give is raised, as it was as it was listed.
                    WorkflowCacheEntry? entry;

                    try
                    {
                        entry = Read<WorkflowCacheEntry>(file, "entry");
                    }
                    catch (HarnessException again) when (KnownCauses.Answerable(again) && again.CachesOwn)
                    {
                        unread.Add(new WorkflowCacheUnread(file, again.Message));
                        return false;
                    }

                    if (entry is null || !Stale(entry))
                    {
                        return false;
                    }

                    try
                    {
                        _fileSystem.DeleteFile(file);
                        entries++;
                    }
                    catch (Exception exception) when (KnownCauses.FileFailure(exception))
                    {
                        // An entry that cannot be removed is said, and the blobs it holds stay with it.
                        notRemoved.Add(new WorkflowCacheNotRemoved(file, exception));
                        return false;
                    }

                    foreach (var (named, _) in ResolutionsOf(resolutions, entry))
                    {
                        // A resolution recorded again since the listing names the commit it names now, and stays where that
                        // is another entry's; one that no longer reads as the cache writes it is said and stays.
                        WorkflowCacheResolution? resolution;

                        try
                        {
                            resolution = Read<WorkflowCacheResolution>(named, "resolution");
                        }
                        catch (HarnessException again) when (KnownCauses.Answerable(again) && again.CachesOwn)
                        {
                            unread.Add(new WorkflowCacheUnread(named, again.Message));
                            continue;
                        }

                        if (resolution is null || !Names(resolution, entry))
                        {
                            continue;
                        }

                        try
                        {
                            _fileSystem.DeleteFile(named);
                        }
                        catch (Exception exception) when (KnownCauses.FileFailure(exception))
                        {
                            notRemoved.Add(new WorkflowCacheNotRemoved(named, exception));
                        }
                    }

                    return true;
                });
            }

            var blobsDirectory = System.IO.Path.Combine(Directory, "blobs");

            // An entry that could not be read may hold any blob: none is removed while one is there.
            if (unread.Count == 0 && There(blobsDirectory))
            {
                // Only a blob of the cache's own naming is ever removed, and only one no entry holds as the batch goes.
                var listed = _fileSystem.EnumerateFiles(blobsDirectory, recursive: true).Where(blob => BlobOf(blob) is not null).ToList();

                for (var next = 0; next < listed.Count;)
                {
                    var blind = Locked(() =>
                    {
                        var unheld = new List<WorkflowCacheUnread>();
                        var kept = new HashSet<string>(StringComparer.Ordinal);
                        var held = Records<WorkflowCacheEntry>("entries", "entry", unheld);
                        var read = held.Count;

                        foreach (var (file, entry) in held)
                        {
                            if (EntryProblem(entry, entry.Host, entry.Owner, entry.Repo, entry.Commit, entry.Path) is { } problem)
                            {
                                unheld.Add(new WorkflowCacheUnread(file, problem));
                                continue;
                            }

                            kept.UnionWith(entry.Files.Select(cached => cached.Blob));
                            read += entry.Files.Count;
                        }

                        // Nothing was said before the sweep, which begins only where nothing is unread and ends at the first
                        // holding that meets one: each said once.
                        if (unheld.Count > 0)
                        {
                            unread.AddRange(unheld);
                            return true;
                        }

                        // As many blobs as the records just read - the entries and the files they name - and at least the floor:
                        // the readings cost no more than the blobs, however many files an entry names.
                        var end = Math.Min(listed.Count, next + Math.Max(read, BlobsPerHold));

                        for (; next < end; next++)
                        {
                            var blob = listed[next];

                            if (kept.Contains(BlobOf(blob)!))
                            {
                                continue;
                            }

                            try
                            {
                                _fileSystem.DeleteFile(blob);
                                blobs++;
                            }
                            catch (Exception exception) when (KnownCauses.FileFailure(exception))
                            {
                                notRemoved.Add(new WorkflowCacheNotRemoved(blob, exception));
                            }
                        }

                        return false;
                    });

                    if (blind)
                    {
                        break;
                    }
                }
            }
        }

        static bool Names(WorkflowCacheResolution resolution, WorkflowCacheEntry entry)
            => NameOf(resolution.Host, resolution.Owner, resolution.Repo, resolution.Commit, resolution.Path)
                == NameOf(entry.Host, entry.Owner, entry.Repo, entry.Commit, entry.Path);
    }

    /// <summary>
    /// <paramref name="resolutions"/> grouped once by the entry each names (<see cref="NameOf"/>), for each entry to be
    /// handed its own (<see cref="ResolutionsOf"/>): the one owner of which resolutions are an entry's, a listing's
    /// (<see cref="List"/>) and a pruning's (<see cref="Prune"/>) alike, so the work of matching them is linear in the entries and the resolutions - each resolution gone through once to group it and once
    /// as its entry's - never each entry matched against every resolution. Each counted as a step (<see cref="Work.Each"/>),
    /// for the rows that hold the work linear.
    /// </summary>
    /// <param name="resolutions">The resolutions, each with its file.</param>
    private static ILookup<(string Host, string Owner, string Repo, string Commit, string Path), (string File, WorkflowCacheResolution Value)> ByEntry(
        IEnumerable<(string File, WorkflowCacheResolution Value)> resolutions)
        => Work.Each(resolutions).ToLookup(record => NameOf(record.Value.Host, record.Value.Owner, record.Value.Repo, record.Value.Commit, record.Value.Path));

    /// <summary>
    /// The resolutions <paramref name="byEntry"/> holds that name <paramref name="entry"/>, each counted as a step
    /// (<see cref="Work.Each"/>) as it is handed on: the entry's own group alone (<see cref="ByEntry"/>).
    /// </summary>
    /// <param name="byEntry">The resolutions, grouped by the entry each names.</param>
    /// <param name="entry">The entry.</param>
    private static IEnumerable<(string File, WorkflowCacheResolution Value)> ResolutionsOf(
        ILookup<(string Host, string Owner, string Repo, string Commit, string Path), (string File, WorkflowCacheResolution Value)> byEntry,
        WorkflowCacheEntry entry)
        => Work.Each(byEntry[NameOf(entry.Host, entry.Owner, entry.Repo, entry.Commit, entry.Path)]);

    /// <summary>
    /// The entry a host, a repository, a commit and a path name - the host in any case, as a forge's name is, the rest as
    /// written: the one rule of which entry a resolution names, as the key the resolutions are grouped by (<see cref="ByEntry"/>).
    /// </summary>
    private static (string Host, string Owner, string Repo, string Commit, string Path) NameOf(string host, string owner, string repo, string commit, string path)
        => (host.ToUpperInvariant(), owner, repo, commit, path);

    /// <summary>
    /// The moment <paramref name="unusedDays"/> days before <paramref name="asOf"/>, clamped at the clock's start: days of
    /// any number name a cut-off, and those reaching back past the first moment the clock keeps put it there.
    /// </summary>
    /// <param name="unusedDays">The days, 0 or more.</param>
    /// <param name="asOf">Now, as the caller knows it.</param>
    internal static DateTimeOffset Cutoff(int unusedDays, DateTimeOffset asOf)
        => unusedDays >= (asOf - DateTimeOffset.MinValue).TotalDays ? DateTimeOffset.MinValue : asOf - TimeSpan.FromDays(unusedDays);

    /// <summary>
    /// The bytes of one file of <paramref name="entry"/>, its blob hashed again as it is read; null where the entry
    /// names no such file.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="path">The file's path in the repository, as the entry names it.</param>
    /// <exception cref="HarnessException">
    /// The blob is not there, or does not hash to what the entry says (<see cref="HarnessExit.ConfigInvalid"/>) - a blob
    /// gone or changed on disk, which leaves the entry not whole: a resolution fetches it again and a run refuses on it; or
    /// it is there and the disk would not give it (<see cref="HarnessExit.FileFailed"/>) - a file failure the harness met,
    /// never taken for one that is not there (<see cref="Blob"/>).
    /// </exception>
    public byte[]? ReadBytes(WorkflowCacheEntry entry, string path)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (entry.Files.FirstOrDefault(file => file.Path == path) is not { } cached)
        {
            return null;
        }

        var (bytes, notWhole) = Blob(entry, cached);

        return bytes ?? throw new HarnessException(HarnessExit.ConfigInvalid, notWhole!);
    }

    /// <summary>
    /// The bytes of one file an entry names, its blob hashed again as it is read; or, where the blob is not there or does
    /// not hash to what the entry says - gone or changed on disk, which leaves the entry not whole - why, and no bytes. The
    /// one reading of a blob, so the entry's reader, which fetches an entry that is not whole again, and the keeping of a
    /// run's copy, which writes it again, answer a blob alike.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="cached">The file, as the entry names it.</param>
    /// <exception cref="HarnessException">
    /// The blob is there and the disk would not give it (<see cref="HarnessExit.FileFailed"/>): a file failure the harness
    /// met, never taken for one that is not there, nor for an entry that is not whole.
    /// </exception>
    internal (byte[]? Bytes, string? NotWhole) Blob(WorkflowCacheEntry entry, WorkflowCacheFile cached)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(cached);

        var blob = BlobFile(cached.Blob);
        var what = $"the workflow cache's '{blob}', the file '{cached.Path}' of the entry for '{entry.Repository}' at '{entry.Commit}',";
        byte[] bytes;

        try
        {
            bytes = _fileSystem.ReadAllBytes(blob);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return (null, $"{what} is not there; a resolution of it fetches it again");
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            throw KnownCauses.UnplacedInOtherWords(exception, why => $"{what} could not be read: {why.TrimEnd('.')}; it is not taken for one that is not there");
        }

        return BlobSha(bytes) == cached.Blob
            ? (bytes, null)
            : (null, $"{what} does not hash to '{cached.Blob}' as the entry says: it was changed on disk, and is not read; a resolution of it fetches it again");
    }

    /// <summary>
    /// The text of one file of <paramref name="entry"/>: its bytes (<see cref="ReadBytes"/>) read as UTF-8, a byte order
    /// mark at its start dropped as a repository's own file read is; null where the entry names no such file.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="path">The file's path in the repository, as the entry names it.</param>
    /// <exception cref="HarnessException">
    /// The blob is not there or does not hash to what the entry says, or is not UTF-8 text (<see cref="HarnessExit.ConfigInvalid"/>);
    /// or the disk would not give it (<see cref="HarnessExit.FileFailed"/>) - <see cref="ReadBytes"/>.
    /// </exception>
    public string? ReadText(WorkflowCacheEntry entry, string path)
        => ReadBytes(entry, path) is { } bytes ? Text(bytes, $"'{path}' of the workflow '{entry.Repository}' at '{entry.Commit}'") : null;

    /// <summary>
    /// <paramref name="bytes"/> as text: UTF-8, a byte order mark at their start dropped as a repository's own file read
    /// is - so a file the forge gave with one reads as the same file read locally does.
    /// </summary>
    /// <param name="bytes">A file's bytes.</param>
    /// <param name="what">The file, as a refusal names it.</param>
    /// <exception cref="HarnessException">The bytes are not UTF-8 (<see cref="HarnessExit.ConfigInvalid"/>).</exception>
    public static string Text(byte[] bytes, string what)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        var start = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;

        try
        {
            return StrictUtf8.GetString(bytes, start, bytes.Length - start);
        }
        catch (DecoderFallbackException)
        {
            throw new HarnessException(HarnessExit.ConfigInvalid, $"{what} is not UTF-8 text, and a workflow reads its files as text");
        }
    }

    /// <summary>The git hash of a blob's content: SHA-1 of <c>blob &lt;bytes&gt;\0</c> and the bytes, hex, lower case.</summary>
    /// <param name="content">The file's bytes, as they are.</param>
    public static string BlobSha(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);

        var header = Encoding.ASCII.GetBytes($"blob {content.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)}\0");

        return Convert.ToHexStringLower(SHA1.HashData([.. header, .. content]));
    }

    /// <summary>The git hash of a text's UTF-8 bytes, with no byte order mark (<see cref="BlobSha(byte[])"/>).</summary>
    /// <param name="content">The file's content.</param>
    public static string BlobSha(string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        return BlobSha(Encoding.UTF8.GetBytes(content));
    }

    /// <summary>
    /// Every problem with the paths of one fetched directory's tree, each relative to the directory: a path rooted on
    /// any platform; a part empty, <c>.</c> or <c>..</c>; a part holding <c>\</c>, <c>:</c>, NUL or another control
    /// character - which a git tree may hold, and which a file system reads as a way out of the directory; and two paths
    /// one file system that folds case reads as one. Empty where every path is one the cache and an export write inside
    /// the directory and nowhere else.
    /// </summary>
    /// <param name="paths">The paths of the directory's every file and directory, relative to it, forward slashes.</param>
    public static IReadOnlyList<string> TreePathProblems(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var problems = new List<string>();

        foreach (var path in paths)
        {
            if (PlatformPaths.IsRootedOnAnyPlatform(path))
            {
                problems.Add($"'{path}' is rooted");
            }
            else if (path.Split('/').FirstOrDefault(part => part.Length == 0 || part is "." or "..") is { } part)
            {
                problems.Add($"'{path}' has a part that is '{part}'");
            }
            else if (Held(path) is { } held)
            {
                problems.Add($"'{path}' holds {held}, which no path of a workflow's may");
            }
        }

        foreach (var same in paths.GroupBy(path => path, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
        {
            problems.Add($"'{string.Join("' and '", same.Order(StringComparer.Ordinal))}' are one path where case is folded");
        }

        return problems;

        static string? Held(string path)
        {
            foreach (var character in path)
            {
                if (character is '\\' or ':')
                {
                    return $"'{character}'";
                }

                if (char.IsControl(character))
                {
                    return character == '\0' ? "NUL" : $"the control character U+{((int)character).ToString("X4", System.Globalization.CultureInfo.InvariantCulture)}";
                }
            }

            return null;
        }
    }

    /// <summary>The blob file's path: <c>blobs/&lt;first two hex&gt;/&lt;remaining 38 hex&gt;</c>, by the git hash of its content.</summary>
    /// <param name="blob">The git hash, 40 hex characters.</param>
    internal string BlobFile(string blob)
        => System.IO.Path.Combine(Directory, "blobs", blob[..2], blob[2..]);

    /// <summary>
    /// The git hash a file of the cache's blobs is named by - <see cref="BlobFile"/>'s inverse - or null where the file
    /// is no blob of the cache's naming: anything else under <c>blobs/</c> is never taken for one.
    /// </summary>
    /// <param name="file">A file under <c>blobs/</c>.</param>
    internal static string? BlobOf(string file)
    {
        ArgumentNullException.ThrowIfNull(file);

        var rest = System.IO.Path.GetFileName(file);
        var first = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(file) ?? string.Empty);
        var hash = first + rest;

        return first.Length == 2 && rest.Length == 38 && WorkflowRemoteSource.IsCommit(hash) ? hash : null;
    }

    /// <summary>
    /// The one problem with <paramref name="entry"/> as it was read: that it is the entry of the key it was looked up
    /// by, its commit and every blob 40 hex characters, every file under its directory with a mode the cache keeps and
    /// a path its tree's rule takes; null where it is.
    /// </summary>
    private static string? EntryProblem(WorkflowCacheEntry entry, string host, string owner, string repo, string commit, string path)
    {
        // A member left out or null is refused as the record is read (JsonStateFile); what is read here is whole.
        if (!entry.Host.Equals(host, StringComparison.OrdinalIgnoreCase) || entry.Owner != owner || entry.Repo != repo || entry.Commit != commit || entry.Path != path)
        {
            return $"is the entry of '{entry.Repository}/{entry.Path}' at '{entry.Commit}', not of the '{host}/{owner}/{repo}/{path}' at '{commit}' it is filed under";
        }

        if (!WorkflowRemoteSource.IsCommit(entry.Commit))
        {
            return $"names the commit '{entry.Commit}', which is no {Git.GitObjectId.Sha1Length.ToString(System.Globalization.CultureInfo.InvariantCulture)} hex characters";
        }

        if (entry.Files.FirstOrDefault(file => !WorkflowRemoteSource.IsCommit(file.Blob)) is { } blob)
        {
            return $"names the blob '{blob.Blob}', which is no {Git.GitObjectId.Sha1Length.ToString(System.Globalization.CultureInfo.InvariantCulture)} hex characters";
        }

        if (entry.Files.FirstOrDefault(file => !file.Path.StartsWith($"{entry.Path}/", StringComparison.Ordinal) || !FileModes.Contains(file.Mode)) is { } outside)
        {
            return $"names '{outside.Path}' (mode {outside.Mode}), which is no file the cache keeps under '{entry.Path}'";
        }

        return TreePathProblems([.. entry.Files.Select(file => file.Path[(entry.Path.Length + 1)..])]) is [var first, ..]
            ? $"names a path its tree's rule refuses: {first}"
            : null;
    }

    /// <summary>
    /// The bytes <paramref name="entry"/>'s blobs take on disk, how many of them are not there, and each that could not be
    /// looked at with why: it may be there, and is never taken for one that is not.
    /// </summary>
    private (long Bytes, int Missing, IReadOnlyList<WorkflowCacheUnread> Unlooked) Measured(WorkflowCacheEntry entry)
    {
        var bytes = 0L;
        var missing = 0;
        var unlooked = new List<WorkflowCacheUnread>();

        foreach (var blob in entry.Files.Select(file => file.Blob).Distinct(StringComparer.Ordinal).Select(BlobFile))
        {
            try
            {
                if (_fileSystem.StandingOf(blob) is { } standing)
                {
                    bytes += standing.Length;
                }
                else
                {
                    missing++;
                }
            }
            catch (Exception exception) when (KnownCauses.FileFailure(exception))
            {
                unlooked.Add(new WorkflowCacheUnread(blob, exception.Message));
            }
        }

        return (bytes, missing, unlooked);
    }

    /// <summary>
    /// Every record of <typeparamref name="T"/> under the cache's <paramref name="directory"/>, by its file; each that does
    /// not read as the cache writes it, the cache's own failure (<see cref="HarnessException.CachesOwn"/>), said in
    /// <paramref name="unread"/>.
    /// </summary>
    /// <param name="directory">The cache's directory the records are in.</param>
    /// <param name="what">What one of them is, as a message names it.</param>
    /// <param name="unread">Where each that does not read is said.</param>
    /// <exception cref="HarnessException">The disk would not give one (<see cref="HarnessExit.FileFailed"/>), raised as it was met.</exception>
    private List<(string File, T Value)> Records<T>(string directory, string what, List<WorkflowCacheUnread> unread)
        where T : class
    {
        var records = new List<(string, T)>();
        var under = System.IO.Path.Combine(Directory, directory);

        if (!There(under))
        {
            return records;
        }

        foreach (var file in _fileSystem.EnumerateFiles(under, recursive: true).Where(file => file.EndsWith(".json", StringComparison.Ordinal)).ToList())
        {
            try
            {
                if (Read<T>(file, what) is { } value)
                {
                    records.Add((file, value));
                }
            }
            catch (HarnessException refused) when (KnownCauses.Answerable(refused) && refused.CachesOwn)
            {
                unread.Add(new WorkflowCacheUnread(file, refused.Message));
            }
        }

        return records;
    }

    /// <summary>
    /// Whether the cache's directory <paramref name="directory"/> is there to be listed: false where none is; one the disk
    /// would not let be looked at is raised, never taken for one that holds nothing (<see cref="LookedFiles.IsDirectory"/>).
    /// </summary>
    /// <exception cref="HarnessException">The disk would not let it be looked at (<see cref="HarnessExit.FileFailed"/>).</exception>
    private bool There(string directory)
        => _fileSystem.IsDirectory(directory, out var unlooked)
            || (unlooked is not null
                ? throw KnownCauses.UnplacedInOtherWords(unlooked, why => $"the workflow cache's directory '{directory}' could not be looked at: {why.TrimEnd('.')}; it is not taken for one that holds nothing")
                : false);

    /// <summary>
    /// The record at <paramref name="file"/>, read strictly; null where nothing is there.
    /// </summary>
    /// <exception cref="HarnessException">
    /// It is there and does not read as this build's record (<see cref="FailedExit"/>), the cache's own; or the disk would not
    /// give it (<see cref="HarnessExit.FileFailed"/>) - either never taken for one that is not there.
    /// </exception>
    private T? Read<T>(string file, string what)
        where T : class
    {
        if (MachineWideFile.TryRead<T>(_fileSystem, file, out var value, out var unread))
        {
            return value;
        }

        string Words(string why) => $"the workflow cache's {what} '{file}' could not be read: {why.TrimEnd('.')}; it is not taken for one that is not there";

        throw KnownCauses.FileFailure(unread) ? KnownCauses.UnplacedInOtherWords(unread, Words) : Unworked(Words(unread.Message), unread);
    }

    /// <summary>
    /// The entry at <paramref name="file"/>, read strictly and held to the key it is filed under; null where nothing is
    /// there.
    /// </summary>
    /// <exception cref="HarnessException">
    /// It is there and does not read as an entry, or is not the entry of its key (<see cref="FailedExit"/>); or the disk would
    /// not give it (<see cref="HarnessExit.FileFailed"/>).
    /// </exception>
    private WorkflowCacheEntry? Held(string file, string host, string owner, string repo, string commit, string path)
    {
        var entry = Read<WorkflowCacheEntry>(file, "entry");

        if (entry is null)
        {
            return null;
        }

        return EntryProblem(entry, host, owner, repo, commit, path) is { } problem
            ? throw Unworked($"the workflow cache's entry '{file}' {problem}; it was not read, and a resolution of it fetches it again")
            : entry;
    }

    /// <summary>Writes one blob, private to this user, by the git hash of its content; refused naming it where it could not be.</summary>
    private void WriteBlob(string hash, byte[] content)
    {
        var blob = BlobFile(hash);

        Written(blob, "Nothing of the fetch was cached.", () =>
        {
            _fileSystem.CreateDirectory(System.IO.Path.GetDirectoryName(blob)!);
            _fileSystem.WriteAtomic(blob, stream => stream.Write(content), CancellationToken.None);
            _fileSystem.ProtectSecretFile(blob);
        });
    }

    /// <summary>Whether the blob <paramref name="hash"/> names is there; a blob that could not be looked at is taken for one that is not, and written again.</summary>
    private bool BlobThere(string hash)
    {
        try
        {
            return _fileSystem.KindOf(BlobFile(hash)) == PathKind.File;
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            return false;
        }
    }

    /// <summary>Writes one record of the cache's, as every state file is and private to this user; refused saying <paramref name="consequence"/> where it could not be.</summary>
    private void WriteRecord<T>(string file, T record, string consequence)
        => Written(file, consequence, () =>
        {
            _fileSystem.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            JsonStateFile.Write(_fileSystem, file, record, CancellationToken.None);
            _fileSystem.ProtectSecretFile(file);
        });

    /// <summary>
    /// Does <paramref name="write"/>, refused naming <paramref name="file"/> and <paramref name="consequence"/> where it
    /// could not be done - a disk that is full, a directory nobody may write - as the file failure the harness met it is
    /// (<see cref="HarnessExit.FileFailed"/>), in the one form a write of a machine-wide file fails in
    /// (<see cref="MachineWideFile.Written"/>): never the cache's own failure.
    /// </summary>
    private static void Written(string file, string consequence, Action write)
        => MachineWideFile.Written($"The workflow cache's '{file}'", consequence, write);

    /// <summary>
    /// Runs <paramref name="work"/> under the cache's one machine-wide lock, which every record of an entry, a use or a
    /// resolution, and every removal of a pruning's, takes - for one record or one batch, never for bulk work. A lock
    /// another process holds is waited for while that process lives, the wait told every five minutes, with no bound of
    /// the cache's own (<see cref="MachineWideFile.Window"/>): so no lock is ever not taken in its time, and the lock is no
    /// failure of the cache's own. A lock that could not be opened - another user's, one the system refused - ends in the
    /// code its opening gives (<see cref="DssHarness.Core.Platform.MachineWideMutex.Open(string, string)"/>), and what the
    /// work itself raises goes on as it came - a file failure in its own code - never said as the lock's. A failure raised
    /// before the work began is the lock's, raised in its place marked so by the mark's one maker
    /// (<see cref="HarnessException.TheCachesLock"/>), its code, words and every other mark kept: so no reader takes another
    /// user's lock (13) for the remote source's refusal.
    /// </summary>
    private T Locked<T>(Func<T> work)
    {
        var begun = false;

        try
        {
            return MachineWideFile.Update(
                _fileSystem,
                System.IO.Path.Combine(Directory, "entries"),
                MachineWideFile.Window,
                () =>
                {
                    begun = true;
                    return work();
                });
        }
        catch (HarnessException locked) when (KnownCauses.Answerable(locked) && !begun)
        {
            throw locked.TheCachesLock();
        }
    }

    /// <summary>The entry file's path: <c>entries/&lt;sha256 of host, owner, repo, commit, path&gt;.json</c>.</summary>
    private string EntryFile(string host, string owner, string repo, string commit, string path)
        => System.IO.Path.Combine(Directory, "entries", $"{KeySha(host.ToLowerInvariant(), owner, repo, commit, path)}.json");

    /// <summary>The resolution file's path: <c>resolutions/&lt;sha256 of host, owner, repo, path, ref&gt;.json</c>.</summary>
    private string ResolutionFile(string host, string owner, string repo, string path, string @ref)
        => System.IO.Path.Combine(Directory, "resolutions", $"{KeySha(host.ToLowerInvariant(), owner, repo, path, @ref)}.json");

    private static string KeySha(params string[] parts)
        => FileContentHash.OfText(string.Join('\0', parts));

    /// <summary>The cache's directory, as <paramref name="root"/> names it; refused with why where no directory can be named.</summary>
    private static string Named(Func<string> root)
    {
        try
        {
            return root();
        }
        catch (DirectoryNotFoundException ex)
        {
            throw Unworked(
                $"the workflow cache has nowhere to be kept: {ex.Message.TrimEnd('.')}; a remote workflow is neither fetched nor read, and a workflow that names none runs as it would",
                ex);
        }
    }
}
