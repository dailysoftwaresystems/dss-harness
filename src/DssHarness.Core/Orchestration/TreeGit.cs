using DssHarness.Core.Git;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// The one owner of which repository a path of a tree lies in, where work may change submodules of it: each question git is asked of
/// the tree is asked of its own repository and of each submodule in <paramref name="mended"/>, by the paths that lie there, and answered by
/// paths from the tree's root alone - so what weighs, writes or records a path reads a submodule's file as any other. A commit is
/// named as the tree's own: in a submodule it is the one that commit records there. A submodule not named stays one entry of the
/// repository it is in, as git has it, and with none named each question is git's own.
/// </summary>
/// <param name="git">Asks git.</param>
/// <param name="mended">The submodules whose files the work may change, by their paths from the tree's root, with forward separators.</param>
internal sealed class TreeGit(IGitClient git, IReadOnlyList<string> mended)
{
    /// <summary>The commit each commit of a tree records of each submodule, asked once: an id holds the same whenever it is asked. A name that may move is asked anew.</summary>
    private readonly Dictionary<(string Tree, string Commit, string Submodule), string?> _recorded = [];

    /// <summary>The submodules whose files the work may change.</summary>
    public IReadOnlyList<string> Mended { get; } = [.. mended.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>The submodule <paramref name="path"/> lies in, the innermost of those named; null where it lies in the tree's own repository, as a submodule's own entry does.</summary>
    /// <param name="path">A path from the tree's root.</param>
    public string? RepositoryOf(string path)
        => Mended.Where(submodule => path.Length > submodule.Length + 1 && path[submodule.Length] == '/' && path.StartsWith(submodule, StringComparison.Ordinal)).MaxBy(submodule => submodule.Length);

    /// <summary>Where git is asked of <paramref name="path"/> of the tree at <paramref name="directory"/>: the root of the repository it lies in, and the path from there.</summary>
    /// <param name="directory">The tree's root.</param>
    /// <param name="path">A path from it.</param>
    public (string Directory, string Path) PlaceOf(string directory, string path)
        => RepositoryOf(path) is { } submodule ? (At(directory, submodule), path[(submodule.Length + 1)..]) : (directory, path);

    /// <inheritdoc cref="IGitClient.FindIgnoredAsync"/>
    public async Task<IReadOnlySet<string>> FindIgnoredAsync(string directory, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (submodule, own) in ByRepository(paths))
        {
            found.UnionWith((await git.FindIgnoredAsync(At(directory, submodule), own, cancellationToken).ConfigureAwait(false)).Select(path => From(submodule, path)));
        }

        return found;
    }

    /// <inheritdoc cref="IGitClient.HeldAtAsync"/>
    public async Task<IReadOnlyDictionary<string, GitHeld>> HeldAtAsync(string directory, string commit, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var held = new Dictionary<string, GitHeld>(StringComparer.Ordinal);

        foreach (var (submodule, own) in ByRepository(paths))
        {
            if (await CommitInAsync(directory, commit, submodule, cancellationToken).ConfigureAwait(false) is not { } there)
            {
                foreach (var path in own)
                {
                    held[From(submodule, path)] = GitHeld.Nothing;
                }

                continue;
            }

            foreach (var (path, entry) in await git.HeldAtAsync(At(directory, submodule), there, own, cancellationToken).ConfigureAwait(false))
            {
                held[From(submodule, path)] = entry;
            }
        }

        return held;
    }

    /// <inheritdoc cref="IGitClient.IgnoresCaseAsync"/>
    public Task<bool> IgnoresCaseAsync(string directory, CancellationToken cancellationToken) => git.IgnoresCaseAsync(directory, cancellationToken);

