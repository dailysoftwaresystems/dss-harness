using System.Globalization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Space;

/// <summary>
/// What would be lost with a repository: the one answer to whether nothing would. It is asked of the repository, of each of its
/// submodules down to the last, checked out or not, and of each other repository that lies in what a build made in it. What
/// cannot be asked is raised or said as not known, never passed over as nothing.
/// </summary>
/// <param name="git">Asks what each holds.</param>
/// <param name="fileSystem">Looks for what git does not tell of.</param>
/// <param name="platform">How this machine compares paths.</param>
/// <param name="output">Where an inspection's warnings are said.</param>
public sealed class RepositoryLoss(IGitClient git, IFileSystem fileSystem, IHostPlatform platform, IHarnessOutput output)
{
    private readonly WorktreeInspector _inspector = new(git, fileSystem, platform, output);

    /// <summary>What would be lost with the repository whose main checkout is <paramref name="root"/>, each thing in words; none where nothing would.</summary>
    /// <param name="root">The main checkout.</param>
    /// <param name="items">What is listed of it, which a build or a run makes again, or whose own owner looks after what it holds.</param>
    /// <param name="measures">What the listing measured, which tells the repositories met.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <exception cref="HarnessException">Something could not be asked of git.</exception>
    /// <exception cref="IOException">Something could not be looked at.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look at something.</exception>
    internal Task<IReadOnlyList<string>> OfAsync(string root, IReadOnlyList<SpaceItem> items, FolderMeasures measures, CancellationToken cancellationToken)
        => OfAsync(root, items, measures, fetched: false, cancellationToken);

    /// <summary><see cref="OfAsync(string, IReadOnlyList{SpaceItem}, FolderMeasures, CancellationToken)"/>, of a repository a build <paramref name="fetched"/> too, whose worktrees no list holds.</summary>
    private async Task<IReadOnlyList<string>> OfAsync(string root, IReadOnlyList<SpaceItem> items, FolderMeasures measures, bool fetched, CancellationToken cancellationToken)
    {
        if (await git.GetLocationAsync(root, cancellationToken).ConfigureAwait(false) is not { Prefix.Length: 0 } location)
        {
            return ["what git reads as no repository, so what it holds is not known"];
        }

        var directory = Path.Combine(root, GitFile.Name);

        // One whose repository lies elsewhere is a worktree or a submodule of that one: what it holds is that one's to tell.
        if (!fileSystem.IsDirectoryOrUnlooked(directory))
        {
            return ["work of a repository that lies elsewhere"];
        }

        var held = new List<string?>
        {
            Counted((await git.GetStatusAsync(root, cancellationToken).ConfigureAwait(false)).Count, "changed file", "not committed"),
            await MarkedAsync(root, cancellationToken).ConfigureAwait(false),
        };

        // All that any ref names, notes and stashes among them, and HEAD, which --all takes in only where it is there.
        var head = await git.ResolveCommitAsync(root, "HEAD", cancellationToken).ConfigureAwait(false);

        // In one a build fetched, what its reflog alone names too: the next configuration checks a tag out again over a commit made on no branch.
        held.Add(await CommitsAsync(directory, ["--all", .. fetched ? ["--reflog"] : Array.Empty<string>(), .. head is null ? Array.Empty<string>() : [head]], fetched, cancellationToken).ConfigureAwait(false));
        held.Add(await git.HasStashAsync(directory, cancellationToken).ConfigureAwait(false) ? "a stash" : null);
        held.Add(await IgnoredAsync(root, items, cancellationToken).ConfigureAwait(false));
        held.AddRange(await OfSubmodulesAsync(root, location.GitDirectory, items, histories: true, cancellationToken, fetched).ConfigureAwait(false));
        held.Add(fetched ? WorktreesOf(directory) : null);

        // Only what a build fetched or made: every other kind is this tool's own, removed by an owner that looks after what is in it.
        foreach (var made in items.Where(item => item.Kind is SpaceKind.Build or SpaceKind.BuildOutput && PathContainment.IsStrictlyInside(root, item.Path, platform.PathComparison)))
        {
            held.Add(await InAsync(made.Path, root, measures, cancellationToken).ConfigureAwait(false));
        }

        return [.. held.OfType<string>()];
    }

