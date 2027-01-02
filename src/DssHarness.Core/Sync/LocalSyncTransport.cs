using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Walks;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Sync;

/// <summary>
/// A sync into a directory on the machine running the harness. Also what a host runs on its own
/// side, so one implementation serves every transport and none of them can drift.
/// </summary>
/// <remarks>
/// The one transport a container of this tool's services makes and ends. It opens no connection, so it ends either way the container does:
/// one that could be ended asynchronously alone would have every container that made it refuse to be disposed plainly.
/// </remarks>
public sealed partial class LocalSyncTransport(
    IFileSystem fileSystem,
    IManifestBuilder manifestBuilder,
    IGitClient gitClient,
    IHostPlatform platform,
    IWindowsPlaces windows,
    ICopyClaims claims,
    Execution.RunLock runLock) : ISyncTransport, IDisposable
{
    /// <summary>
    /// The file recording that the harness made this copy, inside the copy's own harness directory,
    /// which is withheld from transfer and so can never be overwritten by the source.
    /// </summary>
    public const string MarkerFileName = HarnessLayout.SyncedCopyMarkerName;

    /// <summary>How a way of names a plan carries parts its names: at <c>/</c> alone, whichever system made it.</summary>
    private static readonly char[] WayParting = ['/'];

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IManifestBuilder _manifestBuilder = manifestBuilder;

    /// <summary>
    /// The hidden places of each pull, each spelt once for all its reads (<see cref="Agents.Isolation.HiddenPlaces"/>): held by
    /// the list the pull hands every read (<see cref="ISyncTransport.HiddenAsync"/>) for as long as the pull holds it, so a
    /// pull of n files costs one spelling of each place, not n. What each read opened is still asked of them anew.
    /// </summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<IsolatedPath>, Agents.Isolation.HiddenPlaces> _pulls = [];
    private readonly IGitClient _gitClient = gitClient;

    /// <summary>
    /// Which run is using a copy kept in a tree, asked before a mutation worker is removed, and what a worker is
    /// named. Never optional: a transport built without it would remove a worker from under the sweep mutating it.
    /// </summary>
    private readonly ICopyClaims _claims = claims ?? throw new ArgumentNullException(nameof(claims));
    private readonly Execution.RunLock _runLock = runLock ?? throw new ArgumentNullException(nameof(runLock));

    private readonly IHostPlatform _platform = platform;

    /// <summary>Reads where a copy the configuration declares is here (<see cref="Home"/>).</summary>
    private readonly Hosts.HostPlaces _places = new(fileSystem, platform);

    /// <inheritdoc/>
    public HostId Host { get; } = HostId.Local;

    /// <summary>Ends nothing: nothing here is held past the call that used it.</summary>
    public void Dispose()
    {
    }

    /// <inheritdoc/>
    /// <remarks>
    /// As large as a batch of files may be (<see cref="SyncServe.LargestBatch"/>): what this machine holds of a file at once
    /// as it reads or writes one a piece at a time, and what a host serving its own copy is asked a piece at a time of.
    /// </remarks>
    public int PieceBytes => (int)SyncServe.LargestBatch;

    /// <summary>
    /// Where the pieces of a file on its way into a copy are kept until the whole of it has arrived, relative to the copy's
    /// root: in its own harness directory, which no sync carries or deletes (<see cref="HarnessDirectorySync.Withholds"/>),
    /// a directory for each file, named by the hash of its path.
    /// </summary>
    public const string PiecesDirectory = HarnessLayout.SyncPiecesDirectoryRelative;

    /// <inheritdoc/>
    public Task<bool> RootExistsAsync(string root, CancellationToken cancellationToken = default)
        => Task.FromResult(IsThere(root));

    /// <summary>
    /// Whether a directory is at the root of the copy at <paramref name="root"/>: none only where the disk looked and found
    /// none - one that could not be looked at, below a directory this user may not enter, is never taken for a copy that is
    /// gone, which would be forgotten, or read as a tree never synced, with the copy still there.
    /// </summary>
    /// <param name="root">The copy's root, as the configuration spells it.</param>
    /// <exception cref="HarnessException">
    /// It could not be looked at: a file failure the harness met (<see cref="HarnessExit.FileFailed"/>), naming the copy.
    /// </exception>
    private bool IsThere(string root)
    {
        if (_fileSystem.IsDirectory(Home(root), out var unlooked))
        {
            return true;
        }

        return LookedFiles.MayBeThere(unlooked)
            ? throw KnownCauses.UnplacedInOtherWords(
                unlooked,
                why => $"'{root}' could not be looked at, so whether a copy is there cannot be told: {why} Nothing was changed; run this again once it can be looked at.")
            : false;
    }

    /// <inheritdoc/>
    public Task CreateRootAsync(string root, CopyMark mark = CopyMark.Complete, CancellationToken cancellationToken = default)
        => MarkAsync(root, mark, reading: null, from: null, cancellationToken);

    /// <inheritdoc/>
    public Task MarkFinishedAsync(string root, CopyReading reading, CopiedFrom? from, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reading);

        return MarkAsync(root, CopyMark.Complete, reading, from, cancellationToken);
    }

    /// <summary>
    /// Removes the pieces of every file kept in the copy at <paramref name="root"/>, whose sync has finished: whatever a lost
    /// connection left of a file is in place now, or of one the tree has no longer. Nothing else kept in that directory is
    /// touched, and what cannot go now - a file another program holds - goes as the next sync finishes: the copy is whole.
    /// </summary>
    private void RemoveLeftPieces(string root)
    {
        try
        {
            using var all = HeldIfThere(root, Path.Combine(Home(root), PiecesDirectory.Replace('/', Path.DirectorySeparatorChar)));

            foreach (var entry in all?.Entries().Where(entry => entry.Kind == PathKind.Directory && FileContentHash.Spells(entry.Said)) ?? [])
            {
                all!.DeleteDirectory(entry, CancellationToken.None);
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // As said above.
        }
    }

    /// <summary>
    /// Creates the copy's root where it is not there and writes its marker: <paramref name="mark"/>, holding
    /// <paramref name="reading"/> where it is given - and no reading where it is not, since a copy a sync began writing,
    /// or marked without saying, holds no reading anybody can name - and the tree of the machine it is of: the one a
    /// finished sync names (<paramref name="from"/>, none where the build asking sends none), and otherwise the one the
    /// marker named before, since a copy whose sync has begun is of the tree it was last made from until that sync finishes.
    /// </summary>
    private Task MarkAsync(string root, CopyMark mark, CopyReading? reading, CopiedFrom? from, CancellationToken cancellationToken)
    {
        // None is not a mark a copy can carry: it says there is no marker at all, and encoding it
        // would write one claiming the copy was both taken over and finished — the most permissive
        // thing this file can say, and the one nobody asked for. Checked before anything is created,
        // so a caller that gets this wrong leaves nothing behind.
        if (mark is not (CopyMark.Complete or CopyMark.AdoptionStopped or CopyMark.Unfinished))
        {
            throw new ArgumentOutOfRangeException(
                nameof(mark),
                mark,
                "A copy is marked complete, as a takeover that has begun, or as a sync that has begun, never as unmarked.");
        }

        // A file where the directory should be is named rather than worked around. Creating the
        // copy somewhere else would leave a leg reporting on a tree nobody can find. Asked before the place is held - in the
        // record of the places of hosts' copies, never in the copy (WrittenAsync) - so a file there refuses with nothing held.
        if (_fileSystem.FileExists(Home(root)))
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"'{root}' exists and is a file, so the repository copy cannot be created there.");
        }

        return WrittenAsync(
            root,
            async () =>
            {
                await MarkUnheldAsync(root, mark, reading, from).ConfigureAwait(false);

                if (reading is not null)
                {
                    RemoveLeftPieces(root);
                }
            },
            cancellationToken);
    }

    /// <summary>What <see cref="MarkAsync"/> writes, its place held by the caller (<see cref="WrittenAsync{T}"/>).</summary>
    private Task MarkUnheldAsync(string root, CopyMark mark, CopyReading? reading, CopiedFrom? from)
    {
        try
        {
            // A file on the root's way is told as what it is, as one on the way below it is: running again meets it again.
            UnfollowedFiles.MakeRoot(_fileSystem, Home(root));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // A write into the copy as any other (SyncRefusals.Unwritten): refused outright, a full disk here or at a host
            // was a configuration's fault, and its legs were poisoned.
            throw SyncRefusals.Unwritten($"'{root}' could not be created", ex);
        }

        // Read whenever a marker is written over one - a takeover begun or finished, a sync begun or finished - so that
        // rewriting it never erases how the copy came to be: when it was made, by which machine, and whether somebody's
        // directory was taken over to make it. A marker that cannot be read refuses, as it would anywhere: answering
        // 'not taken over' would write one indistinguishable from a copy made in an empty directory.
        var before = Marker(root);

        try
        {
            // Held from the copy's root, as every write into it is (UnfollowedFiles): a link on the way is never followed,
            // and a file where its directory is to be is told as what it is.
            var marker = new SyncedCopyMarker(
                before?.CreatedUtc ?? DateTimeOffset.UtcNow.ToString("O"),
                before?.CreatedBy ?? Environment.MachineName,
                Adopted: mark == CopyMark.AdoptionStopped || before is { Adopted: true },
                Completed: mark != CopyMark.AdoptionStopped,
                Unfinished: mark == CopyMark.Unfinished,
                ReadBy: reading?.ReadBy,
                Commit: reading?.Commit,
                UncommittedChanges: reading?.UncommittedChanges,
                Tree: reading is null ? before?.Tree : from?.Tree)
            {
                Machine = reading is null ? before?.Machine : from?.Machine,
                Place = reading is null ? before?.Place : from?.Place,
            };

            // Its tree's machine and place beside it, before it, as a released build's marker cannot hold them (OriginOf).
            var written = WriteOrigin(root, before, marker);
            var path = MarkerPath(Home(root));

            try
            {
                UnfollowedFiles.WriteOnDisk(_fileSystem, Home(root), path, stream => JsonStateFile.Encode(stream, marker, MarkerOptions));
            }
            catch (Exception unwritten) when (written)
            {
                // Taken back, where one was written, as the file beside any record whose own write ended is (BesideRecord.Write),
                // held from the copy's root as it was written: where no marker stands there, nothing is left naming one that was
                // never written. Where one stands, the file says its machine still.
                BesideRecord.TakeBack(unwritten, _fileSystem, path, OriginKind, () => UnfollowedFiles.Delete(_fileSystem, Home(root), BesideRecord.FileOf(path, OriginKind)));
                throw;
            }

            if (OriginOf(marker) is null)
            {
                // Only once the marker that names neither stands: until then the file tells the machine of the one before it.
                RemoveOrigin(root);
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Named, as a file a sync writes is: raised raw, a full disk on a host arrived as a defect in this tool.
            throw SyncRefusals.Unwritten(
                $"'{MarkerPath(Home(root))}', which records how '{root}' came to be and whether its last sync finished, could not be written",
                ex);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public async Task<SyncInspectAnswer> InspectAsync(string root, GitHistoryWanted? wanted = null, CancellationToken cancellationToken = default)
    {
        var exists = await RootExistsAsync(root, cancellationToken).ConfigureAwait(false);
        var marker = Marker(root);

        return new(
            exists,
            MarkOf(marker),
            exists ? await ConfigurationInAsync(root, cancellationToken).ConfigureAwait(false) : null)
        {
            // Only where a sync that finished recorded one: a copy marked otherwise holds no reading anybody can name.
            Reading = marker is { UncommittedChanges: { } changes } && MarkOf(marker) == CopyMark.Complete
                ? new CopyReading(marker.ReadBy, marker.Commit, changes)
                : null,

            // Of its own repository alone: inside another's work tree, git answers for that one, which is not the copy's.
            Repository = exists
                ? await GitOnTheCopyAsync(root, repository => _gitClient.ReadOwnHistoryAsync(repository, wanted, cancellationToken, IsOurs(marker))).ConfigureAwait(false)
                : null,

            // By the side that holds the copy, or will: asked of the copy, or of the nearest directory of it that is there.
            NamesIgnoreCase = ManifestBuilder.FindsNamesInAnyCase(_fileSystem, Home(root)),

            // Whichever its mark: a copy whose sync has begun is of the tree it was last made from until that sync finishes.
            From = marker is { Tree: { Length: > 0 } tree } ? new CopiedFrom(tree, marker.Machine, marker.Place) : null,
        };
    }

    /// <summary>
    /// Whether <paramref name="root"/> is the top of a git repository of its own, as a copy a sync made or a clone it
    /// took over is. Inside another repository's work tree is not that: git would find that repository from the copy,
    /// and everything the harness there asks of git - the files it tracks, its index, its HEAD - would be answered by,
    /// and written to, a repository that is not the copy's.
    /// </summary>
    private async Task<bool> IsItsOwnRepositoryAsync(string root, CancellationToken cancellationToken)
        => await GitOnTheCopyAsync(root, repository => _gitClient.GetLocationAsync(repository, cancellationToken)).ConfigureAwait(false) is { Prefix.Length: 0 };

    /// <summary>
    /// Runs git on the copy at <paramref name="root"/>: through its door to git (<see cref="RepositoryOf(string)"/>), and git's
    /// failure there through the one owner of git run on a copy (<see cref="SyncRefusals.RunOnTheCopyAsync"/>) - every git
    /// command the sync runs on a copy, so none keeps a try of its own.
    /// </summary>
    /// <param name="root">The copy.</param>
    /// <param name="run">Runs git in the copy's repository, given its path.</param>
    private Task<T> GitOnTheCopyAsync<T>(string root, Func<string, Task<T>> run)
        => SyncRefusals.RunOnTheCopyAsync(root, () => run(RepositoryOf(root)));

    /// <summary>
    /// The copy at <paramref name="root"/>, whole, as every git command the sync runs on it is given it - its door to git, one
    /// look for every command: refused where its '.git' is a link, which git follows, or a file, which names where git keeps
    /// the copy's history - a linked worktree's, elsewhere - so its index, its HEAD, its objects and the packs sent to it
    /// would be another repository's, read and written outside the copy, through a link the tool never follows in a copy or
    /// at a place the copy does not hold; and refused where its '.git' directory holds a <c>commondir</c> leading anywhere
    /// but to that directory itself, which git reads first and which has it keep the objects, refs and packs in the
    /// repository it names, outside the copy, as a linked worktree's (<see cref="HistoryElsewhereException"/>) - by the one
    /// reading of where it leads (<see cref="Agents.Isolation.AgentIsolation.LeadsToItself(IFileSystem, string)"/>), so the
    /// one naming its own directory that a leg's isolated run leaves there passes; and refused where that directory holds a link
    /// but among its hooks, or its configuration names another work tree (<see cref="GitOwnReach"/>): what git writes there would land outside the copy. A copy's history is its own '.git'
    /// directory, as every sync makes it. A look or a read the machine could not make is its failure, named, and the work
    /// unmeasured (<see cref="SyncRefusals.Unread"/>).
    /// </summary>
    /// <exception cref="HarnessException">
    /// Its '.git' is a link or a file, or a directory holding a <c>commondir</c> leading elsewhere, a link, or a configuration naming another work tree: the refusal of a copy that
    /// could not be written (<see cref="SyncRefusals.Unwritten"/>), which refuses the copy naming it (<see cref="SyncRefusals.Unmade"/>),
    /// and the remedy of removing it. What its '.git' is, or where its <c>commondir</c> leads, could not be looked at: the machine's failure, the copy
    /// unread (<see cref="SyncRefusals.Unread"/>), its legs unmeasured.
    /// </exception>
    /// <exception cref="UntoldPathException">Where its <c>commondir</c> leads cannot be told past a place, which is named.</exception>
    private string RepositoryOf(string root) => RepositoryOf(root, throughout: true);

    /// <summary><see cref="RepositoryOf(string)"/>, asked, where <paramref name="throughout"/> is false, only whether the '.git' is the copy's own: no git is run there by that answer.</summary>
    private string RepositoryOf(string root, bool throughout)
    {
        var home = Home(root);
        var git = Path.Combine(home, ".git");
        var common = Path.Combine(git, Agents.Isolation.AgentIsolation.CommonDirectoryFile);
        PathKind kind;
        var elsewhere = false;
        string? link = null;
        (string File, string Named)? workTree = null;

        try
        {
            kind = _fileSystem.KindOf(git);

            // git reads the file at its common directory's name first of any repository: one leading anywhere but to the
            // copy's own git directory keeps its history there.
            elsewhere = kind == PathKind.Directory && !Agents.Isolation.AgentIsolation.LeadsToItself(_fileSystem, git);

            // What git writes in a git directory goes through any link there, and what it writes of the work tree to the one the configuration names.
            if (throughout && kind == PathKind.Directory && !elsewhere)
            {
                link = GitOwnReach.LinkIn(_fileSystem, git);

                // Never read through a link of the copy's own.
                workTree = link is null ? GitOwnReach.WorkTreeElsewhere(_fileSystem, git, home) : null;
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // The machine's, named, as a file a sync reads is: raised raw, a stale handle on a mounted copy arrived as a
            // defect in this tool.
            throw SyncRefusals.Unread($"git was not run in '{root}': what its '.git' is could not be looked at", ex);
        }

        return kind switch
        {
            PathKind.Link => throw SyncRefusals.Unwritten(Ungit(root), new LinkOnTheWayException(git, git)),
            PathKind.File => throw SyncRefusals.Unwritten(Ungit(root), new NoDirectoryOnTheWayException(git, git)),
            _ when elsewhere => throw SyncRefusals.Unwritten(Ungit(root), new HistoryElsewhereException(common)),
            _ when link is not null => throw SyncRefusals.Unwritten(Ungit(root), new LinkOnTheWayException(link, link)),
            _ when workTree is var (file, named) => throw SyncRefusals.Unwritten(Ungit(root), new WorkTreeElsewhereException(file, named)),
            _ => home,
        };
    }

    /// <summary>What a copy refused at its door to git (<see cref="RepositoryOf(string)"/>) is said with, as a clause with no stop.</summary>
    private static string Ungit(string root) => $"git was not run in '{root}', whose repository is its '.git'";

    /// <summary>
    /// What the configuration the copy at <paramref name="root"/> holds, by content; <see langword="null"/> where it holds
    /// none, or one that cannot be read, which a sync reads as one its own differs from.
    /// </summary>
    private async Task<string?> ConfigurationInAsync(string root, CancellationToken cancellationToken)
    {
        var path = Path.Combine(Home(root), HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName);

        try
        {
            return _fileSystem.IsFileOrUnlooked(path)
                ? (await FileContentHash.OfAsync(_fileSystem, path, cancellationToken).ConfigureAwait(false)).Content
                : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public Task<CopyMark> ReadMarkAsync(string root, CancellationToken cancellationToken = default)
        => Task.FromResult(MarkOf(Marker(root)));

    /// <summary>What <paramref name="marker"/> says of how the copy came to be, and whether its last sync finished.</summary>
    private static CopyMark MarkOf(SyncedCopyMarker? marker) => marker switch
    {
        // An unfinished takeover is told apart from a finished copy, because only one of them
        // still needs somebody to say go ahead; and a copy whose sync has not finished from both,
        // because it is this tool's own and the next sync puts it right.
        null => CopyMark.None,
        { Adopted: true, Completed: false } => CopyMark.AdoptionStopped,
        { Unfinished: true } => CopyMark.Unfinished,
        _ => CopyMark.Complete,
    };

    /// <inheritdoc/>
    public Task InitialiseRepositoryAsync(string root, string? objectFormat = null, CancellationToken cancellationToken = default)
        => WrittenAsync(root, () => InitialiseRepositoryUnheldAsync(root, objectFormat, cancellationToken), cancellationToken);

    /// <summary>What <see cref="InitialiseRepositoryAsync"/> writes, its place held by the caller (<see cref="WrittenAsync{T}"/>).</summary>
    /// <param name="root">The copy, or a submodule's directory in one.</param>
    /// <param name="objectFormat">How it names its objects; git's own way where null.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <param name="copy">The copy <paramref name="root"/> is in, whole; null where it is the copy.</param>
    private async Task InitialiseRepositoryUnheldAsync(string root, string? objectFormat = null, CancellationToken cancellationToken = default, string? copy = null)
    {
        if (await IsItsOwnRepositoryAsync(root, cancellationToken).ConfigureAwait(false))
        {
            ClearBeside(Home(root), within: null, cancellationToken);
            return;
        }

        // What kept git from making it one is what stands in the copy's way - no command the copy was for failed, and the same
        // run meets it again: the copy is refused, a refusal of the run, by the one owner of git run on a copy, here or at a
        // host's agent alike.
        await GitOnTheCopyAsync(
                root,
                async repository =>
                {
                    var result = await InitAsync(repository, copy, objectFormat, cancellationToken).ConfigureAwait(false);

                    // A git that does not know the option knows one way to name objects, and it is this one: asked again without.
                    if (!result.Succeeded && objectFormat == GitHistoryWanted.DefaultObjectFormat)
                    {
                        result = await InitAsync(repository, copy, null, cancellationToken).ConfigureAwait(false);
                    }

                    return result.Succeeded
                        ? true
                        : throw GitFailure.Of(
                            $"'{root}' could not be made a git repository, which the harness there needs to find anything: {result.FailureSentence}", met: result);
                })
            .ConfigureAwait(false);
    }

    /// <summary>Removes what a making of the repository at <paramref name="repository"/> left beside it that ended before its last step (<see cref="RepositoryBeside.Clear"/>).</summary>
    private void ClearBeside(string repository, string? within, CancellationToken cancellationToken)
    {
        try
        {
            RepositoryBeside.Clear(_fileSystem, within, repository, cancellationToken);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unwritten($"what a sync cut off left beside '{repository}' could not be removed", ex);
        }
    }

    /// <summary>
    /// Makes <paramref name="repository"/> a git repository naming its objects by <paramref name="objectFormat"/>, where one
    /// is given: said always, since a host's own configuration may choose another, and a repository naming them
    /// another way than the tree's can hold no commit of that tree's. Where a <c>.git</c> stands there already - a
    /// submodule's, which holds a sync's record first, or one a making cut off left - it is made beside and moved in
    /// (<see cref="RepositoryBeside"/>).
    /// </summary>
    private Task<GitCommandResult> InitAsync(string repository, string? copy, string? objectFormat, CancellationToken cancellationToken)
    {
        string[] arguments = objectFormat is null ? ["init", "--quiet", "."] : ["init", "--quiet", $"--object-format={objectFormat}", "."];

        return _fileSystem.KindOf(Path.Combine(repository, GitFile.Name)) == PathKind.Directory
            ? RepositoryBeside.MakeAsync(_gitClient, _fileSystem, copy, repository, arguments, fills: true, cancellationToken)
            : _gitClient.MakeRepositoryAsync(repository, arguments, cancellationToken);
    }

    /// <inheritdoc/>
    public Task SendHistoryAsync(string root, string pack, long offset, byte[] piece, CancellationToken cancellationToken = default)
        => WrittenAsync(root, () => SendHistoryUnheldAsync(root, pack, offset, piece, cancellationToken), cancellationToken);

    /// <summary>What <see cref="SendHistoryAsync"/> writes, its place held by the caller (<see cref="WrittenAsync{T}"/>).</summary>
    private Task SendHistoryUnheldAsync(string root, string pack, long offset, byte[] piece, CancellationToken cancellationToken = default)
        => GitOnTheCopyAsync(
            root,
            async repository =>
            {
                await _gitClient.ReceiveHistoryAsync(repository, pack, offset, piece, cancellationToken).ConfigureAwait(false);
                return true;
            });

    /// <inheritdoc/>
    public Task<GitHeadMoved> TakeHistoryAsync(string root, GitHistoryTaken taken, CancellationToken cancellationToken = default)
        => WrittenAsync(root, () => TakeHistoryUnheldAsync(root, taken, cancellationToken), cancellationToken);

    /// <summary>What <see cref="TakeHistoryAsync"/> writes, its place held by the caller (<see cref="WrittenAsync{T}"/>).</summary>
    private Task<GitHeadMoved> TakeHistoryUnheldAsync(string root, GitHistoryTaken taken, CancellationToken cancellationToken = default)
        => GitOnTheCopyAsync(root, repository => _gitClient.TakeHistoryAsync(repository, taken, cancellationToken, ours: IsOurs(Marker(root))));

    /// <summary>Whether a sync made the copy, whose repository then holds nothing of anybody's: never one it took over, nor one no sync marked.</summary>
    private static bool IsOurs(SyncedCopyMarker? marker) => marker is { Adopted: false };

    /// <inheritdoc/>
    public Task IndexAsync(string root, IReadOnlyList<string> paths, IReadOnlySet<string> executable, CancellationToken cancellationToken = default, IReadOnlyDictionary<string, string>? submodules = null)
        => WrittenAsync(root, () => IndexUnheldAsync(root, paths, executable, submodules, cancellationToken), cancellationToken);

    /// <summary>What <see cref="IndexAsync"/> writes, its place held by the caller (<see cref="WrittenAsync{T}"/>).</summary>
    private Task IndexUnheldAsync(string root, IReadOnlyList<string> paths, IReadOnlySet<string> executable, IReadOnlyDictionary<string, string>? submodules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);

        if (submodules is not null)
        {
            MakeSubmoduleDirectories(root, Home(root), submodules);
        }

        return GitOnTheCopyAsync(
            root,
            async repository =>
            {
                await _gitClient.IndexExactlyAsync(repository, paths, executable, cancellationToken, submodules).ConfigureAwait(false);
                return true;
            });
    }

    /// <inheritdoc/>
    public Task AdmitAsync(string root, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _ = Resolved(root, path, carried: true);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Each name made a directory, the name's place among them a directory in it, so a name that is there already says which
    /// made it.
    /// </remarks>
    public Task<IReadOnlyList<int>> TakenForOneAsync(string root, IReadOnlyList<string> names, CancellationToken cancellationToken = default)
        => WrittenAsync(root, () => TakenForOneUnheldAsync(root, names, cancellationToken), cancellationToken);

    /// <summary>What <see cref="TakenForOneAsync"/> writes, its place held by the caller (<see cref="WrittenAsync{T}"/>).</summary>
    private Task<IReadOnlyList<int>> TakenForOneUnheldAsync(string root, IReadOnlyList<string> names, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(names);

        foreach (var name in names)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _ = Resolved(root, name, carried: true);
        }

        var taken = new int[names.Count];
        string? left = null;

        try
        {
            using var look = new ScratchDirectory(_fileSystem, "names", why => left = why, PathCase.NearestDirectory(_fileSystem, Home(root)));

            for (var at = 0; at < names.Count; at++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var made = Path.Combine(look.Path, names[at]);

                if (_fileSystem.KindOf(made) == PathKind.None)
                {
                    _fileSystem.CreateDirectory(Path.Combine(made, at.ToString(CultureInfo.InvariantCulture)));
                    taken[at] = at;
                }
                else
                {
                    taken[at] = int.Parse(Path.GetFileName(_fileSystem.EnumerateDirectories(made).Single()), CultureInfo.InvariantCulture);
                }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.BesideFailure(
                SyncRefusals.Unwritten($"which names the file system of '{root}' takes for one could not be looked at", ex),
                left is null ? null : new IOException(left));
        }
        catch (Exception ex)
        {
            // A stop, an untold place or a defect: as it came, what the look left there said beside it. Asked here and in no
            // filter, which is asked before the look's directory is removed.
            if (left is null)
            {
                throw;
            }

            throw KnownCauses.BesideFailure(ex, new IOException(left));
        }

        return left is null
            ? Task.FromResult<IReadOnlyList<int>>(taken)
            : throw SyncRefusals.Unremoved($"what was made in '{root}' to look at which names its file system takes for one is left there", new IOException(left));
    }

    /// <inheritdoc/>
    /// <remarks>Each read as a piece of it is (<see cref="ReadFileAsync"/>), one of no bytes, whose whole file is hashed as it is read through.</remarks>
    public async Task<IReadOnlyList<SyncEntry>> ReadHeldAsync(string root, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var held = new List<SyncEntry>();

        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var piece = await ReadAsync(root, path, 0, 0, hidden: null, cancellationToken).ConfigureAwait(false);

                held.Add(new SyncEntry(path, piece.Whole.Length, piece.Whole.Content, piece.Executable));
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.NoFile is not NoFileReason.None)
            {
                // No file of the copy's is at it: nothing, a directory or a link, which the write that meets it tells.
            }
        }

        return await SaysWhatRunsAsync(root, held, cancellationToken).ConfigureAwait(false) ? held : [.. held.Select(entry => entry with { Executable = null })];
    }

    /// <summary>
    /// Whether what <paramref name="read"/> says of which files of the copy at <paramref name="root"/> can be run is the files'
    /// own: not where the copy's repository found, as it was made, a file system that keeps no such thing
    /// (<see cref="IGitClient.TrustsExecutableAsync"/>) and gives every file what its mount says - so none of it is compared,
    /// and no sync finds the same files changed again. Git is asked once, and only where a file says anything.
    /// </summary>
    private async Task<bool> SaysWhatRunsAsync(string root, IEnumerable<SyncEntry> read, CancellationToken cancellationToken)
        => !read.Any(entry => entry.Executable is not null)
            || await KeepsExecutableAsync(root, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Whether what the files of the copy at <paramref name="root"/> say of whether they can be run means anything, as its own
    /// repository found, or, for a directory in it that is none's top - what a sweep fetched into a worker's copy - as the
    /// nearest one that holds it did. Not where its '.git' is one no git of this tool's is run in (<see cref="RepositoryOf(string)"/>):
    /// then nothing is said of it, and nothing is refused for that here. Nor where no directory is at the root: no git is
    /// started in one, and the listing or the read that follows refuses it in its own words.
    /// </summary>
    private async Task<bool> KeepsExecutableAsync(string root, CancellationToken cancellationToken)
    {
        if (!_fileSystem.IsDirectoryOrUnlooked(Home(root)))
        {
            return false;
        }

        string repository;

        try
        {
            repository = RepositoryOf(root);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return false;
        }

        return await SyncRefusals.RunOnTheCopyAsync(root, () => _gitClient.TrustsExecutableAsync(repository, cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<SyncManifest> ReadManifestAsync(
        string root,
        IReadOnlyList<string> withheld,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(withheld);

        var policy = new PathSet(withheld);

        var manifest = await _manifestBuilder.BuildAsync(Home(root), policy.Contains, cancellationToken: cancellationToken).ConfigureAwait(false);

        return await SaysWhatRunsAsync(root, manifest.Entries.Values, cancellationToken).ConfigureAwait(false) ? manifest : manifest.Running(_ => null);
    }

    /// <inheritdoc/>
    public Task WriteFileAsync(string root, string relativePath, byte[] contents, bool? executable, CancellationToken cancellationToken = default)
        => WrittenAsync(
            root,
            () =>
            {
                WriteFileUnheld(root, relativePath, contents, executable, cancellationToken);
                return Task.CompletedTask;
            },
            cancellationToken);

    /// <summary>What <see cref="WriteFileAsync"/> writes, its place held by the caller (<see cref="WrittenAsync{T}"/>).</summary>
    private void WriteFileUnheld(
        string root,
        string relativePath,
        byte[] contents,
        bool? executable,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(contents);
        cancellationToken.ThrowIfCancellationRequested();

        var path = Resolve(root, relativePath);
        var whole = FileContent.Of(contents);

        try
        {
            Land(root, relativePath, path, whole, executable, stream => stream.Write(contents));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Named here rather than in the loop that drives the sync, because for every host but this one the write happens
            // on the far side and only the far side's refusal comes back - by its code, as the same refusal (SyncRefusals),
            // which alone tells a link or something of the other kind, which running again meets again, from the machine's.
            throw SyncRefusals.Unwritten($"'{relativePath}' could not be written to '{root}'", ex);
        }
    }

    /// <summary>
    /// Puts a file of the copy in place once what landed reads back as what was sent: the one way a file sent lands, whole
    /// (<see cref="WriteFileAsync"/>) or from its pieces (<see cref="PlacePiecesAsync"/>). Never through a link the copy
    /// holds on the way to it (<see cref="UnfollowedFiles"/>): a copy is a place a leg's work writes, and a link put there
    /// would have this write land wherever it leads. One that lands otherwise than it was sent is never put there, and is
    /// what arrived otherwise - the connection's where a host's agent wrote it, never a command's failure
    /// (<see cref="SyncServe.ArrivedOtherwise"/>).
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="relativePath">The file, as it was sent.</param>
    /// <param name="path">Where it lands (<see cref="Resolve"/>).</param>
    /// <param name="whole">What was sent: how many bytes, and their hash.</param>
    /// <param name="executable">Whether it lands as a file that can be run, where the file system keeps that; null to keep what it replaces was.</param>
    /// <param name="write">Writes it into the file made beside its place.</param>
    private void Land(string root, string relativePath, string path, FileContent whole, bool? executable, Action<Stream> write)
        => UnfollowedFiles.Written(
            _fileSystem,
            Home(root),
            path,
            write,
            mode: null,
            check: back =>
            {
                var landed = new FileContent(back.Length, FileContentHash.Of(sink => back.CopyTo(sink)));

                if (landed != whole)
                {
                    throw SyncServe.ArrivedOtherwise(
                        $"'{relativePath}' did not land in '{root}' as it was sent: it was sent as {whole.Content}, "
                        + $"{ReportText.Counted(whole.Length, "byte")}, and reads back as {landed.Content}, "
                        + $"{ReportText.Counted(landed.Length, "byte")}. Nothing was put in its place.");
                }
            },
            executable);

    /// <inheritdoc/>
    /// <remarks>
    /// Written side by side (<see cref="SideBySide"/>), each landing as a file written alone does: what one costs here is mostly
    /// the system's own looks at a new file, and a first copy writes thousands. No two files of a plan are one name of the copy's. Where one
    /// cannot be written none is begun after it, and the first of them that failed is the one said. Nothing here opens a session, so
    /// the batch is here so that the far side of a connection is asked once rather than once per file, and this side answers the same
    /// question the same way.
    /// </remarks>
    public Task WriteFilesAsync(string root, IReadOnlyList<SyncFileContent> files, CancellationToken cancellationToken = default)
        => WrittenAsync(root, () => WriteFilesUnheldAsync(root, files, cancellationToken), cancellationToken);

    /// <summary>What <see cref="WriteFilesAsync"/> writes, its place held by the caller (<see cref="WrittenAsync{T}"/>).</summary>
    private Task WriteFilesUnheldAsync(
        string root,
        IReadOnlyList<SyncFileContent> files,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);

        _ = SideBySide.Each(
            files,
            file =>
            {
                WriteFileUnheld(root, file.Path, file.Contents, file.Executable, cancellationToken);
                return true;
            },
            cancellationToken);

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Kept as every piece arriving in a copy is (<see cref="ArrivingPieces"/>), in the file's directory of pieces held from
    /// the copy's root.
    /// </remarks>
    public Task WritePieceAsync(string root, string relativePath, string content, long offset, ReadOnlyMemory<byte> piece, CancellationToken cancellationToken = default)
        => WrittenAsync(root, () => WritePieceUnheldAsync(root, relativePath, content, offset, piece, cancellationToken), cancellationToken);

    /// <inheritdoc/>
    public Task<PiecesHeld> BeginPiecesAsync(string root, string relativePath, FileContent whole, int pieceBytes, CancellationToken cancellationToken = default)
        => WrittenAsync(root, () => Task.FromResult(BeginPiecesUnheld(root, relativePath, whole, pieceBytes, cancellationToken)), cancellationToken);

    /// <summary>What <see cref="BeginPiecesAsync"/> reads and removes, its place held by the caller (<see cref="WrittenAsync{T}"/>).</summary>
    private PiecesHeld BeginPiecesUnheld(string root, string relativePath, FileContent whole, int pieceBytes, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pieceBytes);
        cancellationToken.ThrowIfCancellationRequested();
        Resolve(root, relativePath);

        var held = new PiecesHeld([]);

        try
        {
            using var kept = HeldIfThere(root, PiecesOf(root, relativePath));

            if (kept is not null)
            {
                // Those of another content of the file are nobody's any longer: the one that is carried now replaces it.
                kept.Empty([RequiredContent(whole.Content)], cancellationToken);

                using var pieces = HeldIfThere(root, PiecesOf(root, relativePath, whole.Content));

                if (pieces is not null)
                {
                    held = ArrivingPieces.Held(pieces, whole.Length, pieceBytes, cancellationToken);
                }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unwritten($"The pieces of '{relativePath}' an earlier carrying left in '{root}' could not be gone on with", ex);
        }

        RefuseWithoutRoom(root, relativePath, whole.Length, Math.Min(whole.Length, (long)held.Hashes.Count * pieceBytes));

        return held;
    }

    /// <summary>
    /// Refuses a file whose pieces to come, and the whole they are then joined to beside its place, need more room than the file
    /// system has free: told before the first of them crosses, never once most of it has. A room that cannot be read refuses
    /// nothing: a write that finds none fails by name.
    /// </summary>
    private void RefuseWithoutRoom(string root, string relativePath, long length, long held)
    {
        long free;

        try
        {
            free = _fileSystem.SpaceAt(Home(root)).FreeBytes;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return;
        }

        // Never summed: two lengths near what a count of bytes holds would pass it.
        if (free - length < length - held)
        {
            throw SyncRefusals.Unwritten(
                $"'{relativePath}' could not be written to '{root}'",
                new IOException(
                    $"it holds {DiskSpace.Size(length)}, {DiskSpace.Size(held)} of them there already, and needs room for the rest and once more for "
                    + $"the whole, which is written beside its place before it is put there; {DiskSpace.Size(free)} are free"));
        }
    }

    /// <summary>The directory <paramref name="directory"/> of the copy held, or <see langword="null"/> where none is there.</summary>
    private HeldDirectory? HeldIfThere(string root, string directory) => ArrivingPieces.HeldIfThere(_fileSystem, Home(root), directory);

    /// <inheritdoc/>
    public Task<PiecesHeld> BeginHistoryAsync(string root, string? submodule, string pack, long bytes, int pieceBytes, CancellationToken cancellationToken = default)
        => WrittenAsync(root, () => BeginHistoryUnheldAsync(root, submodule, pack, bytes, pieceBytes, cancellationToken), cancellationToken);

    /// <summary>What <see cref="BeginHistoryAsync"/> reads and removes, its place held by the caller (<see cref="WrittenAsync{T}"/>).</summary>
    private Task<PiecesHeld> BeginHistoryUnheldAsync(string root, string? submodule, string pack, long bytes, int pieceBytes, CancellationToken cancellationToken)
    {
        if (submodule is null)
        {
            return GitOnTheCopyAsync(root, repository => _gitClient.HeldHistoryAsync(repository, pack, bytes, pieceBytes, cancellationToken));
        }

        // Its repository is made with the first piece of its pack: with none there, none of a pack is.
        var directory = SubmoduleDirectory(root, submodule);

        return _fileSystem.IsDirectoryOrUnlooked(Path.Combine(directory, ".git"))
            ? GitOnASubmoduleAsync(root, directory, (git, repository, within) => git.HeldHistoryAsync(repository, pack, bytes, pieceBytes, cancellationToken, within))
            : Task.FromResult(new PiecesHeld([]));
    }

    /// <summary>What <see cref="WritePieceAsync"/> writes, its place held by the caller (<see cref="WrittenAsync{T}"/>).</summary>
    private Task WritePieceUnheldAsync(string root, string relativePath, string content, long offset, ReadOnlyMemory<byte> piece, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        cancellationToken.ThrowIfCancellationRequested();

        Resolve(root, relativePath);

        try
        {
            PiecesSent(root, relativePath).Keep(
                offset,
                piece,
                hold: () =>
                {
                    // The root made first where it is not there, as every write into a copy makes it (UnfollowedFiles.MakeRoot):
                    // a pull's landing, before its first file, is a root that is not there yet.
                    UnfollowedFiles.MakeRoot(_fileSystem, Home(root));

                    return _fileSystem.Hold(Home(root), PiecesOf(root, relativePath, content), make: true);
                });
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unwritten($"A piece of '{relativePath}' could not be kept in '{root}' until the rest of it arrives", ex);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Written as every file of a copy is, whole and at once (<see cref="UnfollowedFiles"/>): the pieces copied in order into
    /// a file made new beside it, which is read back and hashed before it is renamed over what was there, so the file at its
    /// path is either what was sent or what it was before - never part of either. The pieces go once it is placed, and ones
    /// that cannot be removed then are said beside it; where it is not placed, the carrying that sent them removes them
    /// (<see cref="DropPiecesAsync"/>).
    /// </remarks>
    public Task<PiecesPlaced> PlacePiecesAsync(string root, string relativePath, FileContent whole, bool? executable, CancellationToken cancellationToken = default)
        => WrittenAsync(root, () => PlacePiecesUnheldAsync(root, relativePath, whole, executable, cancellationToken), cancellationToken);

    /// <summary>What <see cref="PlacePiecesAsync"/> writes, its place held by the caller (<see cref="WrittenAsync{T}"/>).</summary>
    private Task<PiecesPlaced> PlacePiecesUnheldAsync(string root, string relativePath, FileContent whole, bool? executable, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var path = Resolve(root, relativePath);

        try
        {
            // None where none arrived. A file where their directory is to be is no such thing: it is told as what it is.
            using (var pieces = HeldIfThere(root, PiecesOf(root, relativePath, whole.Content)))
            {
                var arrived = pieces is null ? (Names: [], Bytes: 0L) : PiecesSent(root, relativePath).Arrived(pieces);

                // Pieces that do not make the whole they were sent as arrived otherwise than they were sent: never a
                // command's failure (SyncServe.ArrivedOtherwise).
                if (pieces is null || arrived.Bytes != whole.Length)
                {
                    throw SyncServe.ArrivedOtherwise(
                        $"'{relativePath}' did not arrive whole in '{root}': {ReportText.Counted(arrived.Bytes, "byte")} of its "
                        + $"{whole.Length.ToString(CultureInfo.InvariantCulture)} did. Nothing was put in its place.");
                }

                Land(root, relativePath, path, whole, executable, stream => ArrivingPieces.Join(pieces, arrived.Names, stream));
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // As a whole file's write is (WriteFileAsync).
            throw SyncRefusals.Unwritten($"'{relativePath}' could not be put in place in '{root}' from its pieces", ex);
        }

        try
        {
            RemovePieces(root, relativePath);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // The file is in place, and nothing after that fails its placing: raised, whoever sent it would take it for a file
            // that is not there. The pieces are nothing a reader of the copy meets, and the next carrying of the file clears them.
            return Task.FromResult(new PiecesPlaced(
                $"'{relativePath}' was put in place in '{root}', and the pieces it was made from could not be removed: "
                + $"{ReportText.Sentence(ex.Message)} {SyncPieces.ClearedNext}"));
        }

        return Task.FromResult(new PiecesPlaced(LeftAside: null));
    }

    /// <inheritdoc/>
    public Task DropPiecesAsync(string root, string relativePath, CancellationToken cancellationToken = default)
        => WrittenAsync(root, () => DropPiecesUnheldAsync(root, relativePath, cancellationToken), cancellationToken);

    /// <summary>What <see cref="DropPiecesAsync"/> writes, its place held by the caller (<see cref="WrittenAsync{T}"/>).</summary>
    private Task DropPiecesUnheldAsync(string root, string relativePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            Resolve(root, relativePath);
        }
        catch (HarnessException refused) when (refused.ExitCode == HarnessExit.Refused)
        {
            // A path the copy refuses to join to its root had no piece kept: each piece's write asks it first
            // (WritePieceAsync), so there is nothing to drop, and nothing to say.
            return Task.CompletedTask;
        }

        try
        {
            RemovePieces(root, relativePath);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // A removal from the copy as any other: a held file is the machine's failure, a link on the way none.
            throw SyncRefusals.Unremoved($"The pieces of '{relativePath}' kept in '{root}' could not be removed", ex);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// The directory the pieces of <paramref name="relativePath"/> on its way into the copy at <paramref name="root"/> are
    /// kept in: named by the hash of the path as a sync spells it, so every path has a name of one length and any spelling.
    /// </summary>
    private string PiecesOf(string root, string relativePath)
        => Path.Combine(
            Home(root),
            PiecesDirectory.Replace('/', Path.DirectorySeparatorChar),
            FileContentHash.OfText(PathContainment.Forward(relativePath)));

    /// <summary>
    /// The directory of those (<see cref="PiecesOf(string, string)"/>) the pieces of one content of the file are kept in, named by
    /// that content's hash: a piece of what the file held before is never gone on from as one of what it holds now.
    /// </summary>
    private string PiecesOf(string root, string relativePath, string content) => Path.Combine(PiecesOf(root, relativePath), RequiredContent(content));

    /// <summary><paramref name="content"/>, a hash its sender took, where it is spelt as one: it names a directory here.</summary>
    private static string RequiredContent(string content)
        => FileContentHash.Spells(content)
            ? content
            : throw SyncServe.DifferentBuilds($"'{content}' is not how a file's content is named. The two ends are different builds.");

    /// <summary>The pieces of <paramref name="relativePath"/> sent to the copy at <paramref name="root"/>, as a refusal names them.</summary>
    private static ArrivingPieces PiecesSent(string root, string relativePath) => new($"'{relativePath}'", root, "file");

    /// <summary>
    /// Removes the pieces of <paramref name="relativePath"/> kept for the copy at <paramref name="root"/>, and the directories
    /// they are kept in where nothing else is left in them - the copy's harness directory among them, which a plain
    /// directory synced holds only for this; nothing where none are kept.
    /// </summary>
    private void RemovePieces(string root, string relativePath)
    {
        var home = Home(root);
        var kept = PiecesOf(root, relativePath);
        var all = Path.GetDirectoryName(kept)!;

        UnfollowedFiles.DeleteDirectory(_fileSystem, home, kept);

        if (RemovedIfEmpty(all))
        {
            RemovedIfEmpty(Path.GetDirectoryName(all)!);
        }

        // Whether nothing is left at the directory: it held nothing and was removed, or was not there.
        bool RemovedIfEmpty(string directory)
        {
            if (!_fileSystem.IsDirectoryOrUnlooked(directory))
            {
                return true;
            }

            using var above = _fileSystem.Hold(home, Path.GetDirectoryName(directory)!, make: false);

            return above.RemoveIfEmpty(Path.GetFileName(directory));
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Told apart by the copy's marker, which a copy the harness made or took over carries, and the marker goes
    /// last, after the file of its tree's origin kept beside it. A removal that stops part way - a file held open, an interruption, a kill - then leaves a directory still
    /// marked as the harness's, which asking again finishes; removed in whatever order the disk lists it, it could
    /// leave the rest of the copy unmarked, which the next request would have to leave where it is as somebody's.
    /// Renamed to its aside (<see cref="RemovalAside"/>) first, as a clean renames a leg's copy, while the copy's own lock
    /// and that of each leg copy kept in it are held off every run (<see cref="HeldByRuns"/>): a run that took one since the
    /// workers were asked about keeps the copy whole, and none starts in a copy that is going. What an earlier removal left
    /// aside goes first, by the same marker, the copy itself there or not - and is said with whatever then keeps the copy;
    /// what is aside and nothing says is the harness's, where the copy would be moved, refuses the removal before anything
    /// goes (<see cref="CopyMarkerRead.InTheWay"/>).
    /// The one thing that can outlast the marker is a directory holding nothing at all, the root among them, when
    /// its last removal fails - a process whose working directory it is holds it on Windows - and a directory that
    /// holds no file and no link is removed whatever marks it, as there is nothing in it anybody could lose.
    /// </remarks>
    public Task<CopyRemoved> RemoveCopyAsync(string root, CancellationToken cancellationToken = default)
        => Task.FromResult(RemoveCopy(root, within: null, cancellationToken));

    /// <summary>
    /// Removes the copy at <paramref name="root"/> as <see cref="RemoveCopyAsync"/> says - and, where <paramref name="within"/>
    /// is given, as a removal that holds the tree the copy lies in (<see cref="TreeHeldAsync"/>), asked within that hold: the
    /// copy's own lock is read with the record of the places of hosts' copies for the removals standing there, where that
    /// hold is kept (<see cref="Legs.LegCopies.InIt"/>).
    /// </summary>
    /// <param name="root">The copy, as the configuration spells it.</param>
    /// <param name="within">The run of the removal that holds its place; null where none holds it.</param>
    /// <param name="cancellationToken">Stops the removal between entries.</param>
    private CopyRemoved RemoveCopy(string root, RunId? within, CancellationToken cancellationToken)
    {
        var freed = new HeldFreed();
        var home = Home(root);
        var there = IsThere(root);
        var aside = RemovalAside.Of(home);

        // Both told before either is touched, what is aside first, as the removal's dry run and a listing read them.
        var earlier = IsThere(aside) ? new CopyAside(aside, Told(aside, root)) : null;
        var found = (there ? Told(home, root) : new CopyMarkerRead(Origin: null)) with { Aside = earlier };

        if (found.InTheWay is { } inTheWay)
        {
            var why = WorktreeReports.AsideInTheWay(inTheWay);

            throw new WorkerLeft(root, why, WorkerLeftAs.NotRemoved, Code: HarnessExit.Refused) { Copy = KeptCopy.Tree }.Keeps($"'{root}' was left whole: {why}");
        }

        var finished = found.AsideTaken is not null;

        if (finished)
        {
            RemoveWhole(root, aside, aside, cancellationToken, freed);
        }

        if (!there)
        {
            return finished ? new CopyRemoved(CopyRemoval.Removed, freed.Bytes) : CopyRemoval.Absent;
        }

        if (found.Removal == CopyRemoval.Removed)
        {
            if (MovedAside(root, home, aside, finished, within) is { } kept)
            {
                throw kept.Keeps($"'{root}' was left whole: {kept.Told()}");
            }

            RemoveWhole(root, aside, aside, cancellationToken, freed);
            return new CopyRemoved(CopyRemoval.Removed, freed.Bytes);
        }

        return found.Removal!.Value;
    }

    /// <summary>
    /// What a removal does with the copy at <paramref name="root"/>, one of a family kept in a tree whose claims were asked
    /// whether a run holds it (<see cref="ICopyClaims.Keeping"/>), told by its marker as it goes, as <see cref="RemoveCopyAsync"/>
    /// tells one.
    /// </summary>
    /// <param name="root">The copy, as the configuration spells it.</param>
    private CopyRemoval ClaimedRemoval(string root) => IsThere(root) ? Told(Home(root), root).Removal!.Value : CopyRemoval.Absent;

    /// <summary>
    /// Renames the copy at <paramref name="root"/> to <paramref name="aside"/> while no run holds it or a leg copy kept in it
    /// (<see cref="HeldByRuns"/>); or, nothing renamed, which of those one holds, or whose lock does not say, keeps it - by the
    /// one rule of a removal that leaves copies (<see cref="WorkersRemoval.Kept"/>), never the first asked about.
    /// </summary>
    /// <param name="root">The copy, as the configuration spells it.</param>
    /// <param name="home">The copy, as this machine spells it.</param>
    /// <param name="aside">Where it goes, beside it.</param>
    /// <param name="finished">Whether what an earlier removal of it left there was removed just now, which is said with whatever keeps the copy, as nothing else would say it.</param>
    /// <param name="within">The removal asking within its own hold of the tree the copy lies in (<see cref="TreeHeldAsync"/>); null where none does.</param>
    private WorkerLeft? MovedAside(string root, string home, string aside, bool finished, RunId? within)
    {
        var kept = new WorkersRemoval([], HeldByRuns(root, LegCopiesOf(root), () => Aside(root, home, aside, finished), within)).Kept;

        return kept is not null && finished
            ? kept with { Why = $"{kept.Why.TrimEnd('.')}; what an earlier removal of it left aside was removed before that" }
            : kept;
    }

    /// <summary>Renames the copy at <paramref name="root"/> to <paramref name="aside"/>, asked while no run can take it: whole there, or whole where it was.</summary>
    /// <param name="root">The copy, as the configuration spells it.</param>
    /// <param name="home">The copy, as this machine spells it.</param>
    /// <param name="aside">Where it goes, beside it.</param>
    /// <param name="finished">Whether what an earlier removal of it left there was removed just now, which a failure says.</param>
    private void Aside(string root, string home, string aside, bool finished = false)
    {
        var copy = Path.TrimEndingDirectorySeparator(Path.GetFullPath(home));

        try
        {
            UnfollowedFiles.Move(_fileSystem, Path.GetDirectoryName(copy)!, copy, aside, replace: false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(
                ex,
                why => $"'{root}' could not be removed: {why} Nothing of it was{(finished ? " but what an earlier removal of it left aside" : string.Empty)}, "
                    + "and asking again removes it once nothing holds it.");
        }
    }

    /// <summary>
    /// What the directory at <paramref name="directory"/>, the copy at <paramref name="root"/> or what an earlier removal of it
    /// left aside, is told to be as it is about to be removed, which says what the removal does with it
    /// (<see cref="CopyMarkerRead.Removal"/>): as a reading of it says it (<see cref="ReadMarkerAsync"/>), but that what keeps
    /// it from being told is raised.
    /// </summary>
    /// <param name="directory">The directory, as this machine spells it.</param>
    /// <param name="root">The copy, as the configuration spells it.</param>
    private CopyMarkerRead Told(string directory, string root)
    {
        SyncedCopyMarker? marker;

        try
        {
            marker = Marker(directory, root);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            // Marked as the copy whose marker cannot be read that it is, so whoever weighs the copy left weighs it as a listing
            // finds it, never by its code alone (HarnessException.MarkerUnread); raised in its place as a copy the mark's one
            // maker makes, its code, its words, the place it carries and every other mark kept.
            throw ex.TheMarkerUnread();
        }

        return OfMarker(marker, directory);
    }

    /// <summary>
    /// What <paramref name="marker"/>, read in the directory at <paramref name="directory"/> or none where there is none, says
    /// of it - and, where there is none, whether it holds nothing at all: the one telling of it, for a reading and a removal.
    /// </summary>
    /// <param name="marker">The marker, where one is there.</param>
    /// <param name="directory">The directory, as this machine spells it.</param>
    private CopyMarkerRead OfMarker(SyncedCopyMarker? marker, string directory) => marker switch
    {
        null when HoldsNothing(directory) => new CopyMarkerRead(CopyOrigin.Unmarked) { Holds = new CopyHolding(Nothing: true) },
        null => new CopyMarkerRead(CopyOrigin.Unmarked),
        { Adopted: true } => new CopyMarkerRead(CopyOrigin.TakenOver),
        _ => new CopyMarkerRead(CopyOrigin.Made),
    };

    /// <summary>
    /// Removes a copy, or what a removal of one left aside, at <paramref name="directory"/>, its marker last, so what a removal
    /// that stops leaves is still told the harness's: the one way any of them goes.
    /// </summary>
    /// <param name="directory">The directory, as this machine spells it.</param>
    /// <param name="cancellationToken">Stops the removal between entries.</param>
    /// <param name="freed">Told how many bytes each file that goes frees; null where nobody counts.</param>
    private void RemoveMarkerLast(string directory, CancellationToken cancellationToken, HeldFreed? freed = null)
    {
        // Each entry told by its name alone, through the directory held: never a path looked up again, so a
        // directory swapped for a link between the look and the listing is never followed. What is kept beside the
        // marker goes before it: left by a kill without it, it would be a directory nothing says is the harness's.
        RemoveAllBut(directory, MarkerPaths, cancellationToken, freed);

        // The marker is counted here, where it is met: it goes with the directory next, all else gone.
        RemoveAllBut(directory, [HarnessLayout.SyncedCopyMarkerRelative], cancellationToken, freed, countsKept: true);
        _fileSystem.DeleteDirectory(directory);
    }

    /// <summary>Removes the copy at <paramref name="root"/> where it lies, at <paramref name="directory"/>, its marker last.</summary>
    /// <param name="root">The copy, as the configuration spells it.</param>
    /// <param name="directory">Where it lies, as this machine spells it.</param>
    /// <param name="aside">The aside it was renamed to, which a failure names as where the rest of it is; none where it was not.</param>
    /// <param name="cancellationToken">Stops the removal between entries.</param>
    /// <param name="freed">Told how many bytes each file that goes frees; null where nobody counts.</param>
    private void RemoveWhole(string root, string directory, string? aside, CancellationToken cancellationToken, HeldFreed? freed = null)
    {
        try
        {
            RemoveMarkerLast(directory, cancellationToken, freed);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Named here, as a write's failure is, because for every host but this one the removal happens on the
            // far side and only this message comes back.
            throw KnownCauses.UnplacedInOtherWords(
                ex,
                why => $"'{root}' could not be removed whole: {why} Its marker goes last, so what is left of it{(aside is null ? string.Empty : $", at '{aside}',")} is "
                    + "still marked as the harness's copy, or holds nothing at all, and asking again removes it once "
                    + "nothing holds it.");
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Told by name, as a sync names them: what follows the main copy's own directory name and
    /// <see cref="HostCopies.WorktreeSuffix"/>. Each is weighed by its files, a link counted as itself and none
    /// walked, and a marker that cannot be read is said as that copy's, rather than ending the listing. What an earlier
    /// removal left aside is told by the name of the copy it was (<see cref="RemovalAside.Was"/>), and read with that copy,
    /// there or not; one that holds something and nothing says is the harness's, its copy gone, is nobody's copy, and is not listed.
    /// </remarks>
    public Task<IReadOnlyList<HostCopyFound>> ListCopiesAsync(string repositoryPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);

        if (Beside(repositoryPath, HostCopies.WorktreeSuffix) is not { } place)
        {
            return Task.FromResult<IReadOnlyList<HostCopyFound>>([]);
        }

        var standing = CopiesIn(place, HostCopies.IsCopyName).Select(copy => copy.Name).ToHashSet(StringComparer.Ordinal);

        // Named as the aside a copy's removal moves it to alone, never one a process of its own names: that is no copy's.
        var aside = AsidesIn(place, HostCopies.IsCopyName)
            .Select(directory => Path.GetFileName(Path.TrimEndingDirectorySeparator(directory)))
            .Where(name => RemovalAside.By(name) is null)
            .Select(name => RemovalAside.Was(name)![place.Prefix.Length..]);
        var found = new List<HostCopyFound>();

        foreach (var name in standing.Union(aside, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList())
        {
            cancellationToken.ThrowIfCancellationRequested();

            var path = place.PathOf(name);
            var home = Path.Combine(place.Directory, place.Prefix + name);
            var (read, marker) = Read(path, home, standing.Contains(name));

            if (read.Origin is null && read.AsideTaken is null && WorktreeReports.LeftFor(read) is null)
            {
                continue;
            }

            read = Weighed(read, home);

            var (bytes, unmeasured) = read.Together;

            found.Add(Found(name, path, read.Origin is null ? read.Aside!.Read : read, bytes, unmeasured, marker) with { Read = read });
        }

        return Task.FromResult<IReadOnlyList<HostCopyFound>>(found);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Read where this machine keeps the copy and named as the configuration spells it, as a listing reads it
    /// (<see cref="Read"/>): the copy and what an earlier removal of it left aside, each by its own marker, and each that
    /// carries none by whether it holds nothing at all, as a removal tells them (<see cref="RemoveCopyAsync"/>).
    /// </remarks>
    public Task<CopyMarkerRead> ReadMarkerAsync(string root, bool weigh = false, CancellationToken cancellationToken = default)
    {
        var home = Home(root);
        var read = Read(root, home, IsThere(root)).Read;

        return Task.FromResult(weigh && WorktreeReports.LeftFor(read) is null ? Weighed(read, home) : read);
    }

    /// <summary>What the marker of the copy at <paramref name="root"/> says of how it came to be, the tree it was last made from, and the machine that made it.</summary>
    /// <param name="root">The copy.</param>
    public (CopyOrigin? Origin, string? Tree, string? MadeBy) MadeFrom(string root)
    {
        var (read, marker) = Read(root, Home(root), IsThere(root));

        return (read.Origin, marker?.Tree, marker?.CreatedBy);
    }

    /// <summary>
    /// The copy at <paramref name="home"/> as a removal of it reads it, and what an earlier one left aside of it, neither
    /// weighed - with the marker of whichever of them says what the copy was made from: its own, or that of what is aside
    /// where it is gone. The one reading of a copy a host keeps, for its removal's asking, its dry run and a listing.
    /// </summary>
    /// <param name="root">The copy, as the configuration spells it.</param>
    /// <param name="home">The copy, as this machine spells it.</param>
    /// <param name="there">Whether a directory is there, as it was looked at or listed.</param>
    private (CopyMarkerRead Read, SyncedCopyMarker? Marker) Read(string root, string home, bool there)
    {
        var aside = RemovalAside.Of(home);
        var left = IsThere(aside) ? MarkerFound(aside, root) : ((CopyMarkerRead Read, SyncedCopyMarker? Marker)?)null;
        var (read, marker) = there ? MarkerFound(home, root) : (new CopyMarkerRead(Origin: null), left?.Marker);

        return (read with { Aside = left is { } earlier ? new CopyAside(aside, earlier.Read) : null }, marker);
    }

    /// <summary>
    /// <paramref name="read"/>, with what the files of the copy at <paramref name="home"/> hold, and of what is aside of it,
    /// each weighed apart and once - but one that holds nothing at all, or could not be looked in, whose look said all there
    /// is: what that look answered is never replaced by a count, which passes by what it may not read.
    /// </summary>
    /// <param name="read">The copy, as it was read.</param>
    /// <param name="home">The copy, as this machine spells it.</param>
    private CopyMarkerRead Weighed(CopyMarkerRead read, string home)
        => Held(read, home) with { Aside = read.Aside is { } aside ? new CopyAside(aside.Path, Held(aside.Read, aside.Path)) : null };

    /// <summary><paramref name="read"/>, with what the files at <paramref name="directory"/> hold, where its look did not say.</summary>
    private CopyMarkerRead Held(CopyMarkerRead read, string directory)
    {
        if (read.Origin is null || read.Holds is not null)
        {
            return read;
        }

        var (bytes, unmeasured) = Counted(directory);

        return read with { Holds = unmeasured is null ? new CopyHolding(Bytes: bytes) : new CopyHolding(Unmeasured: unmeasured) };
    }

    /// <summary>
    /// The copies kept in the slot <paramref name="slot"/> of the tree at <paramref name="tree"/> whose names
    /// <paramref name="named"/> takes - each directory <c>&lt;tree&gt;/&lt;slot&gt;/&lt;name&gt;</c> - told by name, each
    /// weighed by its files, in the order of their names. None where the tree keeps no such slot.
    /// </summary>
    /// <param name="tree">The tree the copies are of, as the configuration spells it.</param>
    /// <param name="slot">The slot: <see cref="HarnessLayout.MutationsDirectoryName"/>.</param>
    /// <param name="named">Whether a directory's name in the slot is the name of a copy to list.</param>
    /// <param name="cancellationToken">Stops the listing between copies.</param>
    public Task<IReadOnlyList<HostCopyFound>> ListInSlotAsync(string tree, string slot, Func<string, bool> named, CancellationToken cancellationToken = default)
        => Task.FromResult(Weighed(CopiesInSlot(tree, slot, named), cancellationToken));

    /// <summary>Each of <paramref name="copies"/>, kept in a tree, weighed, with what its marker says.</summary>
    private IReadOnlyList<HostCopyFound> Weighed(IReadOnlyList<(string Name, string Path, string Directory)> copies, CancellationToken cancellationToken)
    {
        var found = new List<HostCopyFound>();

        foreach (var copy in copies)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var (read, marker) = MarkerRead(copy.Directory, copy.Path);
            var (bytes, unmeasured) = Counted(copy.Directory);

            found.Add(Found(copy.Name, copy.Path, read, bytes, unmeasured, marker));
        }

        return found;
    }

    /// <summary>
    /// The copies of <paramref name="family"/> kept beside <paramref name="root"/> whose names <paramref name="named"/>
    /// takes - each directory named <c>&lt;root&gt;&lt;family&gt;&lt;name&gt;</c> - in the order of their names, none
    /// weighed: only where each is, which costs one look at the directory they are kept in. None where that is not there.
    /// </summary>
    /// <param name="root">What the copies are kept beside, as the configuration spells it.</param>
    /// <param name="family">The family's suffix.</param>
    /// <param name="named">Whether what follows the suffix in a directory's name is the name of a copy to list.</param>
    /// <returns>Each copy's name, where it is as the configuration spells it, and where it is as this machine does.</returns>
    /// <exception cref="IOException">The directory they are kept in could not be looked in.</exception>
    /// <exception cref="UnauthorizedAccessException">The directory they are kept in could not be looked in.</exception>
    public IReadOnlyList<(string Name, string Path, string Directory)> CopiesBeside(string root, string family, Func<string, bool> named)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(family);

        return CopiesIn(Beside(root, family), named);
    }

    /// <summary>
    /// The copies kept in the slot <paramref name="slot"/> of <paramref name="tree"/> whose names <paramref name="named"/>
    /// takes, in the order of their names - but none weighed.
    /// </summary>
    /// <param name="tree">The tree the copies are of, as the configuration spells it.</param>
    /// <param name="slot">The slot.</param>
    /// <param name="named">Whether a directory's name in the slot is the name of a copy to list.</param>
    /// <returns>Each copy's name, where it is as the configuration spells it, and where it is as this machine does.</returns>
    /// <exception cref="IOException">The slot could not be looked in.</exception>
    /// <exception cref="UnauthorizedAccessException">The slot could not be looked in.</exception>
    public IReadOnlyList<(string Name, string Path, string Directory)> CopiesInSlot(string tree, string slot, Func<string, bool> named)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentException.ThrowIfNullOrWhiteSpace(slot);

        return CopiesIn(InSlot(tree, slot), named);
    }

    /// <summary><see cref="CopiesInSlot(string, string, Func{string, bool})"/> of a tree of this machine's own, whose place names no home.</summary>
    /// <param name="fileSystem">Looks in the slot.</param>
    /// <param name="tree">The tree the copies are of.</param>
    /// <param name="slot">The slot.</param>
    /// <param name="named">Whether a directory's name in the slot is the name of a copy to list.</param>
    internal static IReadOnlyList<(string Name, string Path, string Directory)> CopiesInSlot(IFileSystem fileSystem, string tree, string slot, Func<string, bool> named)
        => CopiesAt(fileSystem, SlotAt(fileSystem, tree, tree, slot), named);

    /// <summary>The copies kept at <paramref name="place"/> whose names <paramref name="named"/> takes, in the order of their names; none where it is not there.</summary>
    private IReadOnlyList<(string Name, string Path, string Directory)> CopiesIn(CopyPlace? place, Func<string, bool> named) => CopiesAt(_fileSystem, place, named);

    /// <summary><see cref="CopiesIn"/>, looked for through <paramref name="fileSystem"/>.</summary>
    private static IReadOnlyList<(string Name, string Path, string Directory)> CopiesAt(IFileSystem fileSystem, CopyPlace? place, Func<string, bool> named)
    {
        ArgumentNullException.ThrowIfNull(named);

        if (place is not { } kept)
        {
            return [];
        }

        var found = new List<(string Name, string Path, string Directory)>();

        foreach (var directory in fileSystem.EnumerateDirectories(kept.Directory))
        {
            if (kept.Named(Path.GetFileName(Path.TrimEndingDirectorySeparator(directory)), named) is { } name)
            {
                found.Add((name, kept.PathOf(name), directory));
            }
        }

        return [.. found.OrderBy(copy => copy.Name, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Where a family of copies is kept on this machine: the directory, what the name of each starts with there, and
    /// where a copy kept under a name is as the configuration spells it.
    /// </summary>
    /// <param name="Directory">The directory the copies are in, as this machine spells it.</param>
    /// <param name="Prefix">What the name of each starts with, before the name it is kept under.</param>
    /// <param name="PathOf">Where the copy kept under a name is, as the configuration spells it.</param>
    /// <param name="IsSlot">Whether the place is a slot of a tree (<see cref="InSlot"/>), whose copies its removal empties it of.</param>
    private sealed record CopyPlace(string Directory, string Prefix, Func<string, string> PathOf, bool IsSlot = false)
    {
        /// <summary>
        /// The name the copy in the directory there named <paramref name="leaf"/> is kept under, where it is one of the family
        /// <paramref name="named"/> takes the names of: what follows <see cref="Prefix"/>; <see langword="null"/> otherwise.
        /// </summary>
        /// <param name="leaf">The directory's own name.</param>
        /// <param name="named">Whether a name is that of a copy of the family.</param>
        public string? Named(string leaf, Func<string, bool> named) => NamedAfter(Prefix, leaf, named);

        /// <summary>
        /// Whether the directory named <paramref name="leaf"/> in a place whose copies' names follow <paramref name="prefix"/> is
        /// the family's: a copy of it (<see cref="Named"/>), or what an unfinished removal of one left aside
        /// (<see cref="RemovalAside.Was"/>) - the one rule of which entries of a place a family claims, for its listing
        /// (<see cref="CopiesIn"/>, <see cref="AsidesIn"/>) and for the walk that leaves them to it (<see cref="HostCopiesIn"/>).
        /// </summary>
        /// <param name="prefix">What the name of each copy there starts with: nothing, in a slot (<see cref="InSlot"/>).</param>
        /// <param name="leaf">The directory's own name.</param>
        /// <param name="named">Whether a name is that of a copy of the family.</param>
        public static bool Claims(string prefix, string leaf, Func<string, bool> named)
            => NamedAfter(prefix, leaf, named) is not null || (RemovalAside.Was(leaf) is { } was && NamedAfter(prefix, was, named) is not null);

        /// <summary>What <see cref="Named"/> says, of a place whose copies' names follow <paramref name="prefix"/>.</summary>
        private static string? NamedAfter(string prefix, string leaf, Func<string, bool> named)
            => leaf.Length > prefix.Length && leaf.StartsWith(prefix, StringComparison.Ordinal) && named(leaf[prefix.Length..]) ? leaf[prefix.Length..] : null;
    }

    /// <summary>
    /// Where the copies of <paramref name="family"/> beside <paramref name="root"/> are kept: the directory the root is in,
    /// each named with the root's own name followed by the family's suffix. Or <see langword="null"/> where that directory
    /// is not there, which keeps none; one that could not be looked at is given, so its listing raises what kept it
    /// (<see cref="LookedFiles.IsDirectoryOrUnlooked"/>).
    /// </summary>
    /// <param name="root">What the copies are kept beside.</param>
    /// <param name="family">The family's suffix.</param>
    private CopyPlace? Beside(string root, string family)
    {
        var main = Path.TrimEndingDirectorySeparator(Home(root));
        var parent = Path.GetDirectoryName(main);

        return string.IsNullOrEmpty(parent) || !_fileSystem.IsDirectoryOrUnlooked(parent)
            ? null
            : new CopyPlace(parent, Path.GetFileName(main) + family, name => HostCopies.InFamily(root, family, name));
    }

    /// <summary>
    /// Where the copies kept in the slot <paramref name="slot"/> of <paramref name="tree"/> are: the slot, each named as
    /// it is kept. Or <see langword="null"/> where the tree keeps no such slot, which holds none; one that could not be
    /// looked at is given, so its listing raises what kept it (<see cref="LookedFiles.IsDirectoryOrUnlooked"/>).
    /// </summary>
    /// <param name="tree">The tree the copies are of.</param>
    /// <param name="slot">The slot.</param>
    private CopyPlace? InSlot(string tree, string slot) => SlotAt(_fileSystem, Home(tree), tree, slot);

    /// <summary><see cref="InSlot"/> of <paramref name="tree"/>, which this machine spells <paramref name="at"/>.</summary>
    private static CopyPlace? SlotAt(IFileSystem fileSystem, string at, string tree, string slot)
    {
        var directory = Path.Combine(at, slot);

        return fileSystem.IsDirectoryOrUnlooked(directory)
            ? new CopyPlace(directory, string.Empty, name => HarnessLayout.InSlot(tree, slot, name), IsSlot: true)
            : null;
    }

    /// <summary>Why a copy a removal was stopped in was left - a worker, a leg copy, a host's copy of a tree - as its line says it.</summary>
    internal const string StoppedPartWay = "its removal was stopped part way, and asking again finishes it";

    /// <inheritdoc/>
    /// <remarks>
    /// <para>
    /// Each worker is removed as a copy is, by its marker, so one a removal stopped in is still the harness's to remove
    /// when asked again. What a removal left aside (<see cref="RemovalAside"/>) was a worker a sync made, renamed with
    /// nothing sweeping in it, and goes whatever it still holds. Only the tree's own slot is looked in - its .m -
    /// and that of each copy kept in its .legs, told by its name alone
    /// (<see cref="LegCopiesOf"/>), whatever its own marker says or fails to say: nothing of
    /// the harness's is kept beside a tree, and a sweep another machine sent here works in a copy of its own kept there
    /// (<see cref="Legs.LegWorkload.CopyOnHosts"/>), with its workers in it - so a removal of the tree meets each of them,
    /// and the claim on one a live sweep holds keeps it.
    /// </para>
    /// <para>
    /// Everything is listed before anything goes, so a listing that fails has removed nothing - and is raised naming
    /// the directory that could not be looked in, as a failure of the harness's, since for every host but this one only
    /// that message comes back; and from then on each worker answers for itself. One that cannot be removed - something
    /// holds a file of it, its marker cannot be read by now - is left, saying why, and the others still go; and a removal
    /// stopped before every worker was dealt with answers with what it had done rather than throwing it away, since a
    /// worker gone is one nothing else would say went - whether an interruption stopped it
    /// (<see cref="WorkersRemoval.Interrupted"/>) or a place the walk could not see past
    /// (<see cref="WorkersRemoval.Untold"/>), raised as it came where nothing had gone before it.
    /// </para>
    /// <para>
    /// The runs are asked about first (<see cref="HeldByRuns"/>): where one works in the tree or in a leg copy of it, or
    /// whether one does cannot be told, that is the whole answer, and no worker is looked for.
    /// </para>
    /// </remarks>
    public async Task<WorkersRemoval> RemoveWorkersAsync(string root, bool measureOnly = false, CancellationToken cancellationToken = default)
    {
        var legs = LegCopiesOf(root);

        if (HeldByRuns(root, legs) is { Count: > 0 } held)
        {
            return new WorkersRemoval([], held) { Measured = measureOnly };
        }

        // Listed before anything goes, and the workers of the tree and of each copy with them, in one removal: so a listing
        // that fails - a copy's slot among them - has removed nothing, and nothing that went goes unsaid.
        return await RemoveInAsync([.. new[] { root }.Concat(legs).Select(tree => PlaceInSlot(tree, HarnessLayout.MutationsDirectoryName))], _claims, measureOnly, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The tree at <paramref name="root"/> and each of <paramref name="legs"/>, the leg copies kept in it, that a run holds in
    /// that copy's own lock (<see cref="Legs.LegCopies.InIt"/>), or whose lock does not say whether one does - each left
    /// for that, in the order asked. What another machine's command runs here runs in the copy it was sent, holds it there
    /// alone, and goes on when the connection, or the command that sent it, has ended: the machine asking for the removal
    /// has no hold of that run's to meet. None in a tree that is not there.
    /// </summary>
    /// <param name="root">The tree.</param>
    /// <param name="legs">The leg copies kept in it, as <see cref="LegCopiesOf"/> lists them.</param>
    /// <param name="whileFree">
    /// Done where no run holds any of them, before one can take any: every lock is asked in one question
    /// (<see cref="RunLock.AskEach"/>), each while the others are held off every run, their files - the record of the places of
    /// hosts' copies they are read with among them, read once for them all - always in the lock's one order, and none asked
    /// inside the window of another.
    /// </param>
    /// <param name="within">
    /// The removal asking within its own hold of the tree, which keeps nothing from it, though each lock asked is read with
    /// the record of the places of hosts' copies that hold is kept in (<see cref="Legs.LegCopies.InIt"/>); null where none does.
    /// </param>
    private IReadOnlyList<WorkerLeft> HeldByRuns(string root, IReadOnlyList<string> legs, Action? whileFree = null, RunId? within = null)
    {
        if (!_fileSystem.IsDirectoryOrUnlooked(Home(root)))
        {
            return [];
        }

        (string Copy, KeptCopy Kept)[] asked = [(root, KeptCopy.Tree), .. legs.Select(leg => (leg, KeptCopy.Leg))];
        IReadOnlyList<LockAsked> questions = [.. asked.Select(one => Legs.LegCopies.InIt(Home(one.Copy), within))];
        var held = _runLock.AskEach(questions, whileFree);
        var left = new List<WorkerLeft>();

        for (var at = 0; at < asked.Length; at++)
        {
            var (copy, kept) = asked[at];

            if (held[at].Untold is { } untold)
            {
                // What kept this one's lock from being told leaves it alone; a place the walk could not see past is no answer
                // of the removal's, and is raised as every untold place is.
                if (!KnownCauses.Unplaced(untold))
                {
                    ExceptionDispatchInfo.Throw(untold);
                }

                left.Add(WorkerLeft.Untold(copy, untold) with { Copy = kept });
            }
            else if (held[at].Said is { } holder)
            {
                left.Add(new WorkerLeft(copy, Legs.LegCopies.SaidHeld(holder), WorkerLeftAs.Held) { Copy = kept, Asked = questions[at] });
            }
        }

        return left;
    }

    /// <summary>
    /// The copies kept in the .legs of the tree at <paramref name="tree"/>, for the workers kept in each, where they are as
    /// the configuration spells them: each by its name alone, never weighed and its own marker never asked. A worker in one
    /// is told by its own marker and its own claim, so a copy no sync made, or whose marker cannot be read, hides none of
    /// them - a live sweep's, which a removal of the tree would take from under it, among them.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <exception cref="HarnessException">Its .legs could not be looked in, which is named.</exception>
    private IReadOnlyList<string> LegCopiesOf(string tree)
    {
        try
        {
            return [.. CopiesInSlot(tree, HarnessLayout.LegsDirectoryName, Legs.LegCopies.IsKey).Select(copy => copy.Path)];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw WorktreeInspector.CouldNotBeLookedIn(Path.Combine(Home(tree), HarnessLayout.LegsDirectoryName), ex);
        }
    }

    /// <summary>
    /// Removes the mutation workers kept in the tree at <paramref name="root"/> alone, as <see cref="RemoveWorkersAsync"/>
    /// removes them - listed before any goes - not those in the copies kept
    /// in its .legs: for a removal that removes each of those copies whole, under the lock a sweep in one holds it by,
    /// rather than removing the tree's copy whole.
    /// </summary>
    /// <param name="root">The tree.</param>
    /// <param name="measureOnly">Whether to say what would be removed, and what left, and remove nothing.</param>
    /// <param name="cancellationToken">Stops the removal between workers.</param>
    public Task<WorkersRemoval> RemoveWorkersInTreeAsync(string root, bool measureOnly = false, CancellationToken cancellationToken = default)
        => RemoveInAsync([PlaceInSlot(root, HarnessLayout.MutationsDirectoryName)], _claims, measureOnly, cancellationToken);

    /// <summary>
    /// Removes the copies hosts keep that lie in the tree at <paramref name="tree"/> (<see cref="HostCopiesIn"/>) - a host's
    /// repositoryPath may name a directory in a tree of this machine, and a run another machine sent works in its copy there,
    /// holding it in the copy's own lock alone - each as a host removes one (<see cref="RemoveCopyAsync"/>): moved aside while
    /// neither its own lock nor that of a leg copy kept in it is held, its marker last. Asked only to measure, it removes none,
    /// and says each that would go, with what it holds, and each that would be left, with why: a run holds it or a leg copy in
    /// it, or whether one does cannot be told (<see cref="HeldByRuns"/>); its marker cannot be read, or something that is not
    /// the harness's is where it would be moved (<see cref="WorktreeReports.LeftFor"/>); or its files cannot be counted, as a
    /// removal of copies kept in a tree says what went (<see cref="WorkerLeft.Uncounted"/>) - asked in that one order, its files
    /// weighed last, by the removal and its dry run alike, so one a run holds is said held whatever else would keep it, and one
    /// the removal would find nothing of is said nothing of. One the harness took over, or that
    /// nothing says the harness made, is said, and left. Each copy left is of its family (<see cref="KeptCopy.Host"/>), and
    /// the rest go on.
    /// </summary>
    /// <param name="tree">The tree, as this machine spells it.</param>
    /// <param name="measureOnly">Whether to say what would be removed, and what left, and remove nothing.</param>
    /// <param name="cancellationToken">
    /// Stops the walk that finds them between any two directories, nothing removed, and the removal between copies: answered
    /// as an interruption either way (<see cref="WorkersRemoval.Interrupted"/>).
    /// </param>
    /// <exception cref="HarnessException">
    /// A directory of the tree could not be looked in, or a volume is mounted on one, which is named; nothing was removed.
    /// </exception>
    public Task<WorkersRemoval> RemoveHostCopiesInTreeAsync(string tree, bool measureOnly = false, CancellationToken cancellationToken = default)
        => Task.FromResult(RemoveHostCopiesInTree(tree, measureOnly, holding: null, cancellationToken));

    /// <summary>
    /// Removes the copies hosts keep that lie in the tree at <paramref name="tree"/>, as
    /// <see cref="RemoveHostCopiesInTreeAsync(string, bool, CancellationToken)"/> does, for a removal of the tree that holds
    /// the tree itself until it has gone: taken by <paramref name="run"/> as the removal of everything in it
    /// (<see cref="RunLock.RemovalCommand"/>), in the record of the places of hosts' copies, before any copy kept in it is
    /// looked for (<see cref="TreeHeldAsync"/>) - so whatever would write a copy anywhere in it from then on, one the walk finds
    /// or one a sync first makes after it, is refused naming the removal (<see cref="WrittenAsync{T}"/>), and so is a run's
    /// take of the own lock of any copy in it (<see cref="RunLock.TryAcquireEachAsync"/>). Where a sync's
    /// write or another removal holds a place in it, the tree is not held, and no copy is removed: each whose place is held
    /// is left held by what holds it, and every other left whole, unreached, held by what holds the removal off
    /// (<see cref="WorkersRemoval.HeldOff"/>) - for nothing holds its place then, and a write into it would go on beside its
    /// removal. The tree is kept so, forced or not, and whatever the walk for the copies then meets: nothing is removed
    /// whatever it would have found, so what it met is said beside what holds the removal off, never in its place.
    /// </summary>
    /// <param name="tree">The tree, as this machine spells it.</param>
    /// <param name="run">The removal's run.</param>
    /// <param name="taken">What the run's hold of the tree came to (<see cref="TreeHeldAsync"/>), taken before this is asked.</param>
    /// <param name="cancellationToken">As <see cref="RemoveHostCopiesInTreeAsync(string, bool, CancellationToken)"/> says.</param>
    /// <exception cref="HarnessException">As <see cref="RemoveHostCopiesInTreeAsync(string, bool, CancellationToken)"/> says, where nothing holds the removal off.</exception>
    public Task<WorkersRemoval> RemoveHostCopiesInTreeAsync(string tree, RunId run, TreeTaken taken, CancellationToken cancellationToken = default)
        => Task.FromResult(RemoveHostCopiesInTree(tree, measureOnly: false, (run, taken), cancellationToken));

    /// <summary>The one removal of the copies hosts keep in a tree, held or not (<see cref="RemoveHostCopiesInTreeAsync(string, RunId, TreeTaken, CancellationToken)"/>).</summary>
    private WorkersRemoval RemoveHostCopiesInTree(string tree, bool measureOnly, (RunId Run, TreeTaken Took)? holding, CancellationToken cancellationToken)
    {
        var removed = new List<WorkerRemoved>();
        var left = new List<WorkerLeft>();

        // Each left as a copy of its family, with what it holds where nothing is removed.
        void Leave(WorkerLeft copy, CopyHolding? holds = null) => left.Add(copy with { Copy = KeptCopy.Host, Holds = measureOnly ? holds : null });

        // Every entry the walk claimed for a copy, found before any goes, so a walk that is refused or stopped has removed nothing.
        IReadOnlyList<string> claimed = [];

        // What the removal's hold of the tree came to, taken before anything in it was looked for, so nothing the walk misses is
        // made in it meanwhile; and whether what holds a place in the tree holds the removal off, so that it reaches no copy
        // (WorkersRemoval.HeldOff).
        var tookTree = holding?.Took ?? default;
        var heldOff = tookTree.Holder is not null;
        var placesUntold = false;

        try
        {
            IReadOnlyList<string> roots = [];
            Exception? unwalked = null;

            try
            {
                (roots, claimed, _) = HostCopiesWalked(tree, floor: [], passesMounts: false, cancellationToken);
            }
            catch (Exception ex) when (heldOff && (KnownCauses.FileFailureOrUntoldPlace(ex) || KnownCauses.Answerable(ex)))
            {
                // Nothing is removed whatever the walk would have found: said beside what holds the removal off.
                unwalked = ex;
            }

            // Who holds the place of each, where the tree is not held - a sync's write into it, or another removal: asked of the
            // record once for all of them, as a removal's dry run asks it. The tree held, none is asked.
            var (placed, unasked) = PlacesHeld(roots, holding?.Run, tookTree);

            placesUntold = unasked is not null;

            // The tree's hold not taken, by the one rule of a hold that cannot be: each copy found is left untold, as who holds
            // its place cannot be told; with none found, whoever removes the tree says it goes unheld (TreeTaken.Untaken).

            // The first copy whose place is held, found once: what letting the record go met is said beside its line alone.
            var first = FirstHeld(placed);

            // What holds a place in the tree holds the removal off - the tree's hold held off, or, where nothing is taken, a
            // copy's place held, which would hold that hold off - so it reaches no copy: a force never takes another's hold.
            heldOff |= first >= 0;

            // What held the tree off, where no copy found names it - a copy a sync is making that holds no marker yet - keeps it.
            if (tookTree.Holder is { } holder && first < 0)
            {
                Leave(PlaceHeldBy(holder.Tree, holder.By, tookTree.Met, unwalked));
            }

            // Each copy held off unreached names what holds the removal off, as the tree's hold or the first copy's place answered it.
            var holdingOff = heldOff ? tookTree.Holder?.By ?? placed[first]!.Value : default;

            for (var at = 0; at < roots.Count; at++)
            {
                var root = roots[at];

                cancellationToken.ThrowIfCancellationRequested();

                // Whether its place is held cannot be told: left in the code of why, by the one maker of that line.
                if (unasked is not null)
                {
                    Leave(WorkerLeft.Untold(root, unasked));
                    continue;
                }

                // Its place held by a sync's write into it, or another removal: kept, held, as a run in it keeps it.
                if (placed.Count > 0 && placed[at] is { } placedBy)
                {
                    // What letting the record go met as the tree's hold was held off is said beside the first such line, once.
                    Leave(PlaceHeldBy(root, placedBy, at == first ? tookTree.Met : null));
                    continue;
                }

                // The removal held off: left whole, unreached, held by what holds it off.
                if (heldOff)
                {
                    Leave(Unreached(root, tree, holdingOff));
                    continue;
                }

                // Read as a host's removal and its dry run read it (ReadMarkerAsync): one that cannot be looked at is left in the
                // code of why, and the rest go on.
                CopyMarkerRead read;
                CopyMarkerRead weighed;
                WorkerLeft? keeping;

                try
                {
                    read = Read(root, Home(root), IsThere(root)).Read;

                    // What keeps it, in the one order a removal of copies kept in a tree asks it (WorkerLeft.Keeping): a run in it or
                    // in a leg copy kept in it, or whether one is that cannot be told; then what was read of it, unweighed, as a
                    // host's dry run reads it (WorktreeReports.LeftFor); and only then its files, weighed with what is aside of it
                    // (CopyMarkerRead.Together) - for its size where it would go, and said with it where it is left.
                    keeping = HeldIn(root, holding?.Run) ?? (WorktreeReports.LeftFor(read) is { } unread ? new WorkerLeft(root, unread.Why, WorkerLeftAs.NotRemoved, Code: unread.Code) : null);
                    weighed = keeping is null || measureOnly ? Weighed(read, Home(root)) : read;
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
                {
                    Leave(new WorkerLeft(root, ex.Message, WorkerLeftAs.NotRemoved, Code: KnownCauses.CodeOfWhatStopped(ex)));
                    continue;
                }

                var (bytes, unmeasured) = weighed.Together;
                CopyHolding holds = unmeasured is null ? new(Bytes: bytes) : new(Unmeasured: unmeasured);

                if (keeping is not null)
                {
                    Leave(keeping, holds);
                    continue;
                }

                if (unmeasured is not null)
                {
                    Leave(WorkerLeft.Uncounted(root, unmeasured), holds);
                    continue;
                }

                if (measureOnly)
                {
                    // As its removal deals with what it finds there, the copy and what an earlier removal left aside of it, by the one
                    // reading of both that a host's dry run says them by (CopyMarkerRead.Removal, CopyMarkerRead.AsideTaken): nothing
                    // there is nothing said, and one the harness did not make is left as whose it is.
                    switch (read.Removal, read.AsideTaken)
                    {
                        case (CopyRemoval.Absent, null):
                            break;

                        case (CopyRemoval.Absent or CopyRemoval.Removed, _):
                            removed.Add(new WorkerRemoved(root, bytes!.Value));
                            break;

                        default:
                            Leave(new WorkerLeft(root, WorktreeReports.Origin(read.Origin!.Value), WorkerLeftAs.Somebodys), holds);
                            break;
                    }

                    continue;
                }

                CopyRemoval removal;

                try
                {
                    removal = RemoveCopy(root, holding?.Run, cancellationToken).As;
                }
                catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
                {
                    // Its marker goes last, so what is left of it is still the harness's to remove.
                    Leave(WorkerLeft.PartWay(root, ex));
                    throw;
                }
                catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.KeptBy is { } kept)
                {
                    Leave(Of(root, kept));
                    continue;
                }
                catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.MarkerUnread)
                {
                    Leave(new WorkerLeft(root, WorktreeReports.MarkerUnread(ex.Cause), WorkerLeftAs.NotRemoved, Code: ex.ExitCode));
                    continue;
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
                {
                    Leave(new WorkerLeft(root, ex.Message, WorkerLeftAs.NotRemoved, Code: KnownCauses.CodeOfWhatStopped(ex)));
                    continue;
                }

                if (removal is CopyRemoval.Adopted or CopyRemoval.NotACopy)
                {
                    Leave(new WorkerLeft(root, WorktreeReports.Origin(removal == CopyRemoval.Adopted ? CopyOrigin.TakenOver : CopyOrigin.Unmarked), WorkerLeftAs.Somebodys));
                }
                else if (removal == CopyRemoval.Removed)
                {
                    removed.Add(new WorkerRemoved(root, bytes!.Value));
                }
            }
        }
        catch (Exception ex) when (EndedPartWay(ex, removed, left, measureOnly, cancellationToken, claimed) is { } ended)
        {
            return ended;
        }

        return new WorkersRemoval(removed, left) { Measured = measureOnly, Found = claimed, HeldOff = heldOff, PlacesUntold = placesUntold };

        // What keeps the copy at root from its removal, as that removal asks it, held off nothing: a run in it or in a leg copy
        // kept in it, or whether one is that cannot be told - the one ranking of them (WorkersRemoval.Kept) - or null; asked
        // within the removal's own hold of the tree, which the record of the places each lock is read with keeps.
        WorkerLeft? HeldIn(string root, RunId? within)
        {
            try
            {
                return new WorkersRemoval([], HeldByRuns(root, LegCopiesOf(root), within: within)).Kept is { } kept ? Of(root, kept) : null;
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                return WorkerLeft.Untold(root, ex);
            }
        }

        // What keeps the copy at root - the copy itself, a leg copy kept in it, or what is aside of it - said as what keeps it.
        static WorkerLeft Of(string root, WorkerLeft kept) => kept with { Path = root, Why = KeptCopyLine.Keeping(kept) };
    }

    /// <summary>
    /// Holds the tree at <paramref name="tree"/> for <paramref name="run"/> as the removal of everything in it
    /// (<see cref="RunLock.RemovalCommand"/>, taken whole), in the record of the places of hosts' copies - never in
    /// the tree or a copy in it, so nothing is written there (<see cref="RunLock.TryHoldPlaceAsync"/>) - its hold added to
    /// <paramref name="handles"/>, given up with the removal's other holds once the tree has gone or its removal has ended:
    /// what would write a copy anywhere in it meanwhile is refused (<see cref="WrittenAsync{T}"/>), and so is a run's take of
    /// the own lock of a copy in it. Answers whether it was taken; where not, what holds it off - a sync's write into a copy in
    /// it, or another removal, with the tree that holds, and what letting the record go then met, for the line that names the
    /// holder to say beside it, never in its place - or why it could not be taken, for each copy found to be left untold.
    /// </summary>
    /// <param name="tree">The tree, as this machine spells it.</param>
    /// <param name="run">The removal's run.</param>
    /// <param name="handles">Where the hold taken is added.</param>
    /// <param name="cancellationToken">Stops the take.</param>
    public async Task<TreeTaken> TreeHeldAsync(string tree, RunId run, ICollection<RunLockHandle> handles, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentNullException.ThrowIfNull(handles);

        LoneLockAttempt took;

        try
        {
            took = await _runLock.TryHoldPlaceAsync(
                Legs.LegCopies.Whole(tree, RunLock.RemovalCommand) with { RunId = run },
                said => $"the copies hosts keep in '{tree}' are removed without holding it, which nothing holds and the disk has no room to record: {said} "
                    + "A sync that writes in it meanwhile is not held off.",
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            return new(Held: false, Holder: null, Untaken: ex);
        }

        // Who holds it could not be told where the disk had no room to record the hold: each copy found is left untold.
        if (took.Untold is { } untold)
        {
            return new(Held: false, Holder: null, Untaken: untold);
        }

        // Nothing holds it, and the disk had no room to record the hold: removed as one held, with no hold to give up - and
        // nothing held off meanwhile, as the warning says.
        if (took.Unrecorded is not null)
        {
            return new(Held: true, Holder: null, Untaken: null);
        }

        if (took.Asked.Handle is not { } handle)
        {
            // Carried as a question within the removal's own hold, as every copy's place is asked (PlaceRequest).
            var question = took.Question! with { Request = took.Question!.Request with { Within = run } };

            return new(Held: false, Holder: (took.Asked.Holder!.Tree, new PlaceHeld(took.Asked.HeldBy!, question)), Untaken: null) { Met = took.Met };
        }

        handles.Add(handle);
        return new(Held: true, Holder: null, Untaken: null);
    }

    /// <summary>
    /// Who holds the place of each of <paramref name="roots"/> - a sync's write into it, or another removal - asked of each
    /// record they are held in once for all (<see cref="RunLock.PlacesHeldBy"/>), within <paramref name="within"/>'s own holds,
    /// as a removal and its dry run alike ask it; none is asked where the removal holds the tree they lie in, its take having
    /// met whatever held a place there, or goes on unheld on a full disk, who holds it asked then and answered nobody. Or why that cannot be told - the record does not read, or the tree's hold could not be
    /// taken - for each to be left untold by the one maker of that line (<see cref="WorkerLeft.Untold"/>).
    /// </summary>
    private (IReadOnlyList<PlaceHeld?> Placed, Exception? Unasked) PlacesHeld(IReadOnlyList<string> roots, RunId? within, TreeTaken tree)
    {
        // A hold of the tree that could not be taken is answered first, copies or none, so it is never dropped unsaid.
        if (tree.Untaken is { } untaken)
        {
            return ([], untaken);
        }

        if (tree.Held || roots.Count == 0)
        {
            return ([], null);
        }

        try
        {
            return (_runLock.PlacesHeldBy([.. roots.Select(root => PlaceRequest(root, within))]), null);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return ([], ex);
        }
    }

    /// <summary>
    /// The copy at <paramref name="root"/>, kept as what holds its place holds it (<paramref name="held"/>, as the record says
    /// it), carrying the question it answered (<see cref="PlaceHeld.Asked"/>), so its holder is named from it after; and
    /// what letting the record go met as the hold was asked (<paramref name="met"/>), said beside the holder in its own words
    /// (<see cref="KnownCauses.Then"/>), never in its place - the copy is held, whatever else was met, the walk that found no
    /// copy to name among it. The one maker of the line.
    /// </summary>
    private static WorkerLeft PlaceHeldBy(string root, PlaceHeld held, params Exception?[] met)
        => new(
            root,
            met.OfType<Exception>().Aggregate(Legs.LegCopies.SaidHeld(held.Said), (said, one) => KnownCauses.Then(said, KnownCauses.Words(one))),
            WorkerLeftAs.Held) { Copy = KeptCopy.Tree, Asked = held.Asked };

    /// <summary>
    /// The copy at <paramref name="root"/>, left whole and unreached by the removal of the copies in <paramref name="tree"/>,
    /// which what holds a place in the tree holds off (<paramref name="holding"/>, as the record says it): held, as that hold
    /// holds it, carrying the question it answered (<see cref="PlaceHeld.Asked"/>), so its holder is named from it after -
    /// never removed under another's hold, forced or not. The one maker of the line.
    /// </summary>
    private static WorkerLeft Unreached(string root, string tree, PlaceHeld holding)
        => new(root, $"it was not reached, as what holds a place in '{tree}' holds the removal of the copies hosts keep in it off - {holding.Said}", WorkerLeftAs.Held) { Copy = KeptCopy.Tree, Asked = holding.Asked };

    /// <summary>
    /// Where the first held place among <paramref name="placed"/> is (<see cref="PlacesHeld"/>), or -1 where none is: looked for
    /// once, so every copy after it is weighed in a step of its own.
    /// </summary>
    private static int FirstHeld(IReadOnlyList<PlaceHeld?> placed)
    {
        for (var at = 0; at < placed.Count; at++)
        {
            if (placed[at] is not null)
            {
                return at;
            }
        }

        return -1;
    }

    /// <summary>
    /// What a removal of the copy at <paramref name="root"/> asks for its place, within <paramref name="within"/>'s own hold, as
    /// this system spells it: the copy taken whole, as the removal it is (<see cref="PlacesHeld"/>).
    /// </summary>
    private LockRequest PlaceRequest(string root, RunId? within)
        => Legs.LegCopies.Whole(Home(root), RunLock.RemovalCommand) with { Within = within };

    /// <summary>
    /// Does <paramref name="write"/> into the copy at <paramref name="root"/> holding its place as a sync's write does - the
    /// copy taken whole under the sync's command (<see cref="Legs.LegCopies.Whole"/>, <see cref="SyncService.CommandName"/>)
    /// in the record of the system whose files the copy lies on, under that record's mutex, never in the copy
    /// (<see cref="RunLock.TryHoldPlaceAsync"/>) - and gives the hold up as the write ends: the one door of every write a sync
    /// makes into a copy, one request of it from another machine or one call of it here alike. A write and a removal holding
    /// the place exclude each other: a removal's take meets the write as it meets any holder, and a write whose place a removal
    /// holds is refused (<see cref="HarnessExit.Refused"/>) naming that removal, with nothing written; one another write holds,
    /// naming that one - told apart by the take's own holder (<see cref="RunLock.Removes"/>), never by reading the record again,
    /// and what letting the record go met raised beside the refusal (<see cref="KnownCauses.BesideFailure"/>), never in its
    /// place. Per write, never per sync: between two writes a removal may take the place, and the sync's next write
    /// is refused so - what it had made goes with what is being removed. No write is made within another: each door's body
    /// writes unheld (its <c>Unheld</c> twin), never through another door.
    /// </summary>
    /// <param name="root">The copy, as the configuration spells it.</param>
    /// <param name="write">The write.</param>
    /// <param name="cancellationToken">Stops the take of the place.</param>
    /// <exception cref="HarnessException">
    /// The place is held, or its record cannot be named (<see cref="HarnessExit.Refused"/>, <see cref="RunLock.TryHoldPlaceAsync"/>);
    /// or the record could not be read or written - save for want of room on the disk where nothing holds the place, which is
    /// warned and written unheld.
    /// </exception>
    private async Task<T> WrittenAsync<T>(string root, Func<Task<T>> write, CancellationToken cancellationToken)
    {
        var home = Home(root);
        var took = await _runLock.TryHoldPlaceAsync(
            Legs.LegCopies.Whole(home, SyncService.CommandName),
            said => $"'{root}' is written without holding its place, which nothing holds and the disk has no room to record: {said} "
                + "A removal of it meanwhile is not held off.",
            cancellationToken).ConfigureAwait(false);

        if (took.Untold is { } untold)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(untold);
        }

        // Nothing holds the place, and the disk had no room to record the hold, warned: written unheld - a sync's deletes free room.
        if (took.Unrecorded is not null)
        {
            return await write().ConfigureAwait(false);
        }

        if (took.Asked.Handle is not { } handle)
        {
            var refused = RunLock.Removes(took.Asked.Holder!)
                ? BeingRemoved(root, took.Asked.HeldBy!)
                : new HarnessException(HarnessExit.Refused, $"'{root}' is being written by another sync, so this one does not write into it: {took.Asked.HeldBy} Nothing was written; sync again once it has ended.");

            throw KnownCauses.BesideFailure(refused, took.Met);
        }

        return await RunLockHandle.WhileHeldAsync([handle], write, static (_, met) => throw met).ConfigureAwait(false);
    }

    /// <inheritdoc cref="WrittenAsync{T}(string, Func{Task{T}}, CancellationToken)"/>
    private Task WrittenAsync(string root, Func<Task> write, CancellationToken cancellationToken)
        => WrittenAsync(
            root,
            async () =>
            {
                await write().ConfigureAwait(false);
                return true;
            },
            cancellationToken);

    /// <summary>The refusal of a write into the copy at <paramref name="root"/>, whose place <paramref name="removing"/> holds.</summary>
    private static HarnessException BeingRemoved(string root, string removing)
        => new(HarnessExit.Refused, $"'{root}' is being removed, so the repository copy is not made there again: {removing} Nothing was written; sync again once that removal has ended.");

    /// <summary>
    /// The copies hosts keep that lie in the tree at <paramref name="tree"/>, each where it is, in the order of their paths:
    /// found by one walk of the tree held as itself (<see cref="HeldDirectory.WalkWhere(HeldDirectory, Func{HeldDirectory, HeldName, string, bool}, CancellationToken)"/>),
    /// each directory looked in once - every directory carrying a copy's marker a copy, and what an unfinished removal of one
    /// left aside its copy's, each looked in no further, so nothing kept in a copy is walked - linear in the directories of the
    /// tree outside its copies. The copies of the families removed apart, kept in the tree's own slots
    /// (<see cref="HarnessLayout.MutationsDirectoryName"/>,
    /// <see cref="HarnessLayout.LegsDirectoryName"/>), are theirs - each entry of a slot its family claims
    /// (<see cref="SlotFamily"/>, <see cref="CopyPlace.Claims"/>) - and a repository's own records (<c>.git</c>) hold no copy:
    /// neither is walked, while every other entry of a slot is walked as the tree is, so a host's copy kept there is found as
    /// every other is; nor is a link -
    /// a Windows junction or a directory link among them, met as the link it is and never followed - whose removal with the
    /// tree is of the link alone, nor what a process of its own moved aside, which it alone removes. A volume mounted in the
    /// tree is never gone into (<see cref="HeldDirectory.BelowToEmpty(HeldName)"/>, <see cref="HeldDirectory.MountsAVolume"/>):
    /// the walk is refused there, naming it as the mounted volume it is, before any copy is dealt with - as a slot a volume is
    /// mounted on is (<see cref="RefuseAMountOn"/>). A tree that is not there - a worktree gone already, whose deletion still
    /// asks what is kept in it - holds none, as a slot that is not there keeps none.
    /// </summary>
    /// <param name="tree">The tree, as this machine spells it.</param>
    /// <param name="cancellationToken">Stops the walk between entries, so between every two directories.</param>
    /// <exception cref="HarnessException">
    /// A directory of the tree could not be looked in, or a volume is mounted on one, which is named; nothing was removed.
    /// </exception>
    /// <exception cref="OperationCanceledException">It was stopped; nothing was removed.</exception>
    /// <returns>
    /// Every directory entry the walk claims for a copy, each where it is, in the order of their paths: each copy, and each
    /// directory it stopped at that is aside of one - an unfinished removal's, and what a process of its own moved aside alike.
    /// </returns>
    /// <remarks>
    /// The one finding of them: the removal of them deals with what it finds (<see cref="RemoveHostCopiesInTreeAsync(string, bool, CancellationToken)"/>),
    /// and every reader of what a tree holds of its own leaves out every entry the walk claims (<see cref="WorkersRemoval.Found"/>)
    /// - a worktree's deletion's checks, and every read an agent's fold makes of what its worktree changes - as no work of the
    /// tree's: a copy, and what a removal of one left aside, which its family removes.
    /// </remarks>
    public IReadOnlyList<string> HostCopiesIn(string tree, CancellationToken cancellationToken)
        => HostCopiesWalked(tree, floor: [], passesMounts: false, cancellationToken).Claimed;

    /// <summary>
    /// What <see cref="HostCopiesIn"/> claims in the tree at <paramref name="tree"/>, off
    /// <paramref name="floor"/>: what the floor covers is never moved between trees (<see cref="TreeFloor"/>), so nothing there
    /// is left out of a move and none of it is walked - the worktrees root of the main checkout above all, each tree there
    /// read as its own. For a read of what the main checkout hands an agent (<see cref="Orchestration.AgentFold.HandableAsync"/>), which a
    /// copy kept in it is no work of. A volume mounted in it is passed over as a link is - never gone into, claimed or
    /// refused, wherever it is mounted, on the floor or off it, one this user may not open among them: a read that removes
    /// nothing has nothing on it to keep safe. Each passed over off the floor is answered, as nothing on one is ever handed:
    /// every list of what the main tree hands leaves out what lies there (<see cref="Orchestration.AgentFold.MovedAsync"/>).
    /// </summary>
    /// <param name="tree">The tree, as this machine spells it.</param>
    /// <param name="floor">The paths of the tree never moved between trees, as <see cref="TreeFloor.OfAgentMoves"/> gives them.</param>
    /// <param name="cancellationToken">As <see cref="HostCopiesIn"/> says.</param>
    /// <exception cref="HarnessException">A directory of the tree off the floor could not be looked in, which is named.</exception>
    /// <exception cref="OperationCanceledException">As <see cref="HostCopiesIn"/> says.</exception>
    /// <returns>Every directory entry the walk claims for a copy, as <see cref="HostCopiesIn"/> answers them; and each mount it passed over.</returns>
    public (IReadOnlyList<string> Claimed, MountsPassed Mounts) HostCopiesInOff(string tree, IReadOnlyList<string> floor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(floor);

        var walked = HostCopiesWalked(tree, floor, passesMounts: true, cancellationToken);

        return (walked.Claimed, new MountsPassed(walked.Mounts, _platform.PathComparer()));
    }

    /// <summary>
    /// The one walk of <see cref="HostCopiesIn"/>: the copies it finds, for their removal to deal with - each copy, and the copy
    /// an unfinished removal's aside is of - and every directory entry it claims for one, as <see cref="HostCopiesIn"/> answers;
    /// and, where mounts are passed over, each it passed, relative to the tree.
    /// </summary>
    /// <param name="tree">The tree, as this machine spells it.</param>
    /// <param name="floor">What of the tree is not walked (<see cref="HostCopiesInOff"/>); none where empty.</param>
    /// <param name="passesMounts">
    /// Whether a volume mounted in the tree is passed over as a link is, never gone into, claimed or refused - the caller's
    /// policy: a read of what the main checkout hands an agent passes it (<see cref="HostCopiesInOff"/>), and a removal of
    /// the copies, and every read of what it would remove, refuses it.
    /// </param>
    /// <param name="cancellationToken">As <see cref="HostCopiesIn"/> says.</param>
    /// <exception cref="HarnessException">As <see cref="HostCopiesIn"/> says, a mount refused only where it is not passed.</exception>
    /// <exception cref="OperationCanceledException">As <see cref="HostCopiesIn"/> says.</exception>
    private (IReadOnlyList<string> Copies, IReadOnlyList<string> Claimed, IReadOnlyList<string> Mounts) HostCopiesWalked(string tree, IReadOnlyList<string> floor, bool passesMounts, CancellationToken cancellationToken)
    {
        var found = new HashSet<string>(_platform.PathComparer());
        var claimed = new HashSet<string>(_platform.PathComparer());
        var mounts = new List<string>();

        // What ended the walk at an entry it was asked whether to enter, which ends it at the next step: nothing past it is entered.
        HarnessException? refused = null;
        HeldDirectory held;

        try
        {
            held = _fileSystem.Hold(tree, tree, make: false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // A tree gone holds no copy, as a slot that is not there keeps none. What stands at its place is asked, as a file
            // there, or a link to nothing, is opened no better than nothing is and is no tree gone.
            if (ex is FileNotFoundException or DirectoryNotFoundException && _fileSystem.KindOf(tree) == PathKind.None)
            {
                return ([], [], []);
            }

            throw WorktreeInspector.CouldNotBeLookedIn(tree, ex);
        }

        try
        {
            foreach (var step in HeldDirectory.WalkWhere(held, Enters, listed: null, again: () => _fileSystem.Hold(tree, tree, make: false), cancellationToken))
            {
                var path = Path.Combine(tree, step.Relative, step.Entry.Said);

                switch (step.Kind)
                {
                    // Put in its place since it was listed, a link or nothing, or gone while the walk was below it: none of it is walked.
                    case HeldWalkKind.Fell when step.Why is LinkOnTheWayException or DirectoryNotFoundException or HeldAboveGoneException:
                        break;

                    case HeldWalkKind.Fell or HeldWalkKind.Unread:
                        refused ??= WorktreeInspector.CouldNotBeLookedIn(path, step.Why!);
                        break;

                    // A link is met as itself and never followed; one that mounts a volume is refused as that mount, where
                    // mounts are not passed over - and only then is it asked.
                    case HeldWalkKind.Met when refused is null && !passesMounts && step.Entry.Kind == PathKind.Link:
                        refused = MountedAt(step.Directory, step.Entry, path);
                        break;

                    // Passed over, a link that mounts a volume is told from any other: nothing on a volume is handed.
                    case HeldWalkKind.Met when passesMounts && step.Entry.Kind == PathKind.Link && Mounts(step.Directory, step.Entry):
                        mounts.Add(Path.Combine(step.Relative, step.Entry.Said));
                        break;
                }

                if (refused is not null)
                {
                    throw refused;
                }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw WorktreeInspector.CouldNotBeLookedIn(tree, ex);
        }

        return refused is null ? ([.. found.Order(StringComparer.Ordinal)], [.. claimed.Order(StringComparer.Ordinal)], mounts) : throw refused;

        // The refusal of the link entry of directory, at path, where it mounts a volume, or where what it is cannot be told; null otherwise.
        static HarnessException? MountedAt(HeldDirectory directory, HeldName entry, string path)
        {
            try
            {
                return directory.MountsAVolume(entry) ? WorktreeInspector.CouldNotBeLookedIn(path, JunctionRemovalException.Mounted(path, [])) : null;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return WorktreeInspector.CouldNotBeLookedIn(path, ex);
            }
        }

        // Whether the link entry of directory mounts a volume: one that cannot be read is met as the link it is.
        static bool Mounts(HeldDirectory directory, HeldName entry)
        {
            try
            {
                return directory.MountsAVolume(entry);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return false;
            }
        }

        // Whether a volume is mounted on the directory entry of parent, which could not be opened, told without opening it to
        // read; where that cannot be told either, it is taken for none, and refused for what kept it from being opened.
        static bool MountedUnopened(HeldDirectory parent, HeldName entry)
        {
            try
            {
                return parent.IsMountedUnopened(entry);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return false;
            }
        }

        // Whether the walk goes into the directory entry of parent: never into .git, what a top slot's family claims, what the
        // floor asked of covers, a copy or what is aside of one - each copy found as it is met - nor into a volume mounted
        // there, which ends the walk.
        bool Enters(HeldDirectory parent, HeldName entry, string relative)
        {
            var name = entry.Said;

            if (refused is not null
                || name == ".git"
                || (SlotFamily(relative) is { } family && CopyPlace.Claims(string.Empty, name, family))
                || (floor.Count > 0 && TreeFloor.Covers(floor, PathContainment.Forward(Path.Combine(relative, name)))))
            {
                return false;
            }

            var path = Path.Combine(tree, relative, name);

            try
            {
                using var below = parent.BelowToEmpty(entry);

                if (!HarnessLayout.HoldsACopysMarker(below))
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is LinkOnTheWayException or DirectoryNotFoundException)
            {
                // A link, or nothing there since it was listed: none of it is walked.
                return false;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // A volume mounted there where mounts are passed over, one this user may not open among them: none of it is walked.
                if (passesMounts && (ex is JunctionRemovalException { IsMount: true } || MountedUnopened(parent, entry)))
                {
                    mounts.Add(Path.Combine(relative, name));
                    return false;
                }

                refused = WorktreeInspector.CouldNotBeLookedIn(path, ex);
                return false;
            }

            // Each entry stopped at is claimed as it lies; a copy, and the copy an unfinished removal's aside is of, are found.
            claimed.Add(path);

            if (RemovalAside.Was(name) is not { } was)
            {
                found.Add(path);
            }
            else if (RemovalAside.By(name) is null)
            {
                found.Add(Path.Combine(tree, relative, was));
            }

            return false;
        }
    }

    /// <summary>
    /// The names the family kept in the top slot <paramref name="relative"/> of a tree takes as its copies' - the mutation
    /// workers' in <see cref="HarnessLayout.MutationsDirectoryName"/>,
    /// by this transport's claims (<see cref="RemoveWorkersInTreeAsync"/>), the leg copies' in
    /// <see cref="HarnessLayout.LegsDirectoryName"/> (<see cref="Legs.LegCopies.IsKey"/>, <see cref="LegCopiesOf"/>) - as their
    /// removals list them; <see langword="null"/> for any other directory of the tree, relative to it.
    /// </summary>
    /// <param name="relative">The directory, relative to the tree.</param>
    private Func<string, bool>? SlotFamily(string relative) => relative switch
    {
        HarnessLayout.MutationsDirectoryName => _claims.Names,
        HarnessLayout.LegsDirectoryName => Legs.LegCopies.IsKey,
        _ => null,
    };

    /// <summary>
    /// Removes the copies kept in the slot <paramref name="slot"/> of the tree at <paramref name="tree"/>, with what an
    /// unfinished removal of one left aside - or, asked only to measure, says what it would remove and what it would
    /// leave, and removes nothing. The one removal there is of copies kept in a tree, whichever slot they are in:
    /// <see cref="RemoveWorkersInTreeAsync"/> is this, of the mutation workers, by the claims the transport was built with.
    /// </summary>
    /// <param name="tree">The tree the copies are of.</param>
    /// <param name="slot">The slot they are kept in: <see cref="HarnessLayout.MutationsDirectoryName"/>.</param>
    /// <param name="claims">The family's claims: what a copy of it is named, which run holds one, and how that is said.</param>
    /// <param name="measureOnly">Whether to say what would be removed, and what left, and remove nothing.</param>
    /// <param name="cancellationToken">Stops the removal between copies.</param>
    public Task<WorkersRemoval> RemoveInSlotAsync(string tree, string slot, ICopyClaims claims, bool measureOnly = false, CancellationToken cancellationToken = default)
        => RemoveInAsync([PlaceInSlot(tree, slot)], claims, measureOnly, cancellationToken);

    /// <summary>
    /// Removes what unfinished removals of the copies kept in the slot <paramref name="slot"/> of the tree at
    /// <paramref name="tree"/> left aside - of those whose names <paramref name="named"/> takes, and no copy - as
    /// <see cref="RemoveInSlotAsync"/> removes them with the copies: for a removal of single copies of a family, which a
    /// listing of them never finds aside.
    /// </summary>
    /// <param name="tree">The tree the copies are of.</param>
    /// <param name="slot">The slot they are kept in.</param>
    /// <param name="claims">The family's claims, which say what a copy of it is called.</param>
    /// <param name="named">Whether a name in the slot is the name of a copy whose aside goes.</param>
    /// <param name="cancellationToken">Stops the removal between them.</param>
    public Task<WorkersRemoval> RemoveAsidesInSlotAsync(string tree, string slot, ICopyClaims claims, Func<string, bool> named, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(named);

        // None there is the answer without the slot looked at as one to empty.
        return AsidesInSlot(tree, slot, named).Count == 0
            ? Task.FromResult(WorkersRemoval.None)
            : RemoveInAsync([PlaceInSlot(tree, slot)], claims, measureOnly: false, cancellationToken, asidesOf: named);
    }

    /// <summary>Where the copies kept in the slot <paramref name="slot"/> of <paramref name="tree"/> are, with the directory a listing that fails names.</summary>
    private (CopyPlace? Place, string LookedIn) PlaceInSlot(string tree, string slot) => (InSlot(tree, slot), Path.Combine(Home(tree), slot));

    /// <summary>
    /// Refuses <paramref name="place"/>, where copies are kept, where it is a slot of a tree a volume is mounted on
    /// (<see cref="HeldDirectory.BelowToEmpty(string)"/>): every copy on it - a mutation worker among them - is on that
    /// volume, and is neither removed nor measured, nothing of the removal done, since every place is looked at before any
    /// copy goes. A slot that is a link is listed through, as before; one gone since holds none.
    /// </summary>
    /// <exception cref="JunctionRemovalException">A volume is mounted on the slot; nothing on it has been touched.</exception>
    private void RefuseAMountOn(CopyPlace? place)
    {
        if (place is not { IsSlot: true } slot)
        {
            return;
        }

        var directory = Path.TrimEndingDirectorySeparator(slot.Directory);
        var tree = Path.GetDirectoryName(directory)!;

        try
        {
            using var held = _fileSystem.Hold(tree, tree, make: false);
            using var below = held.BelowToEmpty(Path.GetFileName(directory));
        }
        catch (Exception ex) when (ex is LinkOnTheWayException or DirectoryNotFoundException)
        {
            // No mount refused where the slot is a link, or not there by now: what the listing then finds is what it removes.
        }
    }

    /// <summary>
    /// Removes the copies kept at each of <paramref name="places"/> whose names <paramref name="claims"/> takes, with what
    /// an unfinished removal of one left aside - or measures them: the one removal of copies kept together, wherever that
    /// is. Every place is listed before any copy goes, so a listing that fails has removed nothing. A copy a run takes under a
    /// lock (<see cref="ILockedCopyClaims"/>) is moved aside while that lock holds every run off it, and removed there,
    /// so a run sent to it since it was asked about works in a copy of its own, never in one that is going: every copy of the
    /// place asked, and each free one moved, in one window (<see cref="ILockedCopyClaims.KeepingEach"/>), then each removed where
    /// it was moved - one moved that a stop kept from being removed said as left part way; what an earlier
    /// removal left aside of such a family goes first, as each copy is moved where it lies.
    /// </summary>
    /// <param name="places">
    /// Where they are kept - each <see langword="null"/> where that is not there, which keeps none - with the directory, as
    /// a listing that fails names it.
    /// </param>
    /// <param name="claims">The family's claims: what a copy of it is named, which run holds one, and how that is said.</param>
    /// <param name="measureOnly">Whether to say what would be removed, and what left, and remove nothing.</param>
    /// <param name="cancellationToken">Stops the removal between copies.</param>
    /// <param name="asidesOf">
    /// Where given, only what unfinished removals of the copies whose names it takes left aside is removed, and no copy
    /// (<see cref="RemoveAsidesInSlotAsync"/>).
    /// </param>
    private async Task<WorkersRemoval> RemoveInAsync(
        IReadOnlyList<(CopyPlace? Place, string LookedIn)> places,
        ICopyClaims claims,
        bool measureOnly,
        CancellationToken cancellationToken,
        Func<string, bool>? asidesOf = null)
    {
        ArgumentNullException.ThrowIfNull(claims);

        var removed = new List<WorkerRemoved>();
        var left = new List<WorkerLeft>();

        // Each copy left says which family's it is, from the family's own claims, and, where nothing is removed, what it holds.
        void Leave(WorkerLeft copy, Func<CopyHolding>? holds = null) => left.Add(copy with { Copy = claims.Copy, Holds = measureOnly ? holds?.Invoke() : null });

        // In the code of what left it so, as the copy it is kept in is for the same failure: a file the system would not let
        // go a file failure the harness met, a refusal raised its own.
        void LeaveFailed(string copy, Exception ex) => Leave(new WorkerLeft(copy, ex.Message, WorkerLeftAs.NotRemoved, Code: KnownCauses.CodeOfWhatStopped(ex)));

        // Whether any copy was moved aside: gone from its place then, removed or not.
        var movedAside = false;

        try
        {
            var copies = new List<HostCopyFound>();
            var asides = new List<string>();

            foreach (var (place, lookedIn) in places)
            {
                try
                {
                    RefuseAMountOn(place);

                    if (asidesOf is null)
                    {
                        copies.AddRange(Weighed(CopiesIn(place, claims.Names), cancellationToken));
                    }

                    asides.AddRange(AsidesIn(place, asidesOf ?? claims.Names));
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    throw WorktreeInspector.CouldNotBeLookedIn(lookedIn, ex);
                }
            }

            var locked = claims as ILockedCopyClaims;

            if (locked is not null)
            {
                RemoveAsides();
            }

            // Asked about where this machine keeps each copy, which is where the sweep that holds a worker claimed it: the path the
            // caller spelt may start from a home only this machine expands, and names another file as it stands.
            IReadOnlyList<HostCopyFound> made = [.. copies.Where(copy => copy.Origin == CopyOrigin.Made)];
            IReadOnlyList<HostCopyFound> homes = [.. made.Select(copy => copy with { Path = Home(copy.Path) })];
            var moved = new (CopyRemoval? Removal, Exception? Failed)[made.Count];

            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<WorkerLeft?>? keepings = null;
            var next = 0;

            try
            {
                keepings = locked?.KeepingEach(homes, measureOnly ? null : MoveOutOfTheWay);

                foreach (var copy in copies)
                {
                    RemoveOne(copy);
                }
            }
            catch (Exception ex) when (locked is not null && keepings is null && !measureOnly && removed.Count > 0 && KnownCauses.Unplaced(ex))
            {
                // What every copy is asked of could not be read once what an earlier removal left aside had gone: said once, on
                // the first copy, beside what went, no copy moved. Met before any went, or asked only to measure, it is raised,
                // and ends the removal.
                Leave(WorkerLeft.Untold(made[0].Path, ex));
                return new WorkersRemoval(removed, left);
            }
            catch (Exception ex)
            {
                // Those moved aside that nothing removed by then are left there, their markers still in them, for the next
                // removal to take first: each said, where whatever ends this one is answered beside what went.
                for (; next < made.Count; next++)
                {
                    if (moved[next].Removal == CopyRemoval.Removed)
                    {
                        Leave(WorkerLeft.PartWay(made[next].Path, ex));
                    }
                }

                throw;
            }

            if (locked is null)
            {
                RemoveAsides();
            }

            // Moves the copy out of a run's way where its marker still says it may go; one met by a failure is left as that says
            // it, and the rest still go. Once the removal is stopped no more are moved.
            void MoveOutOfTheWay(int at)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                try
                {
                    var removal = ClaimedRemoval(made[at].Path);

                    if (removal == CopyRemoval.Removed)
                    {
                        Aside(made[at].Path, homes[at].Path, RemovalAside.Of(homes[at].Path));
                        movedAside = true;
                    }

                    moved[at] = (removal, null);
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
                {
                    moved[at] = (null, ex);
                }
            }

            void RemoveOne(HostCopyFound copy)
            {
                cancellationToken.ThrowIfCancellationRequested();

                CopyHolding Holds() => new(copy.Bytes, copy.Unmeasured);

                if (copy.Origin != CopyOrigin.Made)
                {
                    // One whose marker cannot be read is not told from one a sync made: left as not removed, in the code of
                    // what kept its marker from being read, which keeps its tree until it can be told, where somebody's keeps
                    // nothing.
                    Leave(
                        copy.Origin == CopyOrigin.Unreadable
                            ? new WorkerLeft(copy.Path, WorktreeReports.Origin(copy), WorkerLeftAs.NotRemoved, Code: copy.ProblemCode)
                            : new WorkerLeft(copy.Path, WorktreeReports.Origin(copy), WorkerLeftAs.Somebodys),
                        Holds);
                    return;
                }

                var at = next++;
                var kept = homes[at].Path;
                var moves = locked is not null && !measureOnly;
                var (removal, failed) = moved[at];

                if (failed is not null)
                {
                    LeaveFailed(copy.Path, failed);
                    return;
                }

                if ((keepings is null ? claims.Keeping(homes[at]) : keepings[at]) is { } keeping)
                {
                    // Its own problem, or a run's: the copies that went before it are still said, and the rest still asked about.
                    Leave(keeping with { Path = copy.Path, Why = keeping.As == WorkerLeftAs.Held ? claims.SaidHeld(keeping.Why) : keeping.Why }, Holds);
                    return;
                }

                // Counted, or it was left above.
                var held = copy.Bytes!.Value;

                if (measureOnly)
                {
                    removed.Add(new WorkerRemoved(copy.Path, held));
                    return;
                }

                try
                {
                    removal ??= ClaimedRemoval(copy.Path);

                    if (removal == CopyRemoval.Removed)
                    {
                        var movedTo = moves ? RemovalAside.Of(kept) : null;

                        RemoveWhole(copy.Path, movedTo ?? kept, movedTo, cancellationToken);
                    }
                }
                catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
                {
                    // Its marker goes last, so what is left of it is still the harness's to remove.
                    Leave(WorkerLeft.PartWay(copy.Path, ex));
                    throw;
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
                {
                    LeaveFailed(copy.Path, ex);
                    return;
                }
                catch (Exception ex) when (moves && removal == CopyRemoval.Removed)
                {
                    // A place the walk could not see past, which ends the removal: this copy is gone from its place by then.
                    Leave(WorkerLeft.PartWay(copy.Path, ex));
                    throw;
                }

                switch (removal)
                {
                    // Its marker is read again as it is removed, and may say otherwise by then: a directory left where
                    // it is is said as that, never as removed, and the claim on it stays.
                    case CopyRemoval.Adopted or CopyRemoval.NotACopy:
                        var origin = removal == CopyRemoval.Adopted ? CopyOrigin.TakenOver : CopyOrigin.Unmarked;

                        Leave(new WorkerLeft(copy.Path, WorktreeReports.Origin(new HostCopyFound(copy.Name, copy.Path, origin, held)), WorkerLeftAs.Somebodys));
                        break;

                    // Gone by now: another command took it meanwhile, and says so. This one took nothing of it.
                    case CopyRemoval.Absent:
                        claims.Forget(kept);
                        break;

                    default:
                        claims.Forget(kept);
                        removed.Add(new WorkerRemoved(copy.Path, held));
                        break;
                }
            }

            // What earlier removals of the copies left aside, each for itself.
            void RemoveAsides()
            {
                foreach (var aside in asides)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    long bytes;

                    try
                    {
                        bytes = _fileSystem.DirectorySize(aside);

                        if (!measureOnly)
                        {
                            RemoveMarkerLast(aside, cancellationToken);
                        }
                    }
                    catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
                    {
                        Leave(WorkerLeft.PartWay(aside, ex));
                        throw;
                    }
                    catch (Exception ex) when (KnownCauses.FileFailure(ex))
                    {
                        Leave(WorkerLeft.Aside(aside, measureOnly, ex), () => new(Unmeasured: Uncounted(ex)));
                        continue;
                    }

                    removed.Add(new WorkerRemoved(aside, bytes));
                }
            }
        }
        catch (Exception ex) when (EndedPartWay(ex, removed, left, measureOnly, cancellationToken, aside: movedAside) is { } ended)
        {
            return ended;
        }

        return new WorkersRemoval(removed, left) { Measured = measureOnly };
    }

    /// <summary>
    /// What a removal of the copies kept in a tree answers where <paramref name="met"/> ends it part way, or null where it is
    /// raised as it came: the one owner of it, for every family. Stopped, it says which went, and which were left, as an
    /// interruption. A place whose end cannot be told, met once something had gone - removed, or moved aside from its place - is
    /// answered beside what went and what was left part way (<see cref="WorkersRemoval.Untold"/>), which nothing else would ever
    /// say, for whoever asked to say it and end on the
    /// place; met before anything went, or asked only to measure, it is raised as it came.
    /// </summary>
    /// <param name="met">What ended the removal.</param>
    /// <param name="removed">What went before it.</param>
    /// <param name="left">What was left before it.</param>
    /// <param name="measureOnly">Whether the removal was asked only to measure.</param>
    /// <param name="cancellationToken">The stop an interruption is told by.</param>
    /// <param name="found">The copies the removal found before it ended, where it is one of the copies hosts keep in a tree (<see cref="WorkersRemoval.Found"/>).</param>
    /// <param name="aside">Whether a copy was moved aside from its place, each not removed among <paramref name="left"/>.</param>
    private static WorkersRemoval? EndedPartWay(
        Exception met,
        List<WorkerRemoved> removed,
        List<WorkerLeft> left,
        bool measureOnly,
        CancellationToken cancellationToken,
        IReadOnlyList<string>? found = null,
        bool aside = false)
    {
        if (met is OperationCanceledException && cancellationToken.IsCancellationRequested)
        {
            return new WorkersRemoval(removed, left) { Interrupted = true, Measured = measureOnly, Found = found ?? [] };
        }

        return !measureOnly && (removed.Count > 0 || aside) && KnownCauses.MeaningAmong(met) is { Defect: false, Untold: { } place }
            ? new WorkersRemoval(removed, left) { Untold = UntoldPlace.Of(place), Found = found ?? [] }
            : null;
    }

    /// <summary>
    /// What an unfinished removal of the copies kept in the slot <paramref name="slot"/> of <paramref name="tree"/> left
    /// aside: each directory in the slot named as the aside (<see cref="RemovalAside"/>) of a copy whose name
    /// <paramref name="named"/> takes, in the order of their names. Told by name alone, as nothing else is left to tell
    /// one by: so only what is spelt as a copy of the slot's is one, and a directory named any other way is nobody's to
    /// remove.
    /// </summary>
    /// <param name="tree">The tree the copies are of.</param>
    /// <param name="slot">The slot.</param>
    /// <param name="named">Whether a name in the slot is the name of a copy the caller removes.</param>
    public IReadOnlyList<string> AsidesInSlot(string tree, string slot, Func<string, bool> named)
        => AsidesIn(InSlot(tree, slot), named);

    /// <summary>
    /// What an unfinished removal of the copies kept at <paramref name="place"/> left aside, as
    /// <see cref="AsidesInSlot"/> finds them in a slot: each directory there named as the aside of a copy of the place
    /// whose name <paramref name="named"/> takes, in the order of their names.
    /// </summary>
    private IReadOnlyList<string> AsidesIn(CopyPlace? place, Func<string, bool> named)
    {
        ArgumentNullException.ThrowIfNull(named);

        if (place is not { } kept)
        {
            return [];
        }

        return
        [
            .. _fileSystem.EnumerateDirectories(kept.Directory)
                .Where(directory => RemovalAside.Was(Path.GetFileName(Path.TrimEndingDirectorySeparator(directory))) is { } was
                    && kept.Named(was, named) is not null)
                .Order(StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// A copy as a listing says it. One whose files cannot be counted is found with why, as its own problem
    /// (<see cref="HostCopyFound.Unmeasured"/>), so it ends no listing of the others.
    /// </summary>
    /// <param name="name">The name it is kept under.</param>
    /// <param name="path">Where it is, as the configuration spells it.</param>
    /// <param name="read">What its marker says.</param>
    /// <param name="bytes">What its files hold, where they were counted.</param>
    /// <param name="unmeasured">Why they were not, where they were not.</param>
    /// <param name="marker">Its marker, where it reads.</param>
    private static HostCopyFound Found(string name, string path, CopyMarkerRead read, long? bytes, CopyUnmeasured? unmeasured, SyncedCopyMarker? marker)
        => new(name, path, read.Origin!.Value, bytes, read.ProblemCode, read.Problem, unmeasured)
        {
            CreatedBy = marker?.CreatedBy,
            CreatedUtc = marker?.CreatedUtc,
            Tree = marker?.Tree,
            Place = marker?.Place,
        };

    /// <summary>
    /// What the files of the copy at <paramref name="directory"/> hold, or why they could not be counted, as that copy's own
    /// problem: the one count of a copy, for a listing and one weighed alone (<see cref="ReadMarkerAsync"/>). A place the way
    /// to it cannot be told past is raised, as every listing raises it.
    /// </summary>
    /// <param name="directory">Where it is, as this machine spells it.</param>
    private (long? Bytes, CopyUnmeasured? Unmeasured) Counted(string directory)
    {
        try
        {
            return (_fileSystem.DirectorySize(directory), null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return (null, Uncounted(ex));
        }
    }

    /// <summary>Why a copy could not be looked in, or its files counted, in the code of <paramref name="failure"/>, which kept them from being.</summary>
    /// <param name="failure">What the look met.</param>
    private static CopyUnmeasured Uncounted(Exception failure) => new(KnownCauses.UnplacedCode(failure), failure.Message);

    /// <summary>
    /// What the marker of the copy at <paramref name="directory"/> says of it, and the marker where it reads: read where this
    /// machine keeps it, and named, where it cannot be read, as the configuration spells the copy - the one reading of a
    /// copy's marker as found, for a copy a host keeps (<see cref="MarkerFound"/>) and one kept in a tree, so both say it in
    /// the same words - and nothing of whether one with none holds anything.
    /// </summary>
    /// <param name="directory">Where it is, as this machine spells it.</param>
    /// <param name="path">Where it is, as the configuration spells it.</param>
    private (CopyMarkerRead Read, SyncedCopyMarker? Marker) MarkerRead(string directory, string path)
    {
        try
        {
            return Marker(directory, path) switch
            {
                null => (new CopyMarkerRead(CopyOrigin.Unmarked), null),
                var marker => (new CopyMarkerRead(marker.Adopted ? CopyOrigin.TakenOver : CopyOrigin.Made), marker),
            };
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return (new CopyMarkerRead(CopyOrigin.Unreadable, ex.ExitCode, ex.Message), null);
        }
    }

    /// <summary>
    /// What the marker of the copy at <paramref name="directory"/> says of it (<see cref="MarkerRead"/>), and, where none is in
    /// it, whether it holds nothing at all, which a removal takes: one that cannot be looked in is said with why, which is
    /// never that its files could not be counted.
    /// </summary>
    /// <param name="directory">Where it is, as this machine spells it.</param>
    /// <param name="path">Where the copy is, as the configuration spells it.</param>
    private (CopyMarkerRead Read, SyncedCopyMarker? Marker) MarkerFound(string directory, string path)
    {
        var found = MarkerRead(directory, path);

        if (found.Read.Origin != CopyOrigin.Unmarked)
        {
            return found;
        }

        try
        {
            return (OfMarker(null, directory), null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return (found.Read with { Holds = new CopyHolding(Unlooked: Uncounted(ex)) }, null);
        }
    }

    /// <summary>Whether <paramref name="directory"/> holds no file and no link, at any depth.</summary>
    /// <param name="directory">The directory.</param>
    private bool HoldsNothing(string directory)
        => !_fileSystem.EnumerateFiles(directory, recursive: true).Any() && !_fileSystem.EnumerateDirectoryLinks(directory).Any();

    /// <summary>
    /// Removes everything in the copy at <paramref name="home"/> but what <paramref name="kept"/> names
    /// (<see cref="MarkerPaths"/>), held open from the directory it is in (<see cref="IFileSystem.Hold"/>): the copy's root
    /// opened as itself, nothing where it is not a directory - a link at it is removed as itself after.
    /// </summary>
    /// <param name="home">The copy's root.</param>
    /// <param name="kept">The files in it to keep, relative to it with forward separators.</param>
    /// <param name="cancellationToken">Stops the removal between entries.</param>
    /// <param name="freed">Told how many bytes each file that goes frees; null where nobody counts.</param>
    /// <param name="countsKept">Whether what is kept is told to <paramref name="freed"/> as well, as whoever asks removes it next.</param>
    private void RemoveAllBut(string home, IReadOnlyList<string> kept, CancellationToken cancellationToken, HeldFreed? freed = null, bool countsKept = false)
    {
        HeldDirectory held;

        try
        {
            held = _fileSystem.Hold(Path.GetDirectoryName(home) ?? home, home, make: false);
        }
        catch (Exception ex) when (ex is LinkOnTheWayException or DirectoryNotFoundException)
        {
            return;
        }

        using (held)
        {
            RemoveAllBut(held, kept, cancellationToken, freed, countsKept);
        }
    }

    /// <summary>
    /// Removes everything in <paramref name="directory"/> but the entries <paramref name="kept"/> names, which stay whole, and
    /// the directories on their way, emptied of all else in turn - each listed, gone into and removed through the directory
    /// held (<see cref="HeldDirectory"/>), never by a path looked up again: one that is a link, or a junction, or is swapped
    /// for one after it was listed, is never entered (<see cref="HeldDirectory.BelowToEmpty(HeldName)"/> refuses it) and is removed as
    /// itself, as every other entry is (<see cref="HeldDirectory.DeleteDirectory(HeldName, CancellationToken, HeldFreed?)"/>), so nothing
    /// past a link is ever deleted; and one a volume is mounted on is never gone into, as no removal goes into one: refused,
    /// naming it, with nothing on that volume removed.
    /// </summary>
    /// <param name="directory">The directory to empty, held.</param>
    /// <param name="kept">The entries in it to keep, relative to it with forward separators.</param>
    /// <param name="cancellationToken">Stops the removal between entries.</param>
    /// <exception cref="JunctionRemovalException">A volume is mounted on a directory on the way to what is kept; nothing on it was removed.</exception>
    /// <param name="freed">Told how many bytes each file that goes frees; null where nobody counts.</param>
    /// <param name="countsKept">Whether what is kept is told to it as well.</param>
    private void RemoveAllBut(HeldDirectory directory, IReadOnlyList<string> kept, CancellationToken cancellationToken, HeldFreed? freed = null, bool countsKept = false)
    {
        // Each kept path as the name it begins with here and what it keeps below that name: none for an entry kept whole.
        var named = kept.Select(path => path.Split('/', 2)).Select(parts => (Name: parts[0], Below: parts.Length > 1 ? parts[1] : null)).ToList();

        foreach (var entry in directory.Entries())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (named.Any(each => each.Below is null && string.Equals(entry.Said, each.Name, _platform.PathComparison)))
            {
                if (countsKept && freed is not null && directory.StandingOf(entry) is { Regular: true } standing)
                {
                    freed.Bytes += standing.Length;
                }

                continue;
            }

            List<string> below = [.. named.Where(each => each.Below is not null && string.Equals(entry.Said, each.Name, _platform.PathComparison)).Select(each => each.Below!)];

            if (below.Count > 0 && Entered(directory, entry) is { } child)
            {
                using (child)
                {
                    RemoveAllBut(child, below, cancellationToken, freed, countsKept);
                }
            }
            else
            {
                directory.DeleteDirectory(entry, cancellationToken, freed);
            }
        }
    }

    /// <summary>
    /// The directory <paramref name="entry"/> of <paramref name="directory"/>, held as itself to be emptied
    /// (<see cref="HeldDirectory.BelowToEmpty(HeldName)"/>); none where it is not one - a link or a file, as listed or put in its place
    /// since, or gone - which the caller then removes as itself: the one guard that keeps a removal out of a link, and out of
    /// a volume mounted there.
    /// </summary>
    /// <param name="directory">The directory held.</param>
    /// <param name="entry">The entry, as its listing named it.</param>
    /// <exception cref="JunctionRemovalException">A volume is mounted on it; nothing of it has been removed.</exception>
    private static HeldDirectory? Entered(HeldDirectory directory, HeldName entry)
    {
        try
        {
            return directory.BelowToEmpty(entry);
        }
        catch (Exception ex) when (ex is LinkOnTheWayException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    /// <remarks>Never through a link the copy holds on the way to it: a link at the file's own place is removed itself.</remarks>
    public Task DeleteFilesAsync(string root, IReadOnlyList<string> relativePaths, Action<FileDeletion> answered, CancellationToken cancellationToken = default)
        => WrittenAsync(root, () => DeleteFilesUnheldAsync(root, relativePaths, answered, cancellationToken), cancellationToken);

    /// <summary>What <see cref="DeleteFilesAsync"/> writes, its place held by the caller (<see cref="WrittenAsync{T}"/>).</summary>
    private Task DeleteFilesUnheldAsync(string root, IReadOnlyList<string> relativePaths, Action<FileDeletion> answered, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(relativePaths);
        ArgumentNullException.ThrowIfNull(answered);

        foreach (var relativePath in relativePaths)
        {
            cancellationToken.ThrowIfCancellationRequested();

            HarnessException? refused = null;

            try
            {
                DeleteFile(root, relativePath);
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                refused = ex;
            }

            answered(new FileDeletion(relativePath, refused));
        }

        return Task.CompletedTask;
    }

    /// <summary>Deletes one file; nothing where none is there.</summary>
    /// <exception cref="HarnessException">It could not be removed (<see cref="SyncRefusals.Unremoved"/>).</exception>
    private void DeleteFile(string root, string relativePath)
    {
        var path = Resolve(root, relativePath);

        try
        {
            UnfollowedFiles.Delete(_fileSystem, Home(root), path);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Named here, as a write into the copy is (WriteFileAsync): for every host but this one the removal happens on the
            // far side and only its refusal comes back, by its code (SyncRefusals.Unremoved).
            throw SyncRefusals.Unremoved($"'{relativePath}' could not be removed from '{root}'", ex);
        }
    }

    /// <inheritdoc/>
    public Task RespellAsync(string root, IReadOnlyList<RespeltDirectory> directories, Action<RespeltDirectory>? said, CancellationToken cancellationToken = default)
        => WrittenAsync(root, () => RespellUnheldAsync(root, directories, said, cancellationToken), cancellationToken);

    /// <summary>What <see cref="RespellAsync"/> writes, its place held by the caller (<see cref="WrittenAsync{T}"/>).</summary>
    private Task RespellUnheldAsync(string root, IReadOnlyList<RespeltDirectory> directories, Action<RespeltDirectory>? said, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(directories);

        var home = Home(root);

        // The ways renamed whole so far, in order, that nothing said as they were made: a refusal says them, so the copy never
        // changes with no line saying how, nor says one twice.
        var renamed = 0;

        // Every way inside the copy, by its own words, as every path a sync acts on - each spelling asked before the first way
        // is renamed, as a prune asks each path before any removal, so a refusal of one comes with nothing renamed; the
        // tree's spelling, as a refusal names it, made once for the way.
        List<string> resolved = [.. directories.Select(directory =>
        {
            _ = Resolve(root, directory.Path);
            return Resolve(root, directory.To);
        })];

        for (var way = 0; way < directories.Count; way++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var directory = directories[way];
            var asked = resolved[way];
            var copy = directory.Path.Split('/');
            var tree = directory.To.Split('/');
            HeldDirectory? held = null;

            // How deep this way is renamed so far: what of it a refusal says was renamed before it.
            var deepest = -1;

            try
            {
                // The copy's root held inside the refusal's reach, as every other write into the copy is: a root that could not
                // be opened since it was read - denied, gone, a link put there - is the copy unwritten, never raised raw.
                held = _fileSystem.Hold(home, home, make: false);

                // Down the way once, each directory held from the one above it as itself before anything is done to it: a
                // link or a file put at its place since the reading is refused, never renamed nor gone through. Each the copy
                // spells otherwise is renamed where it stands as the directory held - on Windows never what was put at its
                // name since; on Linux and macOS that is renamed and the rename then refused, naming both - and kept held by
                // its new name (HeldDirectory.Renamed), replacing what is there, which on a file system that finds names in
                // any case is the directory itself.
                for (var at = 0; at < tree.Length; at++)
                {
                    var spelt = string.Equals(copy[at], tree[at], StringComparison.Ordinal);
                    var below = spelt ? held.Below(tree[at], make: false, asked) : held.Renamed(copy[at], tree[at], replace: true, asked);

                    held.Dispose();
                    held = below;

                    if (!spelt)
                    {
                        deepest = at;
                    }
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // A write into the copy as any other (SyncRefusals.Unwritten): a held directory is the machine's failure; a link
                // on its way, or what the rename took in the place of the directory held, refuses the copy naming it.
                throw SyncRefusals.Unwritten(
                    $"'{directory.Path}/' could not be renamed '{directory.To}/', as the tree spells it, in '{root}'",
                    ex,
                    RenamedBefore(directories, renamed, deepest < 0 ? null : (string.Join('/', copy[..(deepest + 1)]), string.Join('/', tree[..(deepest + 1)]))));
            }
            finally
            {
                held?.Dispose();
            }

            // Said as it is made, before a stop is asked again: the copy never changes with no line saying how. Where nothing
            // says it, a refusal will.
            if (said is null)
            {
                renamed++;
            }
            else
            {
                said(directory);
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// What a refused rename of the copy's directories says was renamed before it: the first <paramref name="whole"/> ways
    /// of <paramref name="directories"/>, and as far as <paramref name="part"/> of the way refused; <see langword="null"/>
    /// where nothing was.
    /// </summary>
    private static string? RenamedBefore(IReadOnlyList<RespeltDirectory> directories, int whole, (string Path, string To)? part)
    {
        List<string> said = [.. directories.Take(whole).Select(directory => $"'{directory.Path}/' to '{directory.To}/'")];

        if (part is { } made)
        {
            said.Add($"'{made.Path}/' to '{made.To}/'");
        }

        return said.Count == 0 ? null : $"Renamed before it, as the tree spells them: {string.Join(", ", said)}.";
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<EmptiedDirectory>> RemoveEmptyDirectoriesAsync(string root, IReadOnlyList<PrunedDirectory> directories, Action<EmptiedDirectory>? answered, CancellationToken cancellationToken = default)
        => WrittenAsync(root, () => RemoveEmptyDirectoriesUnheldAsync(root, directories, answered, cancellationToken), cancellationToken);

    /// <summary>What <see cref="RemoveEmptyDirectoriesAsync"/> writes, its place held by the caller (<see cref="WrittenAsync{T}"/>).</summary>
    private Task<IReadOnlyList<EmptiedDirectory>> RemoveEmptyDirectoriesUnheldAsync(
        string root,
        IReadOnlyList<PrunedDirectory> directories,
        Action<EmptiedDirectory>? answered,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(directories);

        var expanded = Home(root);
        var answer = new List<EmptiedDirectory>();

        // Each by the names its walk reads: resolved inside the copy as every path a sync acts on is - so one arriving with
        // '..' cannot reach a directory beside it - then keyed as a manifest keys a path of this system
        // (ManifestBuilder.Relative), so the walk, the words read along it and the answer's chain are one reading on every
        // system: a name holding '\' one name on Linux and macOS, two on Windows.
        var asked = directories
            .Select(pruned => (Full: Resolve(root, pruned.Path), pruned.Hollow))
            .Select(pruned => (pruned.Full, Said: ManifestBuilder.Relative(expanded, pruned.Full), pruned.Hollow))
            .DistinctBy(pruned => pruned.Said, StringComparer.Ordinal)
            .ToList();

        // What the plan says of each directory it names - held nothing, or emptied by the deletions - kept by the names of
        // its path in one tree of places (EmptiedPlace), read for each directory a removal takes above the one asked: said by
        // the plan's own word for it, and where the plan names it not, as held nothing only where nothing removed below it in
        // this request was emptied by the deletion. That is carried up by the parent of every directory removed as emptied,
        // each walk's and every earlier walk's: a directory above holding one of them the deletion emptied too, whatever the
        // one asked held. A walk's chain is read along the names of the one asked, a name a step, so no directory above it
        // has its path made to be looked up: it is said by its word alone (EmptiedDirectory.Above).
        var places = new EmptiedPlace();

        foreach (var pruned in asked)
        {
            places.Along(pruned.Said)[^1].Word ??= pruned.Hollow;
        }

        // The words of the levels of a walk from the one asked, deepest first, as many as asked: the one asked by its own,
        // one above by the plan's word for it, else held nothing only where no directory removed as emptied was in it -
        // each one emptied putting the one it is in among those that held one.
        bool[] Words(string directory, bool hollow, int levels)
        {
            var way = places.Along(directory);
            var words = new bool[levels];

            for (var level = 0; level < levels; level++)
            {
                var at = way.Count - 1 - level;
                var word = level == 0 ? hollow : way[at].Word ?? !way[at].HeldEmptied;

                if (!word && at > 0)
                {
                    way[at - 1].HeldEmptied = true;
                }

                words[level] = word;
            }

            return words;
        }

        // Deepest first, so a directory that empties only because its child went is considered
        // after that child has gone rather than before.
        foreach (var (full, said, hollow) in asked
            .OrderByDescending(pruned => pruned.Said.Count(character => character == '/'))
            .ThenBy(pruned => pruned.Said, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var chain = new EmptiedChain(expanded, full);

            // What the walk answers, handed on once its removal's catch is behind it: what says it failing - a line the
            // output could not write - escapes as it was raised, the harness's own (16), never read as a directory that could
            // not be removed, as RespellAsync hands on a way.
            EmptiedDirectory? made = null;

            try
            {
                // Below the root already, by Resolve's own reading of its words: asked once, by handles held down the way, a
                // step a level, so a walk's look is linear in how deep it goes. A directory reached through a link the copy
                // holds is none of the copy's: what is emptied there is wherever the link leads.
                if (UnfollowedFiles.LinkOnTheWay(_fileSystem, expanded, full, itself: true) is not null
                    || !_fileSystem.IsDirectoryOrUnlooked(full))
                {
                    continue;
                }

                // Files and subdirectories both, and links among them, as the one emptiness test counts them: a directory
                // holding nothing but a link is correctly not empty. That is the case the manifest cannot see, and the one
                // where being wrong deletes what no plan can speak for.
                // Answered for rather than passed over where its listing names what it holds. This is the shape a consumer
                // measured: a directory whose every managed file the plan deleted, kept alive by bytecode that
                // sync.neverTransfer protects, so the checkout diverges from this tree and the next structural check on that
                // host fails with nothing naming the cause. One whose listing names nothing - emptied since it was looked at -
                // is the empty directory it is now, and its removal is tried: never answered kept by nothing.
                if (!_fileSystem.IsEmpty(full) && HeldNames(full) is { Count: > 0 } held)
                {
                    made = EmptiedDirectory.Kept(said, held, hollow);
                }
                else
                {
                    // Only the directory the plan emptied is answered for. The walk continues upward to take parents the
                    // removal has just emptied in turn, but a parent that still holds something is the ordinary case - it is
                    // where the tree keeps its other files - and reporting it as a copy that diverges would put a false
                    // warning on almost every sync that deletes a nested directory.
                    _fileSystem.RemoveEmptiedDirectories(chain);

                    if (chain.Count > 0)
                    {
                        var words = Words(said, hollow, chain.Count);
                        made = EmptiedDirectory.Gone(said, words[0], words[1..]);
                    }
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // A removal from the copy as any other (SyncRefusals.Unremoved): raised raw, a held directory on a host
                // arrived as a defect in this tool. Where the walk failed on a directory above the one asked, it says that
                // one: the chain one longer than went, its last the one it failed on. And it says every directory the
                // request removed before it that nothing said, every one with its word - each earlier walk's where nothing
                // was handed them (a host's agent, which answers at the end), then this walk's below it - so the copy never
                // loses a directory with no line saying so, nor says one twice.
                var words = Words(said, hollow, chain.Count + 1);
                var levels = EmptiedDirectory.Gone(said, words[0], words[1..]).Chain().ToList();
                var (failed, word) = levels[^1];
                var unsaid = answered is null ? answer.Where(earlier => earlier.Removed).SelectMany(earlier => earlier.Chain()) : [];
                List<(string Path, bool Hollow)> before = [.. unsaid, .. levels[..^1]];

                throw SyncRefusals.Unremoved(
                    $"'{failed}', {EmptiedDirectory.Why(word)}, could not be removed from '{root}'",
                    ex,
                    before.Count == 0 ? null : $"Removed before it: {string.Join("; ", before.Select(gone => $"'{gone.Path}', {EmptiedDirectory.Why(gone.Hollow)}"))}.");
            }

            // Kept for the answer and handed on as it is made, before the next walk asks for a stop: a stop never loses one.
            if (made is not null)
            {
                answer.Add(made);
                answered?.Invoke(made);
            }
        }

        return Task.FromResult<IReadOnlyList<EmptiedDirectory>>(answer);

        // Every name a directory still holds, in order, as an answer for it gives them: the warning that says what kept it
        // names those that fit its line, and says where the rest are.
        IReadOnlyList<string> HeldNames(string full)
            => [.. _fileSystem
                .EnumerateFiles(full, recursive: false)
                .Concat(_fileSystem.EnumerateDirectories(full))
                .Select(Path.GetFileName)
                .OfType<string>()
                .Where(name => name.Length > 0)
                .Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// A directory a removal of what the deletions emptied may reach, by the names of its path below the copy's root, with
    /// the ones below it: what the plan says of it, and whether a directory removed in the same request as emptied by the
    /// deletion was in it (<see cref="RemoveEmptyDirectoriesAsync"/>). A path is read along its names once, a name a step
    /// (<see cref="Work.Step"/>), each place made once however many paths pass it.
    /// </summary>
    private sealed class EmptiedPlace
    {
        private readonly Dictionary<string, EmptiedPlace> _below = new(StringComparer.Ordinal);

        /// <summary>What the plan says of it: held nothing, or emptied by the deletions; null where the plan names it not.</summary>
        public bool? Word { get; set; }

        /// <summary>Whether a directory removed in this request as emptied by the deletion was in it.</summary>
        public bool HeldEmptied { get; set; }

        /// <summary>
        /// Each place on the way to <paramref name="path"/> below this one, made where it is not yet, in order: the one its
        /// first name names first, the one it names last.
        /// </summary>
        /// <param name="path">A path below this place, its names joined by '/'.</param>
        public List<EmptiedPlace> Along(string path)
        {
            var way = new List<EmptiedPlace>();
            var at = this;

            foreach (var name in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                Work.Step();

                if (!at._below.TryGetValue(name, out var below))
                {
                    at._below[name] = below = new EmptiedPlace();
                }

                way.Add(below);
                at = below;
            }

            return way;
        }
    }

    /// <inheritdoc/>
    /// <exception cref="HarnessException">
    /// No file is at the path: nothing, a directory, nothing along it, or a link, each said as what it is
    /// (<see cref="HarnessException.NoFile"/>) and refused as what stands in the copy's way (<see cref="SyncRefusals.Unmade"/>);
    /// the file there ended before what it held as it was opened (<see cref="SyncRefusals.ChangedAsRead"/>); or it could not be
    /// read, with what the system said.
    /// </exception>
    /// <remarks>
    /// Named here, as <see cref="WriteFileAsync"/> names a write that failed, and with its exit code: for
    /// every host but this one the read happens on the far side and only its message comes back, and the
    /// runtime's own exception arrived as a defect in the harness, exit 70, with the path only inside its
    /// words. It serves a sync's own plan, which answers a file removed since the plan was made - nothing, a directory or a
    /// link there - by what it found (<see cref="HarnessException.NoFile"/>) as a tree that moved, never by the code; a
    /// carry of a run's kept artifacts; and a log brought back. A path <c>--pull</c> names is read by
    /// <see cref="PullFileAsync"/>, which follows the links along it.
    /// </remarks>
    public Task<SyncFilePiece> ReadFileAsync(
        string root,
        string relativePath,
        long offset,
        int count,
        CancellationToken cancellationToken = default)
        => ReadAsync(root, relativePath, offset, count, hidden: null, cancellationToken);

    /// <inheritdoc/>
    /// <remarks>
    /// The places of the machine that asks, as it handed them: each in this system's spelling, as that machine judged where a
    /// read here reaches it - this machine itself, or below this machine's mounts of it
    /// (<see cref="WindowsMountReach"/>). The isolation's own places here are its server's to add
    /// (<see cref="Application.Hosting.SyncServeHandler"/>): on this machine they are what is handed.
    /// </remarks>
    /// <exception cref="HarnessException">
    /// A place handed is no whole path here: the machine that asks spells them otherwise, a different build
    /// (<see cref="SyncServe.DifferentBuilds"/>, <see cref="HarnessExit.HostUnavailable"/>).
    /// </exception>
    public async Task<SyncHiddenAnswer> HiddenAsync(string root, IReadOnlyList<IsolatedPath> reachable, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reachable);

        return reachable.FirstOrDefault(place => !Path.IsPathFullyQualified(place.Path)) is { } unread
            ? throw SyncServe.DifferentBuilds($"The places no pull out of '{root}' reaches were handed '{unread.Path}', which is no whole path here, where every one "
                + "is handed as this side names it. The two ends are different builds.")
            : new SyncHiddenAnswer(reachable, await KeepsExecutableAsync(root, cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc/>
    public Task<SyncMountsAnswer> MountsAsync(string root, CancellationToken cancellationToken = default)
    {
        var (table, why) = WindowsDriveMounts.Listed(_fileSystem);

        return Task.FromResult(new SyncMountsAnswer(table, why));
    }

    /// <inheritdoc/>
    /// <remarks>Read as <see cref="ReadFileAsync"/> reads, its failures said alike, but for the links along the path.</remarks>
    public Task<SyncFilePiece> PullFileAsync(string root, string relativePath, long offset, int count, IReadOnlyList<IsolatedPath> hidden, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(hidden);

        return ReadAsync(root, relativePath, offset, count, hidden, cancellationToken);
    }

    /// <summary>
    /// Reads one piece of a file out of the copy: through no link the copy holds where <paramref name="hidden"/> is null, else
    /// following a link along its path but never into a place it names, by where the file opened stands. A piece that starts
    /// the file says what all of it holds: hashed from that one open, its first bytes as they were read and the rest after.
    /// A pull's path - <paramref name="hidden"/> given - is a way of names, as the machine that asked parted it
    /// (<see cref="Pulled"/>).
    /// </summary>
    private Task<SyncFilePiece> ReadAsync(string root, string relativePath, long offset, int count, IReadOnlyList<IsolatedPath>? hidden, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        return OpenedAsync(root, relativePath, hidden, read => PieceOfAsync(read, offset, count, cancellationToken));
    }

    /// <summary>The piece of an opened file from <paramref name="offset"/> on, of at most <paramref name="count"/> bytes (<see cref="ReadAsync"/>).</summary>
    private static async Task<SyncFilePiece> PieceOfAsync(Stream read, long offset, int count, CancellationToken cancellationToken)
    {
        var length = read.Length;
        var bytes = new byte[(int)Math.Clamp(length - offset, 0, count)];

        if (offset > 0)
        {
            read.Seek(offset, SeekOrigin.Begin);
        }

        await read.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);

        if (offset > 0)
        {
            return SyncFilePiece.Following(length, bytes);
        }

        // Where the piece is the whole file, its hash is the piece's; where it only starts it, the rest is read on
        // from the same open, never held - so the hash is of the very file the piece was read of.
        var content = bytes.LongLength == length ? FileContentHash.Of(bytes)
            : FileContentHash.Of(sink =>
            {
                sink.Write(bytes);
                read.CopyTo(sink);
            });

        return SyncFilePiece.Starting(new FileContent(length, content), bytes, UnfollowedFiles.ExecutableOf(read));
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<SyncFilePiece>> PullFilesAsync(string root, IReadOnlyList<string> relativePaths, int pieceBytes, IReadOnlyList<IsolatedPath> hidden, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(relativePaths);
        ArgumentNullException.ThrowIfNull(hidden);

        var pieces = new List<SyncFilePiece>();
        var held = 0L;

        foreach (var path in relativePaths.Take(SyncServe.MostFilesInABatch))
        {
            cancellationToken.ThrowIfCancellationRequested();
            SyncFilePiece? piece;

            try
            {
                // Weighed as it is opened, before any of it is read: one that does not fit is read once, by the next request.
                piece = await OpenedAsync(
                        root,
                        path,
                        hidden,
                        async read => pieces.Count > 0 && held + Math.Min(read.Length, pieceBytes) > pieceBytes
                            ? null
                            : await PieceOfAsync(read, 0, pieceBytes, cancellationToken).ConfigureAwait(false))
                    .ConfigureAwait(false);
            }
            catch (Exception unread) when (pieces.Count > 0 && KnownCauses.Answerable(unread))
            {
                // Refused by its own request, once those before it are where they go.
                break;
            }

            if (piece is null)
            {
                break;
            }

            pieces.Add(piece);
            held += piece.Bytes.Length;
        }

        return pieces;
    }

    /// <inheritdoc/>
    /// <remarks>Read from one open to the last piece asked after, a piece at a time.</remarks>
    public Task<PiecesHeld> HashPiecesAsync(string root, string relativePath, int pieceBytes, int count, IReadOnlyList<IsolatedPath>? hidden, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pieceBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        return OpenedAsync(root, relativePath, hidden, async read =>
        {
            var hashes = new List<string>();
            var bytes = new byte[(int)Math.Min(pieceBytes, read.Length)];

            for (var left = read.Length; left > 0 && hashes.Count < count;)
            {
                var piece = bytes.AsMemory(0, (int)Math.Min(bytes.Length, left));

                await read.ReadExactlyAsync(piece, cancellationToken).ConfigureAwait(false);
                hashes.Add(FileContentHash.Of(piece.Span));
                left -= piece.Length;
            }

            return new PiecesHeld(hashes);
        });
    }

    /// <summary>
    /// Opens a file of the copy as <see cref="ReadAsync"/> says and gives it to <paramref name="reading"/>, what keeps either from
    /// being done said by the one wording of it.
    /// </summary>
    private async Task<T> OpenedAsync<T>(string root, string relativePath, IReadOnlyList<IsolatedPath>? hidden, Func<Stream, Task<T>> reading)
    {
        var path = hidden is null ? Resolve(root, relativePath) : Pulled(root, relativePath);

        // What stands where the file is named - a directory, nothing, a link on the way, a place the isolation hides - is no
        // command's failure, and reading again meets it again: refused by the one maker of what stands in a copy's way
        // (SyncRefusals.Unmade), what is there said (HarnessException.NoFile) for a reader of the tree to answer as a tree that moved.
        // Only a directory looked at and found is said as one: a look that failed goes on to the read, which raises what kept it.
        if (_fileSystem.IsDirectory(path, out _))
        {
            throw SyncRefusals.Unmade(
                $"'{relativePath}' is a directory in '{root}', and only files cross, each named: name the files in it.",
                noFile: NoFileReason.Directory);
        }

        try
        {
            // A copy is a place a leg's work writes, and a link put there would carry back what a place hidden from that
            // work holds: never through one the copy holds, the file's own or one on the way to it (UnfollowedFiles) - or,
            // for a pull, never into a hidden place, wherever the links along the path lead.
            var read = hidden is null ? UnfollowedFiles.OpenRead(_fileSystem, Home(root), path) : OpenedOutsideHidden(root, relativePath, path, hidden);

            await using (read.ConfigureAwait(false))
            {
                return await reading(read).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw SyncRefusals.Unmade($"'{relativePath}' is not in '{root}': nothing is at that path there.", ex, NoFileReason.Nothing);
        }
        catch (EndOfStreamException ex)
        {
            // Shorter than it was as it was opened: somebody wrote it meanwhile, where nothing kept it from being read.
            throw SyncRefusals.ChangedAsRead(
                $"'{relativePath}' changed in '{root}' while it was read: it ended before what it held as it was opened. Read it again once it has settled.",
                ex);
        }
        catch (LinkOnTheWayException ex)
        {
            throw SyncRefusals.Unmade($"'{relativePath}' could not be read in '{root}': {ReportText.Sentence(ex.Message)}", ex, NoFileReason.Link);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Anything else the system refused of a file that is there is a file failure the harness met, in its one owner's code.
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"'{relativePath}' could not be read in '{root}': {why}");
        }
    }

    /// <summary>
    /// <paramref name="path"/> opened to read, the links along it followed - never waiting on a pipe - and refused where the
    /// file opened stands in a place <paramref name="hidden"/> names, as the system names it by its handle.
    /// </summary>
    /// <exception cref="HarnessException">It stands in a hidden place; nothing was read.</exception>
    private Stream OpenedOutsideHidden(string root, string relativePath, string path, IReadOnlyList<IsolatedPath> hidden)
    {
        var stream = _fileSystem.OpenRead(path);

        try
        {
            var opened = _fileSystem.FinalPathOf(stream);

            return Holding(hidden, opened) is { } place
                ? throw SyncRefusals.Unmade(Hidden(relativePath, opened, root, place))
                : stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The place of <paramref name="hidden"/> that <paramref name="opened"/> - where what a read opened stands, as the system
    /// names it by its handle - lies in; null where none. The places are spelt once for every read handed the same list:
    /// a pull's, which hands one list to each of its reads.
    /// </summary>
    private string? Holding(IReadOnlyList<IsolatedPath> hidden, string opened)
        => _pulls.GetValue(hidden, places => new Agents.Isolation.HiddenPlaces(_fileSystem, windows, places)).Holding(opened);

    /// <summary>What a pull refused for reaching a hidden place says.</summary>
    private static string Hidden(string named, string opened, string root, string place)
        => $"'{named}' leads to '{opened}' from '{root}', inside '{place}', which the isolation hides from every command and no pull reaches; nothing was read from it.";

    /// <inheritdoc/>
    /// <remarks>
    /// For a pull - <paramref name="hidden"/> given - the directory named is walked as it is spelt, a link along its path
    /// followed as a file's is - a build directory pointed at another volume is ordinary - and refused where it stands in a
    /// hidden place. Given none, it is walked only where no link the copy holds stands on the way to it or at it. Below it
    /// no link is followed, and each is named.
    /// </remarks>
    public Task<SyncDirectoryListing> ListFilesAsync(string root, string relativeDirectory, IReadOnlyList<IsolatedPath>? hidden, CancellationToken cancellationToken = default)
    {
        var named = (hidden is null ? PathContainment.Forward(relativeDirectory) : relativeDirectory).TrimEnd('/') + "/";

        try
        {
            return Task.FromResult(ListFiles(root, relativeDirectory, named, hidden, cancellationToken));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // A directory this user may not read, or one that changed under the walk: the pull's failure, by name. Left
            // to the runtime it ended the host's command as a defect of this tool, the path inside the system's words.
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"'{named}' could not be listed in '{root}': {why}");
        }
    }

    private SyncDirectoryListing ListFiles(string root, string relativeDirectory, string named, IReadOnlyList<IsolatedPath>? hidden, CancellationToken cancellationToken)
    {
        var expanded = Home(root);
        var directory = hidden is null ? Resolve(root, relativeDirectory) : Pulled(root, relativeDirectory);

        // What stands where the directory is named - a link on the way where none is followed, a file, nothing, a place the
        // isolation hides - is no command's failure, and listing again meets it again: refused by the one maker of what stands
        // in a copy's way (SyncRefusals.Unmade).
        if (hidden is null && UnfollowedFiles.LinkOnTheWay(_fileSystem, expanded, directory, itself: true) is { } link)
        {
            throw SyncRefusals.Unmade(
                $"'{named}' is reached through the link '{link}' in '{root}', which a pull never follows: a copy is a place a leg's work writes.",
                new LinkOnTheWayException(link, directory));
        }

        if (!_fileSystem.IsDirectoryOrUnlooked(directory))
        {
            throw SyncRefusals.Unmade(
                _fileSystem.IsFileOrRaise(directory)
                    ? $"'{named}' names a directory, and a file is at that path in '{root}': name it without the separator at its end."
                    : $"'{named}' is not in '{root}': nothing is at that path there.");
        }

        if (hidden is not null
            && _fileSystem.FinalPathAt(directory) is var opened
            && Holding(hidden, opened) is { } place)
        {
            throw SyncRefusals.Unmade(Hidden(named, opened, root, place));
        }

        // Every file below it, however many and however much they hold together: what a pull brings back is what was
        // named, and the side it comes to weighs the room it takes there (SyncService.PullAsync).
        var files = new List<SyncListedFile>();
        var links = new List<string>();

        foreach (var file in _fileSystem.EnumerateWrittenFiles(directory))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var relative = ManifestBuilder.Relative(expanded, file.Path);

            if (_fileSystem.IsLink(file.Path))
            {
                links.Add(relative);
            }
            else
            {
                files.Add(new SyncListedFile(relative, file.Length));
            }
        }

        links.AddRange(_fileSystem.EnumerateDirectoryLinks(directory).Select(link => ManifestBuilder.Relative(expanded, link) + "/"));

        // However large each is: one larger than a piece crosses a piece at a time (SyncPieces).
        return new SyncDirectoryListing([.. files.OrderBy(file => file.Path, StringComparer.Ordinal)])
        {
            Links = [.. links.Order(StringComparer.Ordinal)],
        };
    }

    /// <summary>
    /// Joins a relative path to the copy's root and refuses anything that would land outside it - its own question, a path
    /// leaving the tree by its words: what it returns is strictly below the root as this machine compares paths, so no
    /// caller asks that again of it. Whether a held walk from the root reaches it, a link on the way refused, is that walk's
    /// own question (<see cref="HeldDirectory.IsBelow"/>, <see cref="HeldDirectory"/>). And it keeps every name it was
    /// given only where a path reaches that name standing last: a name this machine takes for another there
    /// (<see cref="SpeltPath.TakesForAnother(string, string)"/>) - on Windows one it drops a trailing space or dot from, a
    /// name of spaces alone among them, wherever it stands in the path, and a device's name - is refused, naming it, before
    /// anything is read, written or deleted by it. The walk would hold it as given, each name opened from the directory
    /// before it, which the file system takes unchanged; but Windows trims and maps a name as it makes a path whole, so git
    /// and every tool reading the copy by path would reach another name for it, and the copy would never read back as the
    /// tree. So is a name this machine holds in no name (<see cref="HeldDirectory.NotOneNameHere"/>: on Windows one holding a
    /// <c>:</c>, <c>*</c>, <c>?</c>, <c>"</c>, <c>&lt;</c>, <c>&gt;</c>, <c>|</c> or a control character) - a path a user wrote
    /// for a pull as much as one a tree carries - refused naming it before anything is written by it, never left to fail as
    /// it is written. Empty alone is no path; every other name is asked once (<see cref="TakenForAnother"/>).
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="relativePath">The path to resolve, relative to the root.</param>
    /// <exception cref="HarnessException">The path leaves the tree, or names a name this machine would take for another.</exception>
    /// <remarks>
    /// Deletion is confined to the transferred tree, and this is where that is enforced. A path
    /// holding <c>..</c> is what turns a deletion inside a repository copy into a deletion of
    /// whatever sits beside it, and the source of a path is a manifest the far side produced.
    /// </remarks>
    public string Resolve(string root, string relativePath) => Resolved(root, relativePath, carried: false);

    /// <summary>
    /// Where a path a pull asks this side for - a file it brings back, or a directory it lists - stands in the copy at
    /// <paramref name="root"/>: a way of names (<see cref="Resolved"/>, carried), as the machine that asked parted it before it
    /// asked (<see cref="SyncPull.RefuseUnplain"/>, <see cref="PathContainment.Forward"/>), its names parted by <c>/</c> alone -
    /// so a name this machine cannot hold as one name, on Windows one holding a <c>\</c> a Linux or macOS machine asked for, is
    /// refused (<see cref="HarnessExit.Refused"/>) naming it, never parted again here into names the asker never wrote: a
    /// Linux machine's <c>out\..\x.bin</c>, one name there, is never a Windows copy's <c>x.bin</c>. The one reading of a pull's
    /// paths on the side that holds the copy.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="relativePath">The path the pull asked for, relative to the root.</param>
    /// <exception cref="HarnessException">The path leaves the tree, or names a name this machine would take for another.</exception>
    private string Pulled(string root, string relativePath) => Resolved(root, relativePath, carried: true);

    /// <summary>
    /// <see cref="Resolve(string, string)"/> of <paramref name="relativePath"/>, read as given where it is not
    /// <paramref name="carried"/>, and where it is, as the way of names a tree carries (<see cref="AdmitAsync"/>) - a plan's
    /// path at a copy's root, a file a copy lists for a pull at the root it lands in, or a path a pull asks of the copy
    /// (<see cref="Pulled"/>): its names parted by <c>/</c> alone,
    /// as the tree that gave it parts them, and a name this machine cannot hold as one name - on Windows one holding a
    /// <c>\</c>, a <c>:</c> or a character it holds in no name, each a character of a name in a tree on Linux and macOS
    /// (<see cref="HeldDirectory.NotOneNameHere"/>) - refused as one it would take for another.
    /// </summary>
    /// <param name="root">Where it is read: a copy's root, or the root a pull lands in.</param>
    /// <param name="relativePath">The path to resolve, relative to the root.</param>
    /// <param name="carried">
    /// Whether it is a way of names - a plan's, a copy's listing's, or a pull's as the machine that asked parted it - or a path
    /// as given, its names parted as this machine parts a path.
    /// </param>
    private string Resolved(string root, string relativePath, bool carried)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        // Empty alone is no path: a name of white space is a name on Linux and macOS, as a way of names holds one
        // (HeldDirectory.IsAName), and a copy's directory so named is synced, written and removed as any other.
        ArgumentException.ThrowIfNullOrEmpty(relativePath);

        var expanded = Home(root);
        var whole = Path.GetFullPath(expanded);

        // A way of names starts with a name, so a carried one is walked by its names before anything reads it as a path:
        // a name this machine would read as rooting it - on Windows a tree's '\b', 'C:' or 'a:b' - is one it takes for
        // another (HeldDirectory.NotOneNameHere), and is refused as that, never as an absolute path the tree never gave.
        if (carried && TakenForAnother(root, whole, relativePath, carried) is { } carriedTaken)
        {
            throw TakenRefusal(relativePath, carriedTaken);
        }

        if (Path.IsPathRooted(relativePath))
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"'{relativePath}' is an absolute path, and a sync acts only inside the tree it was given.");
        }

        var full = Path.GetFullPath(Path.Combine(expanded, relativePath));

        // Asked before whether it is inside, so a name of spaces alone - which Windows drops, leaving the root - is refused
        // as the name it is, never as a path leaving the tree.
        if (!carried && TakenForAnother(root, whole, relativePath, carried) is { } taken)
        {
            throw TakenRefusal(relativePath, taken);
        }

        // Compared as spelled, deliberately: a path that leaves the tree is told by its own words, and a link the copy
        // holds on the way is refused by what reads, writes or removes there (UnfollowedFiles), naming the link, never
        // as a path that left the tree.
        //
        // This machine's own comparison. Testing both would be no test at all: a path inside under
        // Ordinal is inside under OrdinalIgnoreCase too, so the pair reduces to the looser of them,
        // and on Linux a path differing only in case would escape the tree.
        if (!PathContainment.IsStrictlyInside(expanded, full, _platform.PathComparison))
        {
            throw Leaving(root, relativePath);
        }

        return full;
    }

    /// <summary>
    /// The refusal of <paramref name="relativePath"/>, which names <paramref name="taken"/>, a name this machine would take for
    /// another (<see cref="TakenForAnother"/>).
    /// </summary>
    /// <param name="relativePath">The path, as given.</param>
    /// <param name="taken">The first name of it this machine would take for another.</param>
    private static HarnessException TakenRefusal(string relativePath, string taken)
        => new(
            HarnessExit.Refused,
            $"'{relativePath}' names '{taken}', which this machine would take for another name - Windows drops the spaces and "
                + "dots a name ends with, takes a device's name for the device, reads a '\\' in a name as a separator and a ':' as "
                + "a drive or a stream, and holds no '*', '?', '\"', '<', '>', '|' or control character in a name - so a sync will "
                + "not touch it.");

    /// <summary>
    /// The refusal of <paramref name="relativePath"/> as leaving the tree at <paramref name="root"/>, told by its own words -
    /// a <c>..</c> climbing above the root (<see cref="TakenForAnother"/>), or a path made whole that is not strictly below it.
    /// </summary>
    /// <param name="root">The copy's root, as given.</param>
    /// <param name="relativePath">The path, as given.</param>
    private static HarnessException Leaving(string root, string relativePath)
        => new(HarnessExit.Refused, $"'{relativePath}' resolves outside '{root}', so a sync will not touch it.");

    /// <summary>
    /// The first name of <paramref name="relativePath"/> this machine takes for another where it stands last
    /// (<see cref="SpeltPath.TakesForAnother(string, string)"/>), or holds in no name (<see cref="HeldDirectory.NotOneNameHere"/>,
    /// a name kept as given as much as one carried); null where it takes none. The names given are read as this
    /// machine parts a path (<see cref="PathContainment.Separators"/>), a <c>.</c> standing for none and a <c>..</c> taking the
    /// one before it - a <c>..</c> with none before it climbs above the root, and the path is refused there as leaving the
    /// tree (<see cref="Leaving"/>), the names after it never asked: so one that climbs out and back in by name,
    /// <c>../copy/f.c</c> at a root <c>copy</c>, leaves the tree by its words wherever it lands. Each name is asked made
    /// whole below the root's own root (<see cref="PlatformPaths.Root"/>, the root itself where its text places none), so
    /// an ask reads the name and that root alone: linear in the path. On Windows a name ending in a space or a dot is taken for
    /// another wherever it stands - no path reaches it where it stands last, as each directory on the way to a file does -
    /// and a device's name; on Linux and macOS none.
    /// A <paramref name="carried"/> way's names are parted by <c>/</c> alone, and the first this machine cannot hold as one
    /// name (<see cref="HeldDirectory.NotOneNameHere"/>: on Windows one holding a <c>\</c>, a <c>:</c> or a character it holds
    /// in no name) is taken for another as it is met - before a <c>..</c> could take it back, as this machine would read its
    /// parts - the names kept before it asked first, so the first refused is the first named.
    /// </summary>
    /// <param name="root">The copy's root, as given.</param>
    /// <param name="whole">The copy's root, whole.</param>
    /// <param name="relativePath">The path as given, relative to the root.</param>
    /// <param name="carried">
    /// Whether it is a way of names - a plan's, a copy's listing's, or a pull's as the machine that asked parted it
    /// (<see cref="Resolved"/>) - or a path as given.
    /// </param>
    /// <exception cref="HarnessException">A <c>..</c> of the path climbs above the root.</exception>
    private static string? TakenForAnother(string root, string whole, string relativePath, bool carried)
    {
        var given = new List<string>();
        var below = PlatformPaths.Root(whole) is { Length: > 0 } rootOfRoot ? rootOfRoot : whole;

        foreach (var name in relativePath.Split(carried ? WayParting : PathContainment.Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (carried && HeldDirectory.NotOneNameHere(name))
            {
                return given.FirstOrDefault(kept => SpeltPath.TakesForAnother(kept, below)) ?? name;
            }

            if (name == "..")
            {
                if (given.Count == 0)
                {
                    throw Leaving(root, relativePath);
                }

                given.RemoveAt(given.Count - 1);
            }
            else if (name != ".")
            {
                given.Add(name);
            }
        }

        return given.FirstOrDefault(name => SpeltPath.TakesForAnother(name, below) || HeldDirectory.NotOneNameHere(name));
    }

    /// <summary>
    /// Where the copy the configuration declares at <paramref name="root"/> is on this machine, a leading <c>~</c> its home
    /// directory, by the one reading of it a host makes (<see cref="Hosts.HostPlaces.Of"/>).
    /// </summary>
    /// <param name="root">The path as the configuration declares it.</param>
    /// <remarks>
    /// <c>hosts.*.repositoryPath</c> is documented with <c>~/</c> and the README's own example uses
    /// it. Passed through unexpanded it becomes a directory literally named <c>~</c> beside wherever
    /// the tool happened to run, while the host agent — which does expand it — looks in the home
    /// directory: the sync and the run then disagree about where the tree is.
    /// </remarks>
    private string Home(string root) => _places.Of(root);

    /// <summary>
    /// Where the marker of the copy at <paramref name="directory"/> lives, as the layout spells it
    /// (<see cref="HarnessLayout.SyncedCopyMarkerIn"/>), for every write and read of it - a sync's, a listing's and a removal's
    /// alike.
    /// </summary>
    /// <param name="directory">Where the copy is, as this machine spells it (<see cref="Home"/>).</param>
    private static string MarkerPath(string directory) => HarnessLayout.SyncedCopyMarkerIn(directory);

    /// <summary>How a copy's marker is written and read.</summary>
    internal static readonly JsonSerializerOptions MarkerOptions = new()
    {
        WriteIndented = true,

        // A shape this build does not recognise is a hard failure rather than silent data loss, as
        // it is wherever this tool reads JSON that decides something. This file decides whose
        // directory a sync is about to delete into, so it is the last one that should guess: what is kept
        // beside it and never in it, its tree's machine and place, is refused in it too.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { Configuration.IgnoredMembers.Remove } },

        // At any depth (JsonDepth): a marker is refused for what its shape cannot hold, never for how deep it nests.
        MaxDepth = JsonDepth.Unbounded,
    };

    /// <summary>What the marker file records, so a reader can tell where a copy came from.</summary>
    /// <param name="CreatedUtc">When the harness created this copy.</param>
    /// <param name="CreatedBy">The machine that created it.</param>
    /// <param name="Adopted">
    /// Whether it took over a directory that was already there, deleting what the source did not
    /// have, rather than creating an empty one. Afterwards the two are indistinguishable, and only
    /// one of them destroyed something.
    /// </param>
    /// <param name="Completed">
    /// Whether a takeover of it got to the end: false only for a takeover that stopped part way, which
    /// is neither the checkout somebody had nor a copy of the source. A sync that has not finished is
    /// said by <c>Unfinished</c>, never here, so this member means one thing to every build that reads it.
    /// </param>
    /// <param name="Unfinished">
    /// Whether a sync began writing it and has not finished: written before a sync's first write, and
    /// cleared once the copy is verified. Written only where true, so a finished copy's marker never says it.
    /// </param>
    /// <param name="ReadBy">The run whose reading a finished sync made the copy, where it kept one.</param>
    /// <param name="Commit">The commit that reading's tree was at, where it was at one.</param>
    /// <param name="UncommittedChanges">
    /// How many of the paths that reading carried git called changed: written with every reading a finished sync
    /// records, so its presence says the marker holds one. Each of the three spelt as a leg's <c>tree</c> spells it,
    /// and written only where set, so a copy marked without a reading carries none of them.
    /// </param>
    /// <param name="Tree">
    /// The tree the copy was last made from, as the machine whose sync finished it spells it: what a listing of the host's
    /// copies says a copy is of where no record names it - a tree still on the machine asking, or one gone from it.
    /// Written only where known, so a copy finished by a build from before it carries none.
    /// </param>
    /// <remarks>
    /// Both strings are nullable because deserialising decides that, not this declaration: a file
    /// holding <c>{}</c> parses into a marker with neither, and that is one of the shapes that has
    /// to be told from a marker this tool wrote. Every marker it has ever written carries both.
    /// <para>
    /// Its members are those the last release reads, strictly, as this build does: a host brought back to that release
    /// (an older client installs its own build there) reads the marker this build left. What this build learnt to record of
    /// the tree since - its machine and its place - stands beside it (<see cref="MarkerOrigin"/>), never in it.
    /// </para>
    /// </remarks>
    private sealed record SyncedCopyMarker(
        string? CreatedUtc,
        string? CreatedBy,
        bool Adopted,
        bool Completed,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Unfinished = false,
        [property: JsonPropertyName("readBy"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReadBy = null,
        [property: JsonPropertyName("commit"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Commit = null,
        [property: JsonPropertyName("uncommittedChanges"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? UncommittedChanges = null,
        [property: JsonPropertyName("tree"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Tree = null)
    {
        /// <summary>
        /// The machine the tree lies on, by what tells it from every other (<see cref="Hosts.TreeMachines"/>), never its name:
        /// with the tree, what tells a sync from another tree - of this machine or another - from one of its own
        /// (<see cref="HostCopyRecord.Marked"/>). Kept beside the marker (<see cref="MarkerOrigin"/>); none where nothing
        /// beside it names this marker - a copy finished by an earlier build - and its tree is read as the asking machine's.
        /// </summary>
        [JsonIgnore]
        public string? Machine { get; init; }

        /// <summary>
        /// The tree as the Windows machine it lies on names it, where a WSL distribution of that machine synced it from its
        /// mount of that machine's drive (<see cref="CopiedFrom.Place"/>): what tells the checkout synced from Windows and from
        /// its WSL for one tree. Kept beside the marker alike; none where nothing beside it names this marker.
        /// </summary>
        [JsonIgnore]
        public string? Place { get; init; }
    }

    /// <summary>
    /// What the file beside a copy's marker (<see cref="BesideRecord"/>, <see cref="OriginKind"/>) holds: the machine and the
    /// place of the tree the marker names, of the marker as it was written - named by its digest
    /// (<see cref="DigestOf"/>), so a marker an earlier build rewrote, leaving this as it was, reads as told nothing of.
    /// </summary>
    /// <param name="Of">The digest of the marker it speaks of.</param>
    /// <param name="Machine">The machine its tree lies on (<see cref="SyncedCopyMarker.Machine"/>).</param>
    /// <param name="Place">Its tree's place on Windows (<see cref="SyncedCopyMarker.Place"/>).</param>
    private sealed record MarkerOrigin(
        string Of,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Machine = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Place = null);

    /// <summary>What the file beside a copy's marker holds, as its name says it (<see cref="BesideRecord.FileOf"/>).</summary>
    internal const string OriginKind = "origin";

    /// <summary>
    /// Where a copy's marker is kept, relative to the copy's root with forward separators: the marker, and the file of its
    /// tree's origin, kept beside it in the sync pieces directory (<see cref="BesideRecord.FileOf"/>) - what a removal leaves
    /// to last, the marker the very last of them.
    /// </summary>
    internal static IReadOnlyList<string> MarkerPaths { get; } =
    [
        HarnessLayout.SyncedCopyMarkerRelative,
        PathContainment.Forward(BesideRecord.FileOf(HarnessLayout.SyncedCopyMarkerRelative, OriginKind)),
    ];

    /// <summary>
    /// <paramref name="marker"/>, named by what it holds as a released build reads it: the digest of its members as written,
    /// so a marker any build rewrote with anything else is another - of the very bytes its file is written as, by the one
    /// form of a state file (<see cref="JsonStateFile.Encode"/>), hashed as they are written.
    /// </summary>
    private static string DigestOf(SyncedCopyMarker marker) => FileContentHash.Of(stream => JsonStateFile.Encode(stream, marker, MarkerOptions));

    /// <summary>What the file beside <paramref name="marker"/> says of it; <see langword="null"/> where it names neither a machine nor a place.</summary>
    private static MarkerOrigin? OriginOf(SyncedCopyMarker marker)
        => marker.Machine is null && marker.Place is null ? null : new MarkerOrigin(DigestOf(marker), marker.Machine, marker.Place);

    /// <summary>
    /// Writes beside the marker at <paramref name="root"/> the machine and the place of the tree <paramref name="marker"/>
    /// names, before the marker itself, held from the copy's root as every write into it is (<see cref="UnfollowedFiles"/>),
    /// with those of <paramref name="standing"/>, the marker it replaces: whichever of the two stands once the marker's own
    /// write has ended, or was cut off, its tree's machine is told, never read as this one's
    /// (<see cref="HostCopyRecord.Marked"/>). The earlier one's go with the next write.
    /// </summary>
    /// <param name="root">The copy.</param>
    /// <param name="standing">The marker standing there, as it was read; <see langword="null"/> where none is.</param>
    /// <param name="marker">The marker to be written.</param>
    /// <returns>Whether anything was written: nothing where <paramref name="marker"/> names neither, and what stands is left as it is.</returns>
    /// <exception cref="HarnessException">
    /// It could not be written - a link on its way among the causes, which no write in a copy passes - refused naming it, and
    /// the link (<see cref="SyncRefusals.Unwritten"/>); the marker is then left as it was.
    /// </exception>
    private bool WriteOrigin(string root, SyncedCopyMarker? standing, SyncedCopyMarker marker)
    {
        if (OriginOf(marker) is not { } now)
        {
            return false;
        }

        var path = BesideRecord.FileOf(MarkerPath(Home(root)), OriginKind);
        var ignore = BesideRecord.IgnoreFileOf(MarkerPath(Home(root)));

        try
        {
            // Its directory's ignore file first, as BesideRecord makes it in a tree, so a copy of a tree whose block a release
            // before 0.6.22 wrote lists none of it: written before the file, so one that cannot be leaves the file as it
            // was - still naming the marker it was written for - and is refused naming itself.
            UnfollowedFiles.Write(_fileSystem, Home(root), ignore, stream => stream.Write(System.Text.Encoding.UTF8.GetBytes(HarnessLayout.SelfIgnoreRule)));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unwritten($"'{ignore}', which keeps the sync pieces of the copy '{root}' out of its git, could not be written", ex);
        }

        try
        {
            List<MarkerOrigin> origins = standing is not null && OriginOf(standing) is { } before ? [now, before] : [now];

            // As every file beside a record is written, so its one reader reads it (BesideRecord.Read).
            UnfollowedFiles.WriteOnDisk(_fileSystem, Home(root), path, stream => JsonStateFile.Encode(stream, origins));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Named itself, never as the marker it stands beside: what is refused is this file's place.
            throw SyncRefusals.Unwritten(
                $"'{path}', which records the machine of the tree '{root}' is a copy of and its place on Windows, could not be written",
                ex);
        }

        return true;
    }

    /// <summary>
    /// Removes the file beside the marker at <paramref name="root"/> that says its tree's machine and place, once a marker that
    /// names neither stands there; nothing where none is there.
    /// </summary>
    /// <exception cref="HarnessException">
    /// It could not be removed - a link on its way among the causes, which no removal in a copy passes - refused naming it, and
    /// the link, as a removal (<see cref="SyncRefusals.Unremoved"/>); the marker stands as it was written.
    /// </exception>
    private void RemoveOrigin(string root)
    {
        var path = BesideRecord.FileOf(MarkerPath(Home(root)), OriginKind);

        try
        {
            UnfollowedFiles.Delete(_fileSystem, Home(root), path);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // A removal, said as one: the file may not even be there, and nothing was being written.
            throw SyncRefusals.Unremoved(
                $"'{path}', which records the machine of the tree '{root}' is a copy of and its place on Windows, could not be removed",
                ex);
        }
    }

    /// <summary>
    /// <paramref name="marker"/>, read at <paramref name="path"/>, with its tree's machine and place as the file beside it says
    /// them where it names this marker; as it was read where none does.
    /// </summary>
    /// <exception cref="HarnessException">The file beside it is there and cannot be read: as a marker that cannot be.</exception>
    private SyncedCopyMarker WithOrigin(SyncedCopyMarker marker, string path, string root)
    {
        var beside = BesideRecord.FileOf(path, OriginKind);
        BesideIndex<MarkerOrigin, string> origins;

        try
        {
            origins = BesideRecord.Indexed<MarkerOrigin, string>(_fileSystem, path, OriginKind, origin => origin.Of);
        }
        catch (BesideRecordUnreadException ex)
        {
            // Named as itself, with what removing it does: never the marker's words, whose removal is another thing.
            throw new HarnessException(
                HarnessExit.Refused,
                $"{OriginNamed(beside, root)}, and this build cannot read it: {ex.Why} Nothing was changed. {BesideRecord.Removing(OriginKind)}",
                ex);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            var held = FileHolds.HeldWhy(ex) is not null;

            throw KnownCauses.UnplacedInOtherWords(
                ex,
                why => $"{OriginNamed(beside, root)}, and {(held ? "another program holds it" : "the disk would not give it")}: {why} "
                    + $"Nothing was changed; run this again once {(held ? "that program lets it go" : "it can be read")}.");
        }

        var digest = DigestOf(marker);

        return origins.Of(digest) is { } told
            ? marker with { Machine = told.Machine, Place = told.Place }
            : marker;
    }

    /// <summary>
    /// What the marker at <paramref name="root"/> says, or null where there is none.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <exception cref="HarnessException">
    /// A marker is there and cannot be read: refused where it does not read as this build's record; where the disk would not
    /// give it, or would not let its place be looked at - never taken for a copy holding none - in the code of a file failure
    /// the harness met (<see cref="KnownCauses.UnplacedInOtherWords"/>).
    /// </exception>
    /// <remarks>
    /// Every unreadable shape refuses, and that direction is the whole point.
    /// <see cref="CopyMark.Complete"/> is the most permissive answer this can produce — it is what
    /// lets an ordinary <c>build</c> or <c>test</c>, which never carries an adopt list, delete a
    /// directory without asking anybody — so a damaged marker must never reach it. Reading one as
    /// complete because this build wrote it gets the inference backwards: a marker that cannot be
    /// parsed says nothing about who wrote it, and quite a lot about the record of whose directory
    /// this is having been lost. The reader loses nothing by being asked, and the one flag that
    /// answers is already in the message.
    /// <para>
    /// A marker from before takeovers existed holds neither <c>Adopted</c> nor <c>Completed</c>,
    /// which is a copy this tool made and finished. So a missing member stays legal while an
    /// unknown one does not, and the two are told apart by <c>CreatedUtc</c>, which every marker
    /// this tool has ever written carries.
    /// </para>
    /// </remarks>
    private SyncedCopyMarker? Marker(string root) => Marker(Home(root), root);

    /// <summary>
    /// The marker of the copy at <paramref name="directory"/>, read there - where this machine keeps it - and named, in every
    /// word it is refused in, as <paramref name="root"/>: the copy as the configuration spells it, <c>~</c> kept, so a
    /// listing and a removal of one copy say it alike (<see cref="Marker(string)"/>).
    /// </summary>
    /// <param name="directory">Where the copy is, as this machine spells it.</param>
    /// <param name="root">Where the copy is, as the configuration spells it.</param>
    private SyncedCopyMarker? Marker(string directory, string root)
    {
        var path = MarkerPath(directory);

        if (!_fileSystem.IsFile(path, out var unlooked))
        {
            return LookedFiles.MayBeThere(unlooked)
                ? throw KnownCauses.UnplacedInOtherWords(
                    unlooked,
                    why => $"'{path}' could not be looked at, so how '{root}' came to be cannot be told: {why} Nothing was changed; run this again once it can be looked at.")
                : null;
        }

        SyncedCopyMarker? marker;

        try
        {
            marker = JsonStateFile.Read<SyncedCopyMarker>(_fileSystem, path, MarkerOptions);
        }
        catch (JsonException ex)
        {
            throw Damaged(path, root, ex.Message, ex);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Out of reach, not damaged: said as that, never with the remedy of one that does not read.
            var held = FileHolds.HeldWhy(ex) is not null;

            throw KnownCauses.UnplacedInOtherWords(ex, why => UngivenWords(path, root, why, held));
        }

        return marker is null or { CreatedUtc: null } or { CreatedBy: null }
            ? throw Damaged(path, root, "it does not hold what this tool writes there.", inner: null)
            : WithOrigin(marker, path, root);
    }

    /// <summary>The origin <paramref name="beside"/> as its refusals name it: what it records of the copy at <paramref name="root"/>.</summary>
    private static string OriginNamed(string beside, string root)
        => $"'{beside}', beside the marker of '{root}', records the machine of the tree it is a copy of and its place on Windows";

    /// <summary>
    /// What a marker the disk would not give says, given why: who holds it - another program, where its read was refused for
    /// another open's hold (<see cref="FileHolds.HeldWhy"/>), else the disk itself - that nothing was changed, and to run
    /// again once it is let go, or can be read; never to delete it, which a marker that does not read is told
    /// (<see cref="DamagedWords"/>): nothing says it is damaged, and deleting it would lose the one record of whose copy
    /// it is.
    /// </summary>
    /// <param name="path">The marker.</param>
    /// <param name="root">The copy it records.</param>
    /// <param name="why">Why the disk would not give it, in the system's words, as a sentence.</param>
    /// <param name="held">Whether another program holds it.</param>
    private static string UngivenWords(string path, string root, string why, bool held)
        => $"'{path}' records how '{root}' came to be, and {(held ? "another program holds it" : "the disk would not give it")}: {why} "
            + $"Nothing was changed; run this again once {(held ? "that program lets it go" : "it can be read")}. Keep the file: nothing "
            + "says it is damaged, and it is what tells a copy this tool made from a checkout it would be deleting into.";

    /// <summary>The refusal of a marker that does not hold what this tool writes there (<see cref="HarnessExit.Refused"/>).</summary>
    private static HarnessException Damaged(string path, string root, string why, Exception? inner)
        => new(HarnessExit.Refused, DamagedWords(path, root, why), inner);

    /// <summary>
    /// What a marker this build cannot read says, ended by why: one whose text does not read as what this tool writes there,
    /// and only that - one the disk would not give says so in words of its own (<see cref="UngivenWords"/>).
    /// </summary>
    private static string DamagedWords(string path, string root, string why)
        => $"'{path}' records how '{root}' came to be, and this build cannot read it: {why} Until it "
            + "can be read there is no telling a copy this tool made from a checkout it would be "
            + "deleting into, so nothing was changed. Delete that file to have the directory treated "
            + "as one this tool did not make, which '--adopt' can then take over after listing what "
            + "it would cost.";

    /// <summary>A withheld-path test over a list put into its comparison form once.</summary>
    /// <remarks>
    /// Through the one matcher the plan is built with, not a second copy of the rule. The walk on a
    /// host and the plan on the asking machine have to agree about what is covered, and two
    /// implementations are how a file ends up protected by one and deleted by the other.
    /// <para>
    /// The list is normalised here rather than on every comparison. A host walk asks this once per
    /// file and the matcher normalises whatever it is handed, so an un-normalised list would be
    /// re-parsed once per file per pattern — which is what "built once" was claiming not to do.
    /// </para>
    /// </remarks>
    private sealed class PathSet(IReadOnlyList<string> paths)
    {
        private readonly IReadOnlyList<string> _paths = [.. paths.Select(PathPatterns.Normalize)];

        // The harness's own directory is decided in code on this side as on the sending one, so a
        // file the source would carry is one this side sees and can remove when the source no
        // longer has it, and this machine's own state there is never listed at all.
        public bool Contains(string relativePath)
            => HarnessDirectorySync.Withholds(relativePath) || PathPatterns.Matches(_paths, relativePath);
    }
}
