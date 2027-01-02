using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Results;

namespace DssHarness.Core.Sync;

/// <content>The repositories a copy keeps for the submodules of the tree it is of.</content>
public sealed partial class LocalSyncTransport
{
    /// <summary>
    /// The record a sync leaves in the git directory it makes for a submodule, written before git makes the repository there
    /// and removed last of it: what tells such a repository, which holds nothing a sync does not make again, from one
    /// somebody else made at that place, which a sync never removes.
    /// </summary>
    internal const string SubmoduleMadeFile = "dssharness-made";

    /// <summary>What that record says to whoever opens it.</summary>
    private const string SubmoduleMade = "A dssharness sync made this repository, as the tree this copy is of has one here, and removes it once that has none.\n";

    /// <inheritdoc/>
    public async Task<IReadOnlyList<SubmoduleHeld>> InspectSubmodulesAsync(string root, IReadOnlyList<SubmoduleAsked> asked, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asked);

        var standing = await StandingAsync(root, [.. asked.Where(each => each.Wanted is null).Select(each => each.Path)], cancellationToken).ConfigureAwait(false);
        var whose = standing.ToDictionary(each => each.Path, StringComparer.Ordinal);
        var held = new List<SubmoduleHeld>(asked.Count);

        foreach (var (path, wanted) in asked)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (wanted is null)
            {
                held.Add(new SubmoduleHeld(Repository: null, whose[path].Made, whose[path].Recorded));
                continue;
            }

            var directory = SubmoduleDirectory(root, path);
            var repository = _fileSystem.IsDirectoryOrUnlooked(directory)
                && await NamedNowhereAsync(root, directory).ConfigureAwait(false) is null
                && await SubmoduleIsItsOwnAsync(root, directory, cancellationToken).ConfigureAwait(false)
                    ? await GitOnASubmoduleAsync(root, directory, (git, at, _) => git.ReadHistoryAsync(at, wanted, cancellationToken, IsMadeForASubmodule(directory))).ConfigureAwait(false)
                    : null;