    /// <summary>
    /// The paths of <see cref="IGitClient.ListChangedSinceAsync"/>, and those git was told not to look at (assume-unchanged, skip-worktree) whose file is changed all the same
    /// (<see cref="ListMarkedChangedAsync"/>): what a person or an agent changed is theirs whatever git was told, and git's diff passes over it. One changed back to what the commit holds, with
    /// another in the index, is among them too, and so is held for changed rather than written over.
    /// </summary>
    /// <param name="directory">The work tree's root.</param>
    /// <param name="commit">The commit it is compared with.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <param name="marked">What <see cref="ListMarkedChangedAsync"/> already answered of the tree, which is then not asked again; null where nothing did.</param>
    public async Task<IReadOnlySet<string>> ListChangedSinceAsync(string directory, string commit, CancellationToken cancellationToken, IReadOnlyList<GitName>? marked = null)
    {
        var changed = new HashSet<string>(await git.ListChangedSinceAsync(directory, commit, cancellationToken).ConfigureAwait(false), StringComparer.Ordinal);

        await foreach (var (submodule, there) in RecordedAsync(directory, commit, cancellationToken).ConfigureAwait(false))
        {
            changed.UnionWith((await git.ListChangedSinceAsync(At(directory, submodule), there, cancellationToken).ConfigureAwait(false)).Select(path => From(submodule, path)));
        }

        changed.UnionWith(GitName.PathsOf(marked ?? await ListMarkedChangedAsync(directory, cancellationToken).ConfigureAwait(false)));

        return changed;
    }

    /// <summary>The names of <see cref="IGitClient.ListMarkedNamesChangedAsync"/>, those of each submodule it looks into among them.</summary>
    /// <param name="directory">The work tree's root.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    public async Task<IReadOnlyList<GitName>> ListMarkedChangedAsync(string directory, CancellationToken cancellationToken)
    {
        List<GitName> changed = [.. await git.ListMarkedNamesChangedAsync(directory, cancellationToken).ConfigureAwait(false)];

        foreach (var submodule in Mended)
        {
            changed.AddRange((await git.ListMarkedNamesChangedAsync(At(directory, submodule), cancellationToken).ConfigureAwait(false)).Select(name => From(submodule, name)));
        }

        return changed;
    }

    /// <inheritdoc cref="IGitClient.ListEntriesAtAsync"/>
    public async Task<IReadOnlyDictionary<string, GitEntry>> ListEntriesAtAsync(string directory, string commit, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var entries = new Dictionary<string, GitEntry>(StringComparer.Ordinal);

        foreach (var (submodule, own) in ByRepository(paths))
        {
            if (await CommitInAsync(directory, commit, submodule, cancellationToken).ConfigureAwait(false) is { } there)
            {
                foreach (var (path, entry) in await git.ListEntriesAtAsync(At(directory, submodule), there, own, cancellationToken).ConfigureAwait(false))
                {
                    entries[From(submodule, path)] = entry;
                }
            }
        }

        return entries;
    }

    /// <inheritdoc cref="IGitClient.ListFilesAtCommitAsync"/>
    public async Task<IReadOnlyList<GitName>> ListFilesAtCommitAsync(string directory, string commit, CancellationToken cancellationToken)
    {
        List<GitName> files = [.. await git.ListFilesAtCommitAsync(directory, commit, cancellationToken).ConfigureAwait(false)];

        await foreach (var (submodule, there) in RecordedAsync(directory, commit, cancellationToken).ConfigureAwait(false))
        {
            files.AddRange((await git.ListFilesAtCommitAsync(At(directory, submodule), there, cancellationToken).ConfigureAwait(false)).Select(name => From(submodule, name)));
        }

        return files;
    }

    /// <inheritdoc cref="IGitClient.ListHeldAsAtAsync"/>
    public async Task<IReadOnlySet<string>> ListHeldAsAtAsync(string directory, string commit, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var held = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (submodule, own) in ByRepository(paths))
        {
            if (await CommitInAsync(directory, commit, submodule, cancellationToken).ConfigureAwait(false) is { } there)
            {
                held.UnionWith((await git.ListHeldAsAtAsync(At(directory, submodule), there, own, cancellationToken).ConfigureAwait(false)).Select(path => From(submodule, path)));
            }
        }

