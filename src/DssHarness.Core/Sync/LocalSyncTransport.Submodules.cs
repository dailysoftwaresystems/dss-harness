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
    private const string SubmoduleMade = "A dssharness sync made this repository for the submodule here, and removes it once the tree has none here.\n";

    /// <inheritdoc/>
    public async Task<IReadOnlyList<SubmoduleHeld>> InspectSubmodulesAsync(string root, IReadOnlyList<SubmoduleAsked> asked, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asked);

        var held = new List<SubmoduleHeld>(asked.Count);
        HashSet<string>? recorded = null;

        foreach (var (path, wanted) in asked)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var directory = SubmoduleDirectory(root, path);
            var made = IsMadeForASubmodule(directory) || await NamesNoRepositoryAsync(root, directory).ConfigureAwait(false);

            if (wanted is null)
            {
                // Whose it is: the copy's index says of one no sync made whether a submodule stood there, and is asked once.
                recorded ??= made ? null
                    : await IsItsOwnRepositoryAsync(root, cancellationToken).ConfigureAwait(false) ? await RecordedSubmodulesAsync(root, cancellationToken).ConfigureAwait(false)
                    : [];
                held.Add(new SubmoduleHeld(Repository: null, made, !made && recorded!.Contains(path)));
                continue;
            }

            var repository = _fileSystem.IsDirectoryOrUnlooked(directory)
                && !await NamesNoRepositoryAsync(root, directory).ConfigureAwait(false)
                && await SubmoduleIsItsOwnAsync(root, directory, cancellationToken).ConfigureAwait(false)
                ? await GitOnASubmoduleAsync(root, directory, (at, _) => _gitClient.ReadHistoryAsync(at, wanted, cancellationToken)).ConfigureAwait(false)
                : null;

            held.Add(new SubmoduleHeld(repository, made, Recorded: false));
        }

        return held;
    }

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
                            async (repository, within) =>
                            {
                                await _gitClient.ReceiveHistoryAsync(repository, piece.Pack, piece.Offset, piece.Bytes, cancellationToken, within).ConfigureAwait(false);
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
                        ? await GitOnASubmoduleAsync(root, directory, (repository, within) => _gitClient.TakeHistoryAsync(repository, taken, cancellationToken, within)).ConfigureAwait(false)
                        : null);

                    MakeSubmoduleDirectories(root, directory, submodule.Index.Submodules);
                    await GitOnASubmoduleAsync(
                            root,
                            directory,
                            async (repository, _) =>
                            {
                                await _gitClient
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
                var gone = new List<(string Path, string Directory, bool File)>(paths.Count);

                // Each asked first, so one that is not a sync's is refused with every one of them as it was.
                foreach (var path in paths)
                {
                    var directory = SubmoduleDirectory(root, path);
                    var file = await NamesNoRepositoryAsync(root, directory).ConfigureAwait(false);

                    gone.Add(file || IsMadeForASubmodule(directory) || !_fileSystem.StandsAtNameOrUnlooked(Path.Combine(directory, GitFile.Name))
                        ? (path, directory, file)
                        : throw SyncRefusals.Unmade(NotMadeByASync(root, path)));
                }

                foreach (var (path, directory, file) in gone)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var git = Path.Combine(directory, GitFile.Name);

                    if (file)
                    {
                        RemoveGitFile(root, git);
                        continue;
                    }

                    try
                    {
                        // Its record last: what a removal cut off part way leaves is then still told for a sync's own.
                        RemoveAllBut(git, [SubmoduleMadeFile], cancellationToken);
                        UnfollowedFiles.DeleteDirectory(_fileSystem, Home(root), git);
                    }
                    catch (Exception ex) when (KnownCauses.FileFailure(ex))
                    {
                        throw SyncRefusals.Unremoved($"'{path}/{GitFile.Name}', the repository a sync made for a submodule, could not be removed from '{root}'", ex);
                    }
                }
            },
            cancellationToken);
    }

    /// <summary>
    /// Whether the <c>.git</c> of <paramref name="directory"/> is a file naming a git directory that is not there: what 0.7.2,
    /// 0.7.3 and 0.8.0 left of a submodule, whose <c>.git</c> file crossed with its files and named one of this tree's. No history
    /// is behind it, and git refuses to run where it is, so a sync puts a repository in its place or takes it away.
    /// </summary>
    private async Task<bool> NamesNoRepositoryAsync(string root, string directory)
    {
        try
        {
            return _fileSystem.KindOf(Path.Combine(directory, GitFile.Name)) == PathKind.File
                && await GitFile.NamedAsync(_fileSystem, directory, CancellationToken.None).ConfigureAwait(false) is { } named
                && !_fileSystem.StandsAtNameOrUnlooked(named);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unread($"what the '.git' of '{directory}' is could not be looked at in '{root}'", ex);
        }
    }

    /// <summary>Removes the <c>.git</c> file <paramref name="git"/>, which names no repository (<see cref="NamesNoRepositoryAsync"/>).</summary>
    private void RemoveGitFile(string root, string git)
    {
        try
        {
            UnfollowedFiles.Delete(_fileSystem, Home(root), git);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unremoved($"'{git}', which names a repository that is not there, could not be removed", ex);
        }
    }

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

    /// <summary>Whether the <c>.git</c> of <paramref name="directory"/> is a directory a sync made, by its record there (<see cref="SubmoduleMadeFile"/>).</summary>
    private bool IsMadeForASubmodule(string directory)
    {
        var git = Path.Combine(directory, GitFile.Name);

        try
        {
            return _fileSystem.KindOf(git) == PathKind.Directory && _fileSystem.KindOf(Path.Combine(git, SubmoduleMadeFile)) == PathKind.File;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unread($"whose repository '{git}' is could not be looked at", ex);
        }
    }

    /// <summary>
    /// Makes the submodule's directory a repository of its own where it is none, recorded as a sync's before git makes it
    /// (<see cref="SubmoduleMadeFile"/>): one cut off between the two is finished by the next, and is a sync's still.
    /// </summary>
    private async Task MakeSubmoduleUnheldAsync(string root, string directory, string objectFormat, CancellationToken cancellationToken)
    {
        var git = Path.Combine(directory, GitFile.Name);

        if (await NamesNoRepositoryAsync(root, directory).ConfigureAwait(false))
        {
            RemoveGitFile(root, git);
        }

        try
        {
            UnfollowedFiles.CreateDirectory(_fileSystem, Home(root), directory);

            if (_fileSystem.KindOf(git) == PathKind.None)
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
            await InitialiseRepositoryUnheldAsync(directory, objectFormat, cancellationToken).ConfigureAwait(false);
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
            async (repository, _) => await _gitClient.GetLocationAsync(repository, cancellationToken).ConfigureAwait(false) is { Prefix.Length: 0 });

    /// <summary>
    /// Runs git on the submodule at <paramref name="directory"/> of the copy, through the copy's own door to git
    /// (<see cref="RepositoryOf"/>): its <c>.git</c> a directory whose history is in it. One more is let through: a file naming
    /// a git directory the copy's own <c>.git/modules</c> keeps, as git keeps a submodule's in a clone a sync took over - in
    /// the copy as any other, by where its links lead.
    /// </summary>
    /// <param name="root">The copy.</param>
    /// <param name="directory">The submodule's directory, whole.</param>
    /// <param name="run">Runs git, given the directory and what a write of its git directory is held from, where that is not in it.</param>
    private Task<T> GitOnASubmoduleAsync<T>(string root, string directory, Func<string, string?, Task<T>> run)
        => SyncRefusals.RunOnTheCopyAsync(
            directory,
            async () => await KeptAmongModulesAsync(root, directory).ConfigureAwait(false) is { } kept
                ? await run(directory, kept).ConfigureAwait(false)
                : await run(RepositoryOf(directory), null).ConfigureAwait(false));

    /// <summary>
    /// The git directory the <c>.git</c> file of <paramref name="directory"/> names, where the copy's own <c>.git/modules</c>
    /// keeps it and its history is its own; <see langword="null"/> otherwise, which the copy's door to git then refuses.
    /// </summary>
    private async Task<string?> KeptAmongModulesAsync(string root, string directory)
    {
        try
        {
            if (_fileSystem.KindOf(Path.Combine(directory, GitFile.Name)) != PathKind.File
                || await GitFile.NamedAsync(_fileSystem, directory, CancellationToken.None).ConfigureAwait(false) is not { } named)
            {
                return null;
            }

            var kept = _fileSystem.ResolveLinks(named);

            return PathContainment.IsStrictlyInside(_fileSystem.ResolveLinks(Path.Combine(RepositoryOf(root), GitFile.Name, "modules")), kept, _platform.PathComparison)
                && Agents.Isolation.AgentIsolation.LeadsToItself(_fileSystem, kept)
                    ? kept
                    : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unread($"git was not run in '{directory}': what its '.git' is could not be looked at", ex);
        }
    }
}