            held.Add(new SubmoduleHeld(repository, IsMadeForASubmodule(directory), Recorded: false));
        }

        return held;
    }

    /// <summary>A place of the copy where the tree has no repository checked out, and whose what stands there is.</summary>
    /// <param name="Path">The place, from the copy's root.</param>
    /// <param name="Directory">It, whole.</param>
    /// <param name="Made">Whether its <c>.git</c> is one a sync made or carried, which a sync takes away.</param>
    /// <param name="File">Whether that is a file, one 0.7.2, 0.7.3 or 0.8.0 carried with a submodule's files.</param>
    /// <param name="Recorded">Whether the copy's index records a submodule there, whose repository no sync made.</param>
    private sealed record Standing(string Path, string Directory, bool Made, bool File, bool Recorded);

    /// <summary>
    /// Whose the <c>.git</c> at each of <paramref name="paths"/> is, in their order: a sync's own by its record
    /// (<see cref="IsMadeForASubmodule"/>); or a file 0.7.2, 0.7.3 or 0.8.0 carried with a submodule's files - one that names a git
    /// directory that is not there, where the copy's index or its HEAD records a submodule, or in such a place. Any other
    /// file that names nothing there now is somebody's: a linked worktree whose repository is on a volume not mounted now, or
    /// is named as another system names it. The index and HEAD are asked once, and only where the record does not say.
    /// </summary>
    private async Task<IReadOnlyList<Standing>> StandingAsync(string root, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var looked = new List<(string Path, string Directory, bool Made, bool Nowhere)>(paths.Count);

        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var directory = SubmoduleDirectory(root, path);
            var made = IsMadeForASubmodule(directory);

            looked.Add((path, directory, made, !made && await IsCarriedFileAsync(root, directory).ConfigureAwait(false)));
        }

        var recorded = new HashSet<string>(StringComparer.Ordinal);
        var carried = new HashSet<string>(StringComparer.Ordinal);

        if (looked.Exists(each => !each.Made) && await IsItsOwnRepositoryAsync(root, cancellationToken).ConfigureAwait(false))
        {
            recorded = await RecordedSubmodulesAsync(root, cancellationToken).ConfigureAwait(false);

            List<string> nowhere = [.. looked.Where(each => each.Nowhere).Select(each => each.Path)];

            if (nowhere.Count > 0)
            {
                // One in another is recorded by that one's own HEAD, which a copy that was given no repository there lacks: so
                // each directory on the way is asked for too.
                HashSet<string> ways = [.. nowhere.SelectMany(OnTheWay)];
                var submodules = await SubmodulesOfHeadAsync(root, [.. ways], cancellationToken).ConfigureAwait(false);

                submodules.UnionWith(recorded.Where(ways.Contains));
                carried = [.. nowhere.Where(submodules.Contains).Concat(TreeSubmodules.Grouped(nowhere, [.. submodules], ignoreCase: false)
                    .Where(group => group.Key.Length > 0)
                    .SelectMany(group => group.Value))];
            }
        }

        return [.. looked.Select(each => new Standing(
            each.Path,
            each.Directory,
            each.Made || carried.Contains(each.Path),
            carried.Contains(each.Path),
            !each.Made && !carried.Contains(each.Path) && recorded.Contains(each.Path)))];
    }

    /// <summary><paramref name="path"/>, and each directory on the way to it.</summary>
    private static IEnumerable<string> OnTheWay(string path)
    {
        for (var at = path.IndexOf('/', StringComparison.Ordinal); at >= 0; at = path.IndexOf('/', at + 1))
        {
            yield return path[..at];
        }

        yield return path;
    }

    /// <summary>Which of <paramref name="paths"/> the commit the copy's HEAD names records a submodule at.</summary>
    private Task<HashSet<string>> SubmodulesOfHeadAsync(string root, IReadOnlyList<string> paths, CancellationToken cancellationToken)
        => GitOnTheCopyAsync(
            root,
            async repository => await _gitClient.ResolveCommitAsync(repository, "HEAD", cancellationToken).ConfigureAwait(false) is { } head
                ? (await _gitClient.ListEntriesAtAsync(repository, head, paths, cancellationToken).ConfigureAwait(false))
                    .Where(entry => entry.Value.IsSubmodule)
                    .Select(entry => entry.Key)
                    .ToHashSet(StringComparer.Ordinal)
                : []);

    /// <summary>Every submodule the copy's index records, those in each that is checked out there among them.</summary>
    private Task<HashSet<string>> RecordedSubmodulesAsync(string root, CancellationToken cancellationToken)
        => GitOnTheCopyAsync(
            root,
            async repository => (await RecordedSubmodules.ReadAsync(_gitClient, _fileSystem, repository, _ => { }, passes: null, cancellationToken).ConfigureAwait(false))
                .Submodules
                .Select(submodule => submodule.Path)
                .ToHashSet(StringComparer.Ordinal));

    /// <inheritdoc/>
    public Task SendSubmoduleHistoryAsync(string root, IReadOnlyList<SubmodulePiece> pieces, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pieces);

        return WrittenAsync(
            root,
            async () =>
            {
                foreach (var piece in pieces)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    // A pack begins with its first piece, and so does the repository that takes it where none is there yet.
                    var directory = SubmoduleDirectory(root, piece.Path);

                    if (piece.Offset == 0)
                    {
                        await MakeSubmoduleUnheldAsync(root, directory, piece.ObjectFormat, cancellationToken).ConfigureAwait(false);
                    }

                    await GitOnASubmoduleAsync(
                            root,
                            directory,
                            async (git, repository, within) =>
                            {
                                await git.ReceiveHistoryAsync(repository, piece.Pack, piece.Offset, piece.Bytes, cancellationToken, within).ConfigureAwait(false);
                                return true;
                            })
                        .ConfigureAwait(false);
                }
            },
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<GitHeadMoved?>> PlaceSubmodulesAsync(string root, IReadOnlyList<SubmodulePlaced> submodules, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(submodules);

        return WrittenAsync(
            root,
            async () =>
            {
                var moved = new List<GitHeadMoved?>(submodules.Count);

                foreach (var submodule in submodules)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var directory = SubmoduleDirectory(root, submodule.Path);

                    await MakeSubmoduleUnheldAsync(root, directory, submodule.ObjectFormat, cancellationToken).ConfigureAwait(false);
                    moved.Add(submodule.Taken is { } taken
                        ? await GitOnASubmoduleAsync(root, directory, (git, repository, within) => git.TakeHistoryAsync(repository, taken, cancellationToken, within, IsMadeForASubmodule(directory))).ConfigureAwait(false)
                        : null);

                    MakeSubmoduleDirectories(root, directory, submodule.Index.Submodules);
                    await GitOnASubmoduleAsync(
                            root,
                            directory,
                            async (git, repository, _) =>
                            {
                                await git
                                    .IndexExactlyAsync(repository, submodule.Index.Paths, submodule.Index.Executable, cancellationToken, submodule.Index.Submodules)
                                    .ConfigureAwait(false);
                                return true;
                            })
                        .ConfigureAwait(false);
                }

                return (IReadOnlyList<GitHeadMoved?>)moved;
            },
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task RemoveSubmodulesAsync(string root, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        return WrittenAsync(
            root,
            async () =>
            {
                var gone = await StandingAsync(root, paths, cancellationToken).ConfigureAwait(false);

                // Each asked first, so one that is not a sync's is refused with every one of them as it was.
                if (gone.FirstOrDefault(each => !each.Made && _fileSystem.StandsAtNameOrUnlooked(Path.Combine(each.Directory, GitFile.Name))) is { } theirs)
                {
                    throw SyncRefusals.Unmade(NotMadeByASync(root, theirs.Path));
                }

                foreach (var each in gone.Where(each => each.Made))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    try
                    {
                        RemoveMade(root, each, cancellationToken);
                    }
                    catch (Exception ex) when (KnownCauses.FileFailure(ex))
                    {
                        throw SyncRefusals.Unremoved($"'{each.Path}/{GitFile.Name}', the repository a sync made there, could not be removed from '{root}'", ex);
                    }
                }
            },
            cancellationToken);
    }

    /// <summary>
    /// Takes away the <c>.git</c> a sync made or carried at <paramref name="standing"/>, through the directories it is in held
    /// open from the copy's root, no link on the way or at it followed, and known again for a sync's by what the one held
    /// holds: what was put in its place since it was looked at is refused, with nothing of it removed. Its record goes last of
    /// what it holds, and the directory after it, only where nothing is in it: a removal cut off anywhere leaves what is still
    /// told for a sync's own.
    /// </summary>
    private void RemoveMade(string root, Standing standing, CancellationToken cancellationToken)
    {
        using var within = _fileSystem.Hold(Home(root), standing.Directory, make: false);

        if (standing.File)
        {
            string? named;

            using (var file = within.OpenRead(GitFile.Name))
            {
                // One byte past what git reads tells a file git refuses from one it reads whole.
                var content = new byte[(int)Math.Min(file.Length, GitFile.Largest + 1)];

                file.ReadExactly(content);
                named = GitFile.Named(content, standing.Directory);
            }

            if (named is null || Stands(named, standing.Directory) || NestedRepository.SharedBy(named) != named)
            {
                throw SyncRefusals.Unmade(NotMadeByASync(root, standing.Path));
            }

            within.DeleteFile(GitFile.Name);
            return;
        }

        using (var git = within.BelowToEmpty(GitFile.Name))
        {
            var entries = git.Entries();

            if (!IsMadeHolding(entries.Select(entry => (entry.Said, entry.Kind == PathKind.File))))
            {
                throw SyncRefusals.Unmade(NotMadeByASync(root, standing.Path));
            }

            RemoveAllBut(git, [SubmoduleMadeFile], cancellationToken);

            if (git.KindOf(SubmoduleMadeFile) == PathKind.File)
            {
                git.DeleteFile(SubmoduleMadeFile);
            }
        }

        if (!within.RemoveIfEmpty(GitFile.Name))
        {
            throw new HeldNotEmptyException(Path.Combine(standing.Directory, GitFile.Name));
        }
    }

    /// <summary>
    /// Whether something stands at <paramref name="named"/>, the git directory a <c>.git</c> file in <paramref name="directory"/> names, or may: one on another
    /// machine's share is not looked at, for the file can be one that work wrote in the tree the copy is of (<see cref="NestedRepository.IsOnAnotherShare"/>).
    /// </summary>
    private bool Stands(string named, string directory) => NestedRepository.IsOnAnotherShare(named, directory) || _fileSystem.StandsAtNameOrUnlooked(named);

    /// <summary>The git directory the <c>.git</c> file of <paramref name="directory"/> names, where that is not there; <see langword="null"/> where it is no such file.</summary>
    private async Task<string?> NamedNowhereAsync(string root, string directory)
    {
        try
        {
            return _fileSystem.KindOf(Path.Combine(directory, GitFile.Name)) == PathKind.File
                && await GitFile.NamedAsync(_fileSystem, directory, CancellationToken.None).ConfigureAwait(false) is { } named
                && !Stands(named, directory)
                    ? named
                    : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unread($"what the '.git' of '{directory}' is could not be looked at in '{root}'", ex);
        }
    }

    /// <summary>Whether that file could be one carried with a submodule's files: it names nothing there, and no linked worktree's git directory, which a submodule's never is.</summary>
    private async Task<bool> IsCarriedFileAsync(string root, string directory)
        => await NamedNowhereAsync(root, directory).ConfigureAwait(false) is { } named && NestedRepository.SharedBy(named) == named;

    /// <summary>
    /// What refuses a copy holding, where the tree no longer has a submodule, a repository no sync made: what is in it may be
    /// nowhere else.
    /// </summary>
    /// <param name="root">The copy.</param>
    /// <param name="path">The submodule's directory there.</param>
    internal static string NotMadeByASync(string root, string path)
        => $"'{path}/{GitFile.Name}' in '{root}' is the repository of a submodule this tree no longer has there, and no sync made it: what it holds may be "
            + "nowhere else. Nothing was deleted. Move it away there, or remove it, and sync again.";

    /// <summary>
    /// Where the submodule at <paramref name="path"/> is in the copy, whole: a way of names below its root, reached through no
    /// link, which git would follow and work in the repository it leads to.
    /// </summary>
    /// <exception cref="HarnessException">The path is no way of names here; or a link is at it or on its way, or the way could not be looked at.</exception>
    private string SubmoduleDirectory(string root, string path)
    {
        var directory = Resolved(root, path, carried: true);

        try
        {
            if (UnfollowedFiles.LinkOnTheWay(_fileSystem, Home(root), directory, itself: true) is { } link)
            {
                throw new LinkOnTheWayException(link, directory);
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unwritten($"git was not run for the submodule '{path}' in '{root}'", ex);
        }

        return directory;
    }

    /// <summary>
    /// Whether the <c>.git</c> of <paramref name="directory"/> is a directory a sync made, by its record there
    /// (<see cref="SubmoduleMadeFile"/>), or holds nothing but that record begun: what a making or a removal cut off beside the
    /// record leaves, in which nothing of anybody's is.
    /// </summary>
    private bool IsMadeForASubmodule(string directory)
    {
        var git = Path.Combine(directory, GitFile.Name);

        try
        {
            return _fileSystem.KindOf(git) == PathKind.Directory
                && (_fileSystem.KindOf(Path.Combine(git, SubmoduleMadeFile)) == PathKind.File
                    || IsMadeHolding(_fileSystem.EnumerateFiles(git, recursive: false).Select(file => (Path.GetFileName(file), true))
                        .Concat(_fileSystem.EnumerateDirectories(git).Select(below => (Path.GetFileName(below), false)))));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unread($"whose repository '{git}' is could not be looked at", ex);
        }
    }

    /// <summary>Whether a git directory that holds <paramref name="entries"/> is a sync's: its record is among them, or nothing but that record begun is.</summary>
    /// <param name="entries">Each name there, and whether it is a file.</param>
    private static bool IsMadeHolding(IEnumerable<(string Name, bool File)> entries)
    {
        var others = false;

        foreach (var (name, file) in entries)
        {
            if (file && name == SubmoduleMadeFile)
            {
                return true;
            }

            others |= !file || !TemporaryBeside.Is(name) || !name.StartsWith(SubmoduleMadeFile, StringComparison.Ordinal);
        }

        return !others;
    }

    /// <summary>
    /// Makes the submodule's directory a repository of its own where it is none, recorded as a sync's before git makes it
    /// (<see cref="SubmoduleMadeFile"/>): one cut off between the two is finished by the next, and is a sync's still.
    /// </summary>
    private async Task MakeSubmoduleUnheldAsync(string root, string directory, string objectFormat, CancellationToken cancellationToken)
    {
        var git = Path.Combine(directory, GitFile.Name);

        // The tree has a repository here, so a file that names none is what an earlier release carried of it.
        var nowhere = await NamedNowhereAsync(root, directory).ConfigureAwait(false) is not null;

        try
        {
            if (nowhere)
            {
                UnfollowedFiles.Delete(_fileSystem, Home(root), git);
            }

            UnfollowedFiles.CreateDirectory(_fileSystem, Home(root), directory);

            // Of one that is there and is nobody's too, begun and cut off before its record was in place.
            if (_fileSystem.KindOf(git) == PathKind.None || IsMadeForASubmodule(directory))
            {
                UnfollowedFiles.Write(_fileSystem, Home(root), Path.Combine(git, SubmoduleMadeFile), stream => stream.Write(System.Text.Encoding.UTF8.GetBytes(SubmoduleMade)));
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unwritten($"'{git}' could not be made for the submodule there", ex);
        }

        if (!await SubmoduleIsItsOwnAsync(root, directory, cancellationToken).ConfigureAwait(false))
        {
            await InitialiseRepositoryUnheldAsync(directory, objectFormat, cancellationToken, Home(root)).ConfigureAwait(false);
        }
        else
        {
            ClearBeside(directory, Home(root), cancellationToken);
        }
    }

    /// <summary>
    /// Makes the directory of each submodule <paramref name="submodules"/> names in <paramref name="directory"/>: an entry
    /// whose directory is not there reads to git as a submodule deleted, and one not checked out here is an empty directory.
    /// </summary>
    private void MakeSubmoduleDirectories(string root, string directory, IReadOnlyDictionary<string, string> submodules)
    {
        foreach (var path in submodules.Keys)
        {
            // By the one reading of a path a request carries, from the repository it is in.
            var made = Resolved(directory, path, carried: true);

            try
            {
                UnfollowedFiles.CreateDirectory(_fileSystem, Home(root), made);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw SyncRefusals.Unwritten($"'{made}', the directory of a submodule, could not be made", ex);
            }
        }
    }

    /// <summary>Whether <paramref name="directory"/> is the top of a repository of its own (<see cref="IsItsOwnRepositoryAsync"/>).</summary>
    private Task<bool> SubmoduleIsItsOwnAsync(string root, string directory, CancellationToken cancellationToken)
        => GitOnASubmoduleAsync(
            root,
            directory,
            async (git, repository, _) => await git.GetLocationAsync(repository, cancellationToken).ConfigureAwait(false) is { Prefix.Length: 0 });

    /// <summary>
    /// Runs git on the submodule at <paramref name="directory"/> of the copy, through the copy's own door to git
    /// (<see cref="RepositoryOf(string)"/>): its <c>.git</c> a directory whose history is in it. One more is let through: a file naming
    /// a git directory the copy's own <c>.git/modules</c> keeps, as git keeps a submodule's in a clone a sync took over - in
    /// the copy as any other, by where its links lead. No git there fetches what it lacks (<see cref="IGitClient.FetchingNothing"/>): what it lacks is sent, whatever
    /// that repository's own settings say.
    /// </summary>
    /// <param name="root">The copy.</param>
    /// <param name="directory">The submodule's directory, whole.</param>
    /// <param name="run">Runs git by the client it is given, with the directory and what a write of its git directory is held from, where that is not in it.</param>
    private Task<T> GitOnASubmoduleAsync<T>(string root, string directory, Func<IGitClient, string, string?, Task<T>> run)
        => SyncRefusals.RunOnTheCopyAsync(
            directory,
            async () => await KeptAmongModulesAsync(root, directory).ConfigureAwait(false) is { } kept
                ? await run(_gitClient.FetchingNothing, directory, kept).ConfigureAwait(false)
                : await run(_gitClient.FetchingNothing, RepositoryOf(directory), null).ConfigureAwait(false));

    /// <summary>
    /// The git directory the <c>.git</c> file of <paramref name="directory"/> names, where the copy's own <c>.git/modules</c>
    /// keeps it and its history is its own; <see langword="null"/> otherwise, which the copy's door to git then refuses.
    /// </summary>
    /// <exception cref="HarnessException">It holds a link (<see cref="GitOwnReach.LinkIn"/>), refused as one in the copy's own is; or it could not be looked at.</exception>
    private async Task<string?> KeptAmongModulesAsync(string root, string directory)
    {
        string kept;
        string? link;

        try
        {
            if (_fileSystem.KindOf(Path.Combine(directory, GitFile.Name)) != PathKind.File
                || await GitFile.NamedAsync(_fileSystem, directory, CancellationToken.None).ConfigureAwait(false) is not { } named
                || NestedRepository.IsOnAnotherShare(named, directory))
            {
                return null;
            }

            kept = _fileSystem.ResolveLinks(named);

            if (!(PathContainment.IsStrictlyInside(_fileSystem.ResolveLinks(Path.Combine(RepositoryOf(root, throughout: false), GitFile.Name, "modules")), kept, _platform.PathComparison)
                && Agents.Isolation.AgentIsolation.LeadsToItself(_fileSystem, kept)))
            {
                return null;
            }

            link = GitOwnReach.LinkIn(_fileSystem, kept);

            // Never read through a link of the copy's own.
            if (link is null && GitOwnReach.WorkTreeElsewhere(_fileSystem, kept, directory) is not null)
            {
                return null;
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unread($"git was not run in '{directory}': what its '.git' is could not be looked at", ex);
        }

        return link is null ? kept : throw SyncRefusals.Unwritten($"git was not run in '{directory}', whose repository is '{kept}'", new LinkOnTheWayException(link, link));
    }
}