        return held;
    }

    /// <inheritdoc cref="IGitClient.ListHeldInHistoryAsync"/>
    public async Task<GitPathHistory> ListHeldInHistoryAsync(string directory, string tip, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var held = new Dictionary<string, IReadOnlyList<GitHeldAt>>(StringComparer.Ordinal);
        var commits = 0;

        foreach (var (submodule, own) in ByRepository(paths))
        {
            if (await CommitInAsync(directory, tip, submodule, cancellationToken).ConfigureAwait(false) is not { } there)
            {
                foreach (var path in own)
                {
                    held[From(submodule, path)] = [];
                }

                continue;
            }

            var history = await git.ListHeldInHistoryAsync(At(directory, submodule), there, own, cancellationToken).ConfigureAwait(false);
            commits += history.Commits;

            foreach (var (path, versions) in history.Held)
            {
                held[From(submodule, path)] = versions;
            }
        }

        return new(held, commits);
    }

    /// <inheritdoc cref="IGitClient.ListIndexAsync(string, CancellationToken, NestedRepository?)"/>
    public async Task<IReadOnlyList<GitIndexEntry>> ListIndexAsync(string directory, CancellationToken cancellationToken)
    {
        List<GitIndexEntry> entries = [.. await git.ListIndexAsync(directory, cancellationToken).ConfigureAwait(false)];

        foreach (var submodule in Mended)
        {
            entries.AddRange((await git.ListIndexAsync(At(directory, submodule), cancellationToken).ConfigureAwait(false)).Select(entry => entry with { Name = From(submodule, entry.Name) }));
        }

        return entries;
    }

    /// <inheritdoc cref="IGitClient.ListNamesChangedBetweenAsync"/>
    public async Task<IReadOnlyList<GitName>> ListNamesChangedBetweenAsync(string directory, string from, string to, CancellationToken cancellationToken)
    {
        List<GitName> names = [.. await git.ListNamesChangedBetweenAsync(directory, from, to, cancellationToken).ConfigureAwait(false)];

        foreach (var submodule in Mended)
        {
            var before = await CommitInAsync(directory, from, submodule, cancellationToken).ConfigureAwait(false);
            var after = await CommitInAsync(directory, to, submodule, cancellationToken).ConfigureAwait(false);

            if (before == after)
            {
                continue;
            }

            // Where one of the two records no such submodule, every file the other's holds changed.
            var changed = before is not null && after is not null
                ? await git.ListNamesChangedBetweenAsync(At(directory, submodule), before, after, cancellationToken).ConfigureAwait(false)
                : await git.ListFilesAtCommitAsync(At(directory, submodule), (before ?? after)!, cancellationToken).ConfigureAwait(false);
            names.AddRange(changed.Select(name => From(submodule, name)));
        }

        return names;
    }

    /// <inheritdoc cref="IGitClient.ListNamesChangedSinceAsync"/>
    public async Task<IReadOnlyList<GitName>> ListNamesChangedSinceAsync(string directory, string commit, CancellationToken cancellationToken)
    {
        List<GitName> names = [.. await git.ListNamesChangedSinceAsync(directory, commit, cancellationToken).ConfigureAwait(false)];

        await foreach (var (submodule, there) in RecordedAsync(directory, commit, cancellationToken).ConfigureAwait(false))
        {
            names.AddRange((await git.ListNamesChangedSinceAsync(At(directory, submodule), there, cancellationToken).ConfigureAwait(false)).Select(name => From(submodule, name)));
        }

        return names;
    }

    /// <inheritdoc cref="IGitClient.ListStagedIdsAsync"/>
    public async Task<IReadOnlyList<string>> ListStagedIdsAsync(string directory, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        if (Mended.Count == 0)
        {
            return await git.ListStagedIdsAsync(directory, paths, cancellationToken).ConfigureAwait(false);
        }

        var ids = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (submodule, own) in ByRepository(paths))
        {
            foreach (var (path, id) in own.Zip(await git.ListStagedIdsAsync(At(directory, submodule), own, cancellationToken).ConfigureAwait(false)))
            {
                ids[From(submodule, path)] = id;
            }
        }

        return [.. paths.Select(path => ids[path])];
    }

    /// <inheritdoc cref="IGitClient.ReadStatusAsync(string, IReadOnlyList{string}, CancellationToken)"/>
    public async Task<IReadOnlyList<GitStatusEntry>> ReadStatusAsync(string directory, IReadOnlyList<string> leftOut, CancellationToken cancellationToken)
        => [.. await git.ReadStatusAsync(directory, leftOut, cancellationToken).ConfigureAwait(false), .. await StatusInMendedAsync(directory, cancellationToken).ConfigureAwait(false)];

    /// <inheritdoc cref="IGitClient.ReadStatusAtHeadAsync(string, IReadOnlyList{string}, CancellationToken)"/>
    public async Task<GitStatusAtHead> ReadStatusAtHeadAsync(string directory, IReadOnlyList<string> leftOut, CancellationToken cancellationToken)
    {
        var (entries, head) = await git.ReadStatusAtHeadAsync(directory, leftOut, cancellationToken).ConfigureAwait(false);

        return new GitStatusAtHead([.. entries, .. await StatusInMendedAsync(directory, cancellationToken).ConfigureAwait(false)], head);
    }

    private async Task<IReadOnlyList<GitStatusEntry>> StatusInMendedAsync(string directory, CancellationToken cancellationToken)
    {
        var entries = new List<GitStatusEntry>();

        foreach (var submodule in Mended)
        {
            entries.AddRange((await git.ReadStatusAsync(At(directory, submodule), cancellationToken).ConfigureAwait(false))
                .Select(entry => entry with { Path = From(submodule, entry.Path), Source = entry.Source is { } source ? From(submodule, source) : null }));
        }

        return entries;
    }

    /// <inheritdoc cref="IGitClient.GetStatusAsync(string, CancellationToken)"/>
    public async Task<IReadOnlyList<GitStatusEntry>> GetStatusAsync(string directory, CancellationToken cancellationToken)
    {
        List<GitStatusEntry> entries = [.. await git.GetStatusAsync(directory, cancellationToken).ConfigureAwait(false)];

        foreach (var submodule in Mended)
        {
            entries.AddRange((await git.GetStatusAsync(At(directory, submodule), cancellationToken).ConfigureAwait(false))
                .Select(entry => entry with { Path = From(submodule, entry.Path), Source = entry.Source is { } source ? From(submodule, source) : null }));
        }

        return entries;
    }

    /// <inheritdoc cref="IGitClient.ListWorkingFilesAsync(string, CancellationToken)"/>
    public async Task<IReadOnlyList<GitWorkingFile>> ListWorkingFilesAsync(string directory, CancellationToken cancellationToken)
        => [.. await git.ListWorkingFilesAsync(directory, cancellationToken).ConfigureAwait(false), .. await WorkingInMendedAsync(directory, cancellationToken).ConfigureAwait(false)];

    /// <inheritdoc cref="IGitClient.ListWorkingFilesAsync(string, IReadOnlyList{string}, CancellationToken)"/>
    public async Task<IReadOnlyList<GitWorkingFile>> ListWorkingFilesAsync(string directory, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var files = new List<GitWorkingFile>();

        foreach (var (submodule, own) in ByRepository(paths))
        {
            files.AddRange((await git.ListWorkingFilesAsync(At(directory, submodule), own, cancellationToken).ConfigureAwait(false)).Select(file => submodule is null ? file : file with { Name = From(submodule, file.Name) }));
        }

        return files;
    }

    /// <inheritdoc cref="IGitClient.ListWorkingFilesAtHeadAsync"/>
    public async Task<(IReadOnlyList<GitWorkingFile> Files, string? Head)> ListWorkingFilesAtHeadAsync(string directory, CancellationToken cancellationToken)
    {
        var (files, head) = await git.ListWorkingFilesAtHeadAsync(directory, cancellationToken).ConfigureAwait(false);

        return ([.. files, .. await WorkingInMendedAsync(directory, cancellationToken).ConfigureAwait(false)], head);
    }

    /// <inheritdoc cref="IGitClient.HashWorkingFilesAsync"/>
    public async Task<IReadOnlyList<string?>> HashWorkingFilesAsync(string directory, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var ids = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (var (submodule, own) in ByRepository(paths))
        {
            foreach (var (path, id) in own.Zip(await git.HashWorkingFilesAsync(At(directory, submodule), own, cancellationToken).ConfigureAwait(false)))
            {
                ids[From(submodule, path)] = id;
            }
        }

        return [.. paths.Select(path => ids[path])];
    }

    /// <summary>Has the index hold each of <paramref name="paths"/> as <paramref name="commit"/> does, the files left as they are.</summary>
    /// <param name="directory">The tree's root.</param>
    /// <param name="commit">The tree's commit.</param>
    /// <param name="paths">The paths, from the tree's root.</param>
    /// <param name="cancellationToken">Stops git.</param>
    public async Task ResetAsync(string directory, string commit, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        foreach (var (submodule, own) in ByRepository(paths))
        {
            if (await CommitInAsync(directory, commit, submodule, cancellationToken).ConfigureAwait(false) is { } there)
            {
                _ = await git.RunAsync(At(directory, submodule), ["--literal-pathspecs", "reset", "--quiet", there, "--", .. own], cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<IReadOnlyList<GitWorkingFile>> WorkingInMendedAsync(string directory, CancellationToken cancellationToken)
    {
        var files = new List<GitWorkingFile>();

        foreach (var submodule in Mended)
        {
            files.AddRange((await git.ListWorkingFilesAsync(At(directory, submodule), cancellationToken).ConfigureAwait(false)).Select(file => file with { Name = From(submodule, file.Name) }));
        }

        return files;
    }

    /// <inheritdoc cref="IGitClient.ResolveCommitAsync"/>
    public Task<string?> ResolveCommitAsync(string directory, string reference, CancellationToken cancellationToken) => git.ResolveCommitAsync(directory, reference, cancellationToken);

    /// <inheritdoc cref="IGitClient.CheckOutAtAsync"/>
    public async Task CheckOutAtAsync(string directory, string commit, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        foreach (var (submodule, own) in ByRepository(paths))
        {
            if (await CommitInAsync(directory, commit, submodule, cancellationToken).ConfigureAwait(false) is { } there)
            {
                await git.CheckOutAtAsync(At(directory, submodule), there, own, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc cref="IGitClient.CheckedOutAsync"/>
    public Task<T> CheckedOutAsync<T>(string directory, string path, string blob, bool executable, Func<string, Task<T>> use, CancellationToken cancellationToken)
    {
        var place = PlaceOf(directory, path);
        return git.CheckedOutAsync(place.Directory, place.Path, blob, executable, use, cancellationToken);
    }

    /// <summary>
    /// The commit <paramref name="commit"/> of the tree at <paramref name="directory"/> records of <paramref name="submodule"/>, read through each
    /// repository it lies in; <paramref name="commit"/> itself for the tree's own, and null where none is recorded there.
    /// </summary>
    /// <param name="directory">The tree's root.</param>
    /// <param name="commit">The tree's commit.</param>
    /// <param name="submodule">The submodule, by its path from the tree's root; null for the tree's own repository.</param>
    /// <param name="cancellationToken">Stops git.</param>
    public async Task<string?> CommitInAsync(string directory, string commit, string? submodule, CancellationToken cancellationToken)
    {
        if (submodule is null)
        {
            return commit;
        }

        var asked = (directory, commit, submodule);

        if (_recorded.TryGetValue(asked, out var known))
        {
            return known;
        }

        var outer = RepositoryOf(submodule);
        string? recorded = null;

        if (await CommitInAsync(directory, commit, outer, cancellationToken).ConfigureAwait(false) is { } within)
        {
            var path = outer is null ? submodule : submodule[(outer.Length + 1)..];
            var held = await git.ListEntriesAtAsync(At(directory, outer), within, [path], cancellationToken).ConfigureAwait(false);
            recorded = held.TryGetValue(path, out var entry) && entry.IsSubmodule ? entry.ObjectId : null;
        }

        if (GitObjectId.IsWhole(commit))
        {
            _recorded[asked] = recorded;
        }

        return recorded;
    }

    /// <summary>Each submodule named that <paramref name="commit"/> records, with the commit it records there.</summary>
    private async IAsyncEnumerable<(string Submodule, string Commit)> RecordedAsync(string directory, string commit, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var submodule in Mended)
        {
            if (await CommitInAsync(directory, commit, submodule, cancellationToken).ConfigureAwait(false) is { } there)
            {
                yield return (submodule, there);
            }
        }
    }

    /// <summary><paramref name="paths"/> by the repository each lies in, each from that one's root; one of no path is still asked of the tree's own, as git is.</summary>
    private IEnumerable<(string? Submodule, IReadOnlyList<string> Paths)> ByRepository(IReadOnlyList<string> paths)
        => Mended.Count == 0
            ? [(null, paths)]
            : paths.GroupBy(RepositoryOf).Select(group => (group.Key, (IReadOnlyList<string>)[.. group.Select(path => group.Key is { } submodule ? path[(submodule.Length + 1)..] : path)]));

    private static string At(string directory, string? submodule) => submodule is null ? directory : Path.Combine(directory, submodule);

    private static string From(string? submodule, string path) => submodule is null ? path : $"{submodule}/{path}";

    private static GitName From(string submodule, GitName name) => name with { Text = From(submodule, name.Text), Quoted = From(submodule, name.Quoted) };
}