    /// <summary>What would be lost with the repositories that lie in the folder <paramref name="made"/>, which a build made; <see langword="null"/> where nothing would.</summary>
    /// <param name="made">The folder.</param>
    /// <param name="root">What the paths are said from.</param>
    /// <param name="measures">What was measured already.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <exception cref="HarnessException">Something could not be asked of git.</exception>
    internal async Task<string?> InAsync(string made, string root, FolderMeasures measures, CancellationToken cancellationToken)
    {
        var measure = measures.Of(fileSystem, made, cancellationToken);

        if (measure.Unread is { } unread)
        {
            return $"what is in '{Path.GetRelativePath(root, made)}' is not known: {unread}";
        }

        string? outer = null;

        // One inside another is that one's submodule, or told by its status or by what it ignores.
        foreach (var repository in measure.Repositories.OrderBy(place => place + Path.DirectorySeparatorChar, StringComparer.Ordinal))
        {
            if (outer is not null && PathContainment.IsStrictlyInside(outer, repository, platform.PathComparison))
            {
                continue;
            }

            outer = repository;

            if (await OfAsync(repository, [], measures, fetched: true, cancellationToken).ConfigureAwait(false) is { Count: > 0 } lost)
            {
                return $"the repository '{Path.GetRelativePath(root, repository)}', which holds {ReportText.Listed(lost, "and")}";
            }
        }

        return null;
    }

    /// <summary>
    /// What work would go with the folder <paramref name="made"/>, which a build made: a repository in it that holds any is not made again
    /// by the next one. The one question of every removal of such a folder, whether a person picked it or the tool takes it by itself;
    /// <see langword="null"/> where none would go.
    /// </summary>
    /// <param name="made">The folder.</param>
    /// <param name="root">What the paths are said from.</param>
    /// <param name="measures">What was measured already.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    internal async Task<string?> HeldInAsync(string made, string root, FolderMeasures measures, CancellationToken cancellationToken)
    {
        try
        {
            return await InAsync(made, root, measures, cancellationToken).ConfigureAwait(false) is { } lost ? $"it holds {lost}" : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            return $"whether it holds work is not told: {ex.Message.TrimEnd('.')}";
        }
    }

    /// <summary>
    /// The commits of the repository whose git directory is <paramref name="directory"/> that are on no remote; <see langword="null"/> where
    /// there is none. In one a build <paramref name="fetched"/>, a tag's commit, or one asked for by its hash, came from the remote too though no
    /// branch of it names it, as CMake fetches what a project depends on: so what its logs tell came from there (<see cref="Fetched"/>), and what tags name
    /// where they tell of nothing else, is none of a person's - but what the person whose git this is committed, by what each commit itself says: one made in
    /// a worktree since removed, then checked out by its hash or tagged, looks like a fetched one in every log.
    /// </summary>
    private async Task<string?> CommitsAsync(string directory, IReadOnlyList<string> which, bool fetched, CancellationToken cancellationToken)
    {
        var count = await git.CountRepositoryCommitsAsync(directory, [.. which, "--not", "--remotes"], cancellationToken).ConfigureAwait(false);

        if (count > 0 && fetched)
        {
            var (brought, askedFor, nothing) = Fetched(directory);
            count = await git.CountRepositoryCommitsAsync(directory, [.. which, "--not", "--remotes", .. nothing ? ["--tags"] : Array.Empty<string>()], cancellationToken, [.. brought, .. askedFor]).ConfigureAwait(false);

            if (count == 0)
            {
                count = await git.CountCommittedHereAsync(directory, [.. which, "--not", "--remotes"], cancellationToken, brought).ConfigureAwait(false);
            }
        }

        return Counted(count, "commit", "on no remote");
    }

