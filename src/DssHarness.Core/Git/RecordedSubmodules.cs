using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Git;

/// <summary>A submodule a tree records: an entry of the tree's index, or of the index of a submodule in it.</summary>
/// <param name="Path">Its directory, from the tree's root, with forward separators.</param>
/// <param name="Commit">The commit the entry records, which its own HEAD need not be at.</param>
/// <param name="Repository">Its own repository, where it is checked out; <see langword="null"/> where its directory holds none.</param>
/// <param name="Index">What that repository's index lists, each by its path from the submodule's own root; nothing where there is none to read.</param>
internal sealed record RecordedSubmodule(string Path, string Commit, NestedRepository? Repository, IReadOnlyList<GitIndexEntry> Index)
{
    /// <summary>The submodule its entry is in, by its path from the tree's root; empty where it is the tree's own index.</summary>
    public string In { get; init; } = string.Empty;

    /// <summary>Whether no index records it: a repository standing in the tree by itself, whose <see cref="Commit"/> is empty.</summary>
    public bool Alone { get; init; }
}

/// <summary>
/// The one walk of the submodules a tree records, those in each among them: the tree's index is asked of git, and each
/// submodule's read by the tree's git from a copy the tool made of it (<see cref="NestedRepositoryFiles.ListIndexAsync"/>), so
/// no git of a submodule's own is run, nor what its configuration names. What a directory holds that no index records as a
/// submodule is no part of it, another repository's included.
/// </summary>
internal static class RecordedSubmodules
{
    /// <summary>What the tree's index lists, and every submodule recorded in it at any depth, each after the one it is in.</summary>
    /// <param name="gitClient">Lists the indexes.</param>
    /// <param name="fileSystem">Finds each submodule's repository, through no link.</param>
    /// <param name="root">The tree's root.</param>
    /// <param name="warn">Says what the reading of a submodule's index met and passed over.</param>
    /// <param name="passes">Which submodules are looked at, by path: one that is not is left out with all in it. Every one where null.</param>
    /// <param name="cancellationToken">Stops the walk.</param>
    /// <param name="byRecordAlone">
    /// Whether a submodule whose own repository cannot be read - another program holds its <c>.git</c>, or git reads no index
    /// there - is taken by the entry that records it, with no repository and nothing in it listed, for an asker that wants
    /// where submodules are and not what they hold; it ends the reading where false.
    /// </param>
    /// <exception cref="HarnessException">
    /// git could not list the tree's index; or a submodule's repository could not be looked at, a file failure the harness met.
    /// </exception>
    public static async Task<(IReadOnlyList<GitIndexEntry> Own, IReadOnlyList<RecordedSubmodule> Submodules)> ReadAsync(
        IGitClient gitClient,
        IFileSystem fileSystem,
        string root,
        Action<string> warn,
        Func<string, bool>? passes,
        CancellationToken cancellationToken,
        bool byRecordAlone = false)
    {
        var own = await gitClient.ListIndexAsync(root, cancellationToken).ConfigureAwait(false);

        return (own, await OfIndexAsync(gitClient, fileSystem, root, own, warn, passes, cancellationToken, byRecordAlone: byRecordAlone).ConfigureAwait(false));
    }