    /// <summary>
    /// The commits the logs of the repository whose git directory is <paramref name="directory"/> tell a clone or a fetch <c>Brought</c>, those they tell were
    /// <c>AskedFor</c> by their hash, as a build asks for one, and whether they tell of <c>Nothing</c> else, so what a tag names came from the remote
    /// too. A remote's own branch was the remote's wherever a clone or a fetch moved it; what a push moved it to was made here. A
    /// checkout or a fast-forward to a name, and a branch made, tell nothing of whose the commit there is, so it is left out by none of them. A log that
    /// tells of anything more, that was cut, or that is not there leaves out none of what the local ones tell.
    /// </summary>
    private (IReadOnlyList<string> Brought, IReadOnlyList<string> AskedFor, bool Nothing) Fetched(string directory)
    {
        var logs = Path.Combine(directory, "logs");
        var (brought, askedFor) = (new List<string>(), new List<string>());

        if (!fileSystem.IsDirectoryOrUnlooked(logs))
        {
            return (brought, askedFor, false);
        }

        var nothing = fileSystem.IsFileOrUnlooked(Path.Combine(logs, "HEAD"));

        foreach (var log in fileSystem.EnumerateFiles(logs, recursive: true))
        {
            var named = PathContainment.Forward(Path.GetRelativePath(logs, log));

            // The stashes are asked for by themselves.
            if (named == "refs/stash")
            {
                continue;
            }

            var first = true;

            foreach (var line in fileSystem.ReadAllText(log).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                // The commit before and the one after, who and when, and past the tab what moved it. The first one's commit before is none: a log git cut names one.
                if (line.TrimEnd('\r').Split('\t', 2) is not [var moved, var why] || moved.Split(' ', 3) is not [var before, var after, _])
                {
                    nothing = false;
                }
                else if (named.StartsWith("refs/remotes/", StringComparison.Ordinal))
                {
                    if (Tells("clone") || Tells("fetch") || Tells("pull"))
                    {
                        brought.Add(after);
                    }
                }
                else if (first && before.Any(digit => digit != '0'))
                {
                    nothing = false;
                }
                else if (Tells("clone: "))
                {
                    brought.Add(after);
                }
                else if (Tells("checkout: ") && ByItsHash(why, after))
                {
                    askedFor.Add(after);
                }
                else if (!Tells("checkout: ") && !Tells("branch: Created from ") && !why.EndsWith(": Fast-forward", StringComparison.Ordinal))
                {
                    nothing = false;
                }

                first = false;

                bool Tells(string what) => why.StartsWith(what, StringComparison.Ordinal);
            }
        }

        return (brought, nothing ? askedFor : [], nothing);

        // git writes what was asked for as it was asked: "moving from <what> to <what>".
        static bool ByItsHash(string why, string after) => why[(why.LastIndexOf(' ') + 1)..] is { Length: >= 7 } asked && after.StartsWith(asked, StringComparison.Ordinal);
    }

    /// <summary>How many worktrees the repository whose git directory is <paramref name="directory"/> has, which would lose it; <see langword="null"/> where none.</summary>
    private string? WorktreesOf(string directory)
    {
        var worktrees = Path.Combine(directory, "worktrees");

        return fileSystem.IsDirectoryOrUnlooked(worktrees) ? Counted(fileSystem.EnumerateDirectories(worktrees).Count(), "worktree", "of it") : null;
    }

    /// <summary>What would be lost with the submodules of the checkout at <paramref name="root"/>, down to the last.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="gitDirectory">Its git directory, which keeps the submodules' repositories.</param>
    /// <param name="items">What is listed of it.</param>
    /// <param name="histories">Whether their commits and stashes are asked of too, as they are not where the one asking did.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <param name="fetched">Whether a build fetched the repository they are of (<see cref="CommitsAsync"/>).</param>
    internal async Task<IReadOnlyList<string>> OfSubmodulesAsync(string root, string gitDirectory, IReadOnlyList<SpaceItem> items, bool histories, CancellationToken cancellationToken, bool fetched = false)
    {
        var submodules = await _inspector.SubmodulesAsync(root, gitDirectory, cancellationToken).ConfigureAwait(false);
        var held = new List<string>();

        if (histories)
        {
            held.AddRange(submodules.Changes.Select(change => $"work not committed in submodule '{change}'"));
        }

        foreach (var (shown, directory) in submodules.WorkTrees)
        {
            Say(shown, await MarkedAsync(directory, cancellationToken).ConfigureAwait(false));
            Say(shown, await IgnoredAsync(directory, items, cancellationToken).ConfigureAwait(false));
        }

        foreach (var (shown, directory) in histories ? submodules.Repositories : [])
        {
            // A submodule's commits are mostly made on no branch, and an update leaves them named by the reflog alone.
            Say(shown, await CommitsAsync(directory, ["--all", "--reflog"], fetched, cancellationToken).ConfigureAwait(false));
            Say(shown, await git.HasStashAsync(directory, cancellationToken).ConfigureAwait(false) ? "a stash" : null);
            Say(shown, WorktreesOf(directory));
        }

        return held;

        void Say(string shown, string? what)
        {
            if (what is not null)
            {
                held.Add($"{what} in submodule '{shown}'");
            }
        }
    }

    /// <summary>
    /// The commits of the repository at <paramref name="root"/> no branch, tag or remote names any more, so only its reflog does - what an
    /// amended or rebased one was before, or work given up - as a person judges them by: how many, and the newest one's title and day;
    /// <see langword="null"/> where there is none.
    /// </summary>
    /// <param name="root">The main checkout.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <exception cref="HarnessException">git could not be asked.</exception>
    internal async Task<string?> LeftBehindAsync(string root, CancellationToken cancellationToken)
    {
        string[] which = ["--reflog", "--not", "--all", "--remotes"];
        var count = await git.CountRepositoryCommitsAsync(Path.Combine(root, GitFile.Name), which, cancellationToken).ConfigureAwait(false);

        if (count == 0)
        {
            return null;
        }

        // Of two of one second the later one is told by which holds the other, never by the date alone.
        var newest = await git.RunAsync(root, ["log", "-1", "--date-order", "--no-show-signature", "--format=%cs%x00%s", .. which, "--"], cancellationToken: cancellationToken).ConfigureAwait(false);

        return newest.Succeeded && newest.StandardOutput.Trim('\r', '\n').Split('\0') is [var day, var title]
            ? $"{Counted(count, "commit", "that only its reflog names")}, the newest '{ReportText.Printable(title)}' of {day}"
            : throw new HarnessException(GitFailure.Exit, $"the newest commit only its reflog names could not be read: {newest.StandardError.Trim()}");
    }

    /// <summary>
    /// The object folders the repository at <paramref name="root"/> and its submodules' repositories borrow from: as each file of git's names
    /// it, and where that leads.
    /// </summary>
    /// <param name="root">A main checkout.</param>
    /// <exception cref="IOException">One could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read one.</exception>
    internal IReadOnlyList<string> BorrowedBy(string root)
    {
        var borrowed = new List<string>();
        var places = new Stack<string>([Path.Combine(root, GitFile.Name)]);

        while (places.TryPop(out var place))
        {
            var objects = Path.Combine(place, "objects");

            if (!fileSystem.IsDirectoryOrUnlooked(objects))
            {
                // A submodule's name can hold slashes: this folder is a part of one.
                foreach (var below in fileSystem.IsDirectoryOrUnlooked(place) ? fileSystem.EnumerateDirectories(place).Where(below => !fileSystem.IsLink(below)) : [])
                {
                    places.Push(below);
                }

                continue;
            }

            var alternates = Path.Combine(objects, "info", "alternates");

            if (fileSystem.IsFileOrUnlooked(alternates))
            {
                foreach (var line in fileSystem.ReadAllText(alternates).Split('\n').Select(line => line.Trim('\r')).Where(line => line.Length > 0 && line[0] != '#'))
                {
                    var from = Path.TrimEndingDirectorySeparator(Path.GetFullPath(line, objects));

                    borrowed.Add(from);
                    borrowed.Add(fileSystem.ResolveLinks(from));
                }
            }

            places.Push(Path.Combine(place, "modules"));
        }

        return borrowed;
    }