    /// <summary>Every submodule <paramref name="own"/>, what the tree's index lists, records, as the reading that lists it finds them; and, where asked for, the repositories no index records.</summary>
    /// <param name="gitClient">Lists each submodule's index.</param>
    /// <param name="fileSystem">Finds each submodule's repository, through no link.</param>
    /// <param name="root">The tree's root.</param>
    /// <param name="own">What the tree's own index lists, as its asker was told it.</param>
    /// <param name="warn">Says what the reading of a submodule's index met and passed over.</param>
    /// <param name="passes">Which submodules are looked at, by path: one that is not is left out with all in it. Every one where null.</param>
    /// <param name="cancellationToken">Stops the walk.</param>
    /// <param name="others">
    /// Every directory below the root that holds a repository, for an asker that wants those no index records too: each comes
    /// after all that are recorded, with what its own index records after it, but one this walk already met by
    /// <paramref name="names"/>.
    /// </param>
    /// <param name="names">How the tree's disk finds a name; as spelt where null.</param>
    /// <param name="byRecordAlone">
    /// Whether a submodule whose own repository cannot be read - another program holds its <c>.git</c>, or git reads no index
    /// there - is taken by the entry that records it, with no repository and nothing in it listed, for an asker that wants
    /// where submodules are and not what they hold; it ends the reading where false.
    /// </param>
    /// <exception cref="HarnessException">A submodule's repository could not be looked at, a file failure the harness met.</exception>
    public static async Task<IReadOnlyList<RecordedSubmodule>> OfIndexAsync(
        IGitClient gitClient,
        IFileSystem fileSystem,
        string root,
        IReadOnlyList<GitIndexEntry> own,
        Action<string> warn,
        Func<string, bool>? passes,
        CancellationToken cancellationToken,
        IReadOnlyList<string>? others = null,
        StringComparer? names = null,
        bool byRecordAlone = false)
    {
        var found = new List<RecordedSubmodule>();
        var files = new NestedRepositoryFiles(gitClient, fileSystem, root, warn);

        // One after another on a queue of its own, so submodules nested however deep are each reached: none is met twice, as
        // no link is gone through and each is a directory below the one before it.
        var open = new Queue<(string In, IReadOnlyList<GitIndexEntry> Index)>([(string.Empty, own)]);
        var met = new HashSet<string>(names ?? StringComparer.Ordinal);

        await WalkAsync().ConfigureAwait(false);

        // In this order one comes after each it is in.
        foreach (var path in (others ?? []).Order(StringComparer.Ordinal))
        {
            if (met.Add(path) && passes?.Invoke(path) != false)
            {
                await LookAsync(path, string.Empty, string.Empty, alone: true).ConfigureAwait(false);
                await WalkAsync().ConfigureAwait(false);
            }
        }

        return found;

        async Task WalkAsync()
        {
            while (open.TryDequeue(out var next))
            {
                // A path in conflict is listed once for each side: its own side's commit is the one its HEAD is compared with.
                foreach (var entry in next.Index
                    .Where(entry => entry.IsSubmodule && entry.Name.IsUtf8)
                    .GroupBy(entry => entry.Path, StringComparer.Ordinal)
                    .Select(sides => sides.MinBy(side => side.Stage switch { 0 => 0, 2 => 1, 1 => 2, _ => 3 })!))
                {
                    var path = next.In.Length == 0 ? entry.Path : $"{next.In}/{entry.Path}";

                    if (passes?.Invoke(path) != false)
                    {
                        met.Add(path);
                        await LookAsync(path, entry.ObjectId, next.In, alone: false).ConfigureAwait(false);
                    }
                }
            }
        }

        async Task LookAsync(string path, string commit, string within, bool alone)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var directory = Path.Combine(root, path);
            NestedRepository? repository = null;
            IReadOnlyList<GitIndexEntry> index = [];

            try
            {
                if (WorktreeInspector.HoldsOwnGitOrUnlooked(fileSystem, directory)
                    && UnfollowedFiles.LinkOnTheWay(fileSystem, root, directory, itself: true) is null)
                {
                    repository = await NestedRepository.AtAsync(fileSystem, directory, cancellationToken).ConfigureAwait(false);
                    index = await files.ListIndexAsync(repository, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (byRecordAlone && (KnownCauses.FileFailure(ex) || (ex is HarnessException unread && KnownCauses.Answerable(unread))))
            {
                repository = null;
                index = [];
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw KnownCauses.UnplacedInOtherWords(
                    ex,
                    why => $"The files of {(alone ? "the repository" : "the submodule")} '{path}' of '{root}' could not be listed: {why}");
            }

            found.Add(new RecordedSubmodule(path, commit, repository, index) { In = within, Alone = alone });

            if (repository is not null)
            {
                open.Enqueue((path, index));
            }
        }
    }

    /// <summary>
    /// The files git tracks in the tree at <paramref name="root"/>, those of each submodule checked out in it by that one's
    /// own index among them: what a build's fingerprint of its inputs and every guard that holds them still watches. By the
    /// tree's index alone, a submodule is one entry that says nothing of a file of it that changed.
    /// </summary>
    /// <param name="gitClient">Lists the indexes.</param>
    /// <param name="fileSystem">Finds each submodule's repository.</param>
    /// <param name="root">The tree's root.</param>
    /// <param name="warn">Says a submodule none of whose files can be watched, and why.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    /// <returns>Each regular file once, from the tree's root with forward separators.</returns>
    /// <exception cref="HarnessException">As <see cref="ReadAsync"/>.</exception>
    public static async Task<IReadOnlyList<string>> ListTrackedFilesAsync(
        this IGitClient gitClient,
        IFileSystem fileSystem,
        string root,
        Action<string> warn,
        CancellationToken cancellationToken)
    {
        var (own, submodules) = await ReadAsync(gitClient, fileSystem, root, warn, passes: null, cancellationToken).ConfigureAwait(false);

        foreach (var unread in submodules.Where(submodule => submodule is { Repository: not null, Index.Count: 0 }))
        {
            warn($"git lists no file in the index of the submodule '{unread.Path}', so nothing in it is watched");
        }

        return [.. Files(own, string.Empty)
            .Concat(submodules.SelectMany(submodule => Files(submodule.Index, submodule.Path + "/")))
            .Distinct(StringComparer.Ordinal)];

        static IEnumerable<string> Files(IReadOnlyList<GitIndexEntry> index, string below)
            => index.Where(entry => entry.IsRegularFile).Select(entry => below + entry.Path);
    }
}