    private async Task<string?> MarkedAsync(string root, CancellationToken cancellationToken)
    {
        var marked = await git.ListMarkedNamesChangedAsync(root, cancellationToken).ConfigureAwait(false);

        return marked.Count == 0 ? null : $"{Counted(marked.Count, "changed file", "git was told not to look at")}, as '{marked[0].Quoted}'";
    }

    /// <summary>What git ignores in the checkout at <paramref name="root"/> that is none of <paramref name="items"/>, which a build or a run makes again; <see langword="null"/> where there is nothing.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="items">What is listed of it.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <exception cref="HarnessException">git could not list it.</exception>
    internal async Task<string?> IgnoredAsync(string root, IReadOnlyList<SpaceItem> items, CancellationToken cancellationToken)
    {
        var ignored = await git.RunAsync(root, ["ls-files", "-z", "--others", "--ignored", "--exclude-standard", "--directory"], cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!ignored.Succeeded)
        {
            throw new HarnessException(GitFailure.Exit, $"what git ignores in it could not be listed: {ignored.StandardError.Trim()}");
        }

        // The checkout itself is no part of what is made in it.
        var made = items.Select(item => Path.TrimEndingDirectorySeparator(item.Path)).Where(path => PathContainment.IsStrictlyInside(root, path, platform.PathComparison)).ToHashSet(StringComparer.FromComparison(platform.PathComparison));
        var ways = made.SelectMany(path => Above(path, root)).ToHashSet(StringComparer.FromComparison(platform.PathComparison));
        var own = ignored.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(name => Path.GetFullPath(name.Replace('/', Path.DirectorySeparatorChar), root)).SelectMany(path => Unmade(path, made, ways)).Where(path => !IsOwnState(root, path)).Take(3).ToList();

        return own.Count > 0
            ? $"what git ignores and nothing makes again: {string.Join(", ", own.Take(2).Select(path => $"'{Path.GetRelativePath(root, path)}'"))}{(own.Count > 2 ? " and more" : string.Empty)}"
            : null;
    }

    /// <summary>What this tool writes for itself in <paramref name="repository"/> and holds no work, evidence or secret: made again, or of no more use, once the repository is gone.</summary>
    private static bool IsOwnState(string repository, string path)
        => HarnessLayout.StateFileNames.Contains(Path.GetFileName(path), StringComparer.Ordinal)
            || OwnState.Any(state => PathContainment.IsInsideOrSame(Path.Combine(repository, state), path, PathCase.Compared));

    private static readonly IReadOnlyList<string> OwnState =
    [
        HarnessLayout.RunsDirectoryRelative,
        HarnessLayout.HostCopiesDirectoryRelative,
        HarnessLayout.SyncPiecesDirectoryRelative,
        HarnessLayout.BuildsSaidDirectoryRelative,
        HarnessLayout.CodebaseGraphDirectoryRelative,
    ];

    /// <summary>The folders from <paramref name="path"/> up to <paramref name="repository"/>, neither among them.</summary>
    private static IEnumerable<string> Above(string path, string repository)
    {
        for (var above = Path.GetDirectoryName(path); above is not null && above.Length > repository.Length; above = Path.GetDirectoryName(above))
        {
            yield return above;
        }
    }

    /// <summary>What at or below <paramref name="path"/> is none of <paramref name="made"/>, looked for only on the ways to them.</summary>
    private IEnumerable<string> Unmade(string path, HashSet<string> made, HashSet<string> ways)
    {
        var place = Path.TrimEndingDirectorySeparator(path);

        return made.Contains(place) || Above(place, string.Empty).Any(made.Contains) ? []
            : ways.Contains(place) ? fileSystem.EnumerateDirectories(place).SelectMany(child => Unmade(child, made, ways)).Concat(fileSystem.EnumerateFiles(place, recursive: false))
            : [place];
    }

    private static string? Counted(int count, string what, string how)
        => count == 0 ? null : $"{count.ToString(CultureInfo.InvariantCulture)} {what}{(count == 1 ? string.Empty : "s")} {how}";
}
