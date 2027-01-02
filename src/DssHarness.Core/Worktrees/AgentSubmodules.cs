using System.Globalization;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Worktrees;

/// <summary>A submodule a commit records, at any depth, as the main checkout's own repositories say it (<see cref="AgentSubmodules"/>).</summary>
/// <param name="Path">Its directory, from the tree's root, with forward separators.</param>
/// <param name="Commit">The commit recorded.</param>
/// <param name="GitDirectory">Its git directory from the one of the tree it is in, as git places it, with forward separators: <c>modules/&lt;name&gt;</c>, one inside another in that one's.</param>
/// <param name="Url">The address its <c>.gitmodules</c> gives, as written; empty where it gives none.</param>
internal sealed record AgentSubmodule(string Path, string Commit, string GitDirectory, string Url)
{
    /// <summary>The path of the submodule it is in; empty where it is the tree's own.</summary>
    public string In { get; init; } = string.Empty;

    /// <summary>The path of the tree's own submodule it is, or is in: what a person names to bring it.</summary>
    public string Outermost { get; init; } = Path;

    /// <summary>Why the main checkout can lend no file of it, with what brings it, said whole; null where it lends them, and it is placed.</summary>
    public string? Missing { get; init; }

    /// <summary>The format of its objects' ids.</summary>
    public string ObjectFormat { get; init; } = "sha1";

    /// <summary>Whether its history is cut short in the main checkout.</summary>
    public bool Shallow { get; init; }

    /// <summary>Its name, as its <c>.gitmodules</c> gives it.</summary>
    public string Name { get; init; } = Path;

    /// <summary>What the making of a tree says of it.</summary>
    public string Said => Missing is null ? $"submodule '{ReportText.Printable(Path)}' at {ReportText.Commit(Commit)}" : $"submodule '{ReportText.Printable(Path)}' is empty there: {Missing}";
}

/// <summary>
/// The one owner of the submodules of an agent's tree: each one the tree's commit records is placed as git places one - its
/// <c>.git</c> a file naming a git directory below the tree's own <c>modules/</c> - a repository of its own at the commit
/// recorded, holding no object: each is read of the main checkout's repository of the same submodule, which nothing writes
/// but the one ref that keeps that commit alive (<see cref="WorktreeKeepalive"/>).
/// </summary>
/// <remarks>
/// Which submodules there are, at which commit and by which name, is asked of the main checkout's repositories at the tree's
/// commit, and never of the tree, whose index and files the work writes. Nothing is fetched: one the main checkout has not
/// is left the empty directory git makes of it, and said with the command that brings it. Of the main checkout's
/// configuration of a submodule only what says how a file's text is written is carried, read by the tool itself, and none of
/// it included, as whether a program wrote that file depends on what ran before.
/// </remarks>
/// <param name="gitClient">Asks the main checkout's repositories, and checks each submodule out.</param>
/// <param name="fileSystem">Writes the files of each repository, through no link.</param>
internal sealed class AgentSubmodules(IGitClient gitClient, IFileSystem fileSystem)
{
    /// <summary>The file a commit names its submodules in.</summary>
    internal const string FileName = ".gitmodules";

    /// <summary>The settings of a submodule's own in the main checkout that say how a file's text is written, which its repository in an agent's tree is given too.</summary>
    private static readonly HashSet<string> TextKeys = new(StringComparer.Ordinal) { "autocrlf", "eol", "safecrlf" };

    /// <summary>The settings <c>git init</c> probed of the file system a tree is on, which hold for every repository in it.</summary>
    private static readonly HashSet<string> ProbedKeys = new(StringComparer.Ordinal) { "filemode", "symlinks", "ignorecase", "precomposeunicode" };

    /// <summary>
    /// Every submodule <paramref name="commit"/> records, each after the one it is in, however deep, one after another on a
    /// queue of its own: those inside one the main checkout lends nothing of are not known, and it alone is said.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="common">Its common directory, whole.</param>
    /// <param name="commit">The commit, one its repository holds.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <param name="listsUnread">Whether a submodule git could not be asked of is listed with why (<see cref="AgentSubmodule.Missing"/>), for one who only reads; else that is raised, for a tree is made of what this answers.</param>
    /// <exception cref="HarnessException">git could not say what a commit it holds records, or, where <paramref name="listsUnread"/> is false, could not be asked of a submodule.</exception>
    public async Task<IReadOnlyList<AgentSubmodule>> ListAsync(string mainCheckoutRoot, string common, string commit, CancellationToken cancellationToken, bool listsUnread = false)
    {
        var found = new List<AgentSubmodule>();
        var open = new Queue<(AgentSubmodule? In, string Commit, int At)>([(null, commit, -1)]);

        while (open.TryDequeue(out var next))
        {
            try
            {
                Task<GitCommandResult> AskAsync(IReadOnlyList<string> arguments) => next.In is { } within
                    ? gitClient.RunInRepositoryAsync(LenderOf(common, within), arguments, cancellationToken)
                    : gitClient.RunAsync(mainCheckoutRoot, arguments, cancellationToken: cancellationToken);

                var asked = $"the submodules of {ReportText.Commit(next.Commit)}{(next.In is { } of ? $" in '{ReportText.Printable(of.Path)}'" : string.Empty)}";

                // The file is asked for first: most commits hold none, a submodule's above all, and git says no other way that one
                // holds none and not that it could not read it. One that is a link git reads nothing of.
                if (Entries(await AskAsync(["ls-tree", "-z", "--full-tree", next.Commit, "--", FileName]).ConfigureAwait(false), asked) is not [{ Mode: "100644" or "100755" }, ..])
                {
                    continue;
                }

                var named = Named(await AskAsync(["config", "--null", $"--blob={next.Commit}:{FileName}", "--list"]).ConfigureAwait(false), asked);

                foreach (var batch in named.Keys.Order(StringComparer.Ordinal).Chunk(GitClient.CommandLineBatchSize))
                {
                    foreach (var (_, recorded, path) in Entries(await AskAsync(["--literal-pathspecs", "ls-tree", "-z", "--full-tree", next.Commit, "--", .. batch]).ConfigureAwait(false), asked).Where(entry => entry.Mode == "160000"))
                    {
                        if (!named.TryGetValue(path, out var module))
                        {
                            continue;
                        }

                        var one = new AgentSubmodule(next.In is { } outer ? $"{outer.Path}/{path}" : path, recorded, $"{(next.In is { } above ? above.GitDirectory + "/" : string.Empty)}modules/{module.Name}", module.Url)
                        {
                            In = next.In?.Path ?? string.Empty,
                            Outermost = next.In?.Outermost ?? path,
                            Name = module.Name,
                        };

                        try
                        {
                            one = await LentAsync(mainCheckoutRoot, common, one, cancellationToken).ConfigureAwait(false);
                        }
                        catch (HarnessException ex) when (listsUnread && KnownCauses.Answerable(ex))
                        {
                            one = one with { Missing = ex.Message.TrimEnd('.') };
                        }

                        found.Add(one);

                        if (one.Missing is null)
                        {
                            open.Enqueue((one, one.Commit, found.Count - 1));
                        }
                    }
                }
            }
            catch (HarnessException ex) when (listsUnread && next.In is not null && KnownCauses.Answerable(ex))
            {
                // Those inside it are not known then, and it is said for them.
                found[next.At] = next.In with { Missing = ex.Message.TrimEnd('.') };
            }
        }

        return found;
    }

    /// <summary>Every submodule <paramref name="commit"/> of the main checkout records, at any depth, as <see cref="ListAsync"/> lists them.</summary>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="commit">The commit, one its repository holds.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <param name="listsUnread">As <see cref="ListAsync"/> takes it.</param>
    public async Task<IReadOnlyList<AgentSubmodule>> RecordedAsync(string mainCheckoutRoot, string commit, CancellationToken cancellationToken, bool listsUnread = false)
        => await ListAsync(mainCheckoutRoot, await CommonOfAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false), commit, cancellationToken, listsUnread).ConfigureAwait(false);

    /// <summary>
    /// What a move of the tree at <paramref name="tree"/> from <paramref name="from"/> to <paramref name="to"/> has to do to the
    /// submodules in it, before git moves the tree: each that commit <paramref name="to"/> does not record there, or the main
    /// checkout cannot lend, taken out with its git directory, as git's own checkout leaves its files behind and refuses to
    /// write a file where they stand. The tree's own move follows, and <see cref="PlaceMovedAsync"/> after it. git is asked
    /// only where the tree holds a submodule.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="tree">The tree's root: a repository of its own, or a linked worktree of the main checkout's.</param>
    /// <param name="from">The commit the tree stands at, as its record names it; null where none does, and its HEAD is asked.</param>
    /// <param name="to">The commit it is moved to.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <returns>What <paramref name="to"/> records, where it was asked; null where it was not.</returns>
    public async Task<IReadOnlyList<AgentSubmodule>?> TakeOutAsync(string mainCheckoutRoot, string tree, string? from, string to, CancellationToken cancellationToken)
    {
        var place = await PlaceOfAsync(tree, cancellationToken).ConfigureAwait(false);

        if (!HoldsAny(place))
        {
            return null;
        }

        var common = await CommonOfAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false);

        // The tree's own word for where it stands, where no record of the tool's says: what it names is looked up in the main
        // checkout alone.
        from ??= await gitClient.ResolveCommitAsync(tree, "HEAD", cancellationToken).ConfigureAwait(false) ?? to;
        var now = await ListAsync(mainCheckoutRoot, common, to, cancellationToken).ConfigureAwait(false);

        if (from == to)
        {
            return now;
        }

        var kept = now.Where(one => one.Missing is null).ToDictionary(one => (one.Path, one.GitDirectory), one => one.Commit);
        var was = await ListAsync(mainCheckoutRoot, common, from, cancellationToken).ConfigureAwait(false);

        // The outermost last, as those inside it stand in it.
        foreach (var gone in was.Where(one => !kept.ContainsKey((one.Path, one.GitDirectory))).Reverse())
        {
            var gitDirectory = Path.Combine(place.Git, gone.GitDirectory);

            if (fileSystem.KindOf(gitDirectory) != PathKind.Directory)
            {
                continue;
            }

            var at = Path.Combine(tree, gone.Path);

            if (fileSystem.KindOf(at) == PathKind.Directory)
            {
                UnfollowedFiles.DeleteDirectory(fileSystem, tree, at);
                UnfollowedFiles.CreateDirectory(fileSystem, tree, at);
            }

            UnfollowedFiles.DeleteDirectory(fileSystem, place.Anchor, gitDirectory);
        }

        return now;
    }

    /// <summary>
    /// Empties the git directory of each of <paramref name="listed"/> placed in the copy at <paramref name="tree"/>, a repository of its own, of what ran there left - a
    /// tag, a branch, a setting, its index - for <see cref="PlaceMovedAsync"/> to lay it again (<see cref="AgentRepositories.Empty"/>). What ran there and git was told of -
    /// a file staged or committed - and the commit recorded does not hold is taken out first, as nothing tells it apart once the index is gone; a file git was
    /// not told of, as a build leaves it, stays. One with no HEAD, as a stop between the two leaves it, or whose index or HEAD cannot say what they name, is taken out whole.
    /// </summary>
    /// <param name="tree">The copy's root.</param>
    /// <param name="listed">What <see cref="TakeOutAsync"/> answered.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="IOException">A file of one could not be removed.</exception>
    public async Task PutBackAsync(string tree, IReadOnlyList<AgentSubmodule>? listed, CancellationToken cancellationToken)
    {
        foreach (var one in listed ?? [])
        {
            var gitDirectory = Path.Combine(tree, GitFile.Name, one.GitDirectory);

            if (one.Missing is not null || fileSystem.KindOf(gitDirectory) != PathKind.Directory)
            {
                continue;
            }

            var at = Path.Combine(tree, one.Path);

            if (fileSystem.KindOf(Path.Combine(gitDirectory, "HEAD")) == PathKind.File && await ToldOfTakenOutAsync(tree, at, one.Commit, cancellationToken).ConfigureAwait(false))
            {
                AgentRepositories.Empty(fileSystem, tree, gitDirectory);
                continue;
            }

            if (fileSystem.KindOf(at) == PathKind.Directory)
            {
                UnfollowedFiles.DeleteDirectory(fileSystem, tree, at);
                UnfollowedFiles.CreateDirectory(fileSystem, tree, at);
            }

            UnfollowedFiles.DeleteDirectory(fileSystem, tree, gitDirectory);
        }
    }

    /// <summary>
    /// Takes out of the submodule at <paramref name="at"/> each file its own index or HEAD names, which what ran there may have written, and <paramref name="commit"/> does not
    /// hold. They are read to remove by alone, and say nothing of what a file holds; a name that leads out of it, or through a link, is removed by none. Whether all were.
    /// </summary>
    private async Task<bool> ToldOfTakenOutAsync(string tree, string at, string commit, CancellationToken cancellationToken)
    {
        try
        {
            var held = (await gitClient.ListFilesAtCommitAsync(at, commit, cancellationToken).ConfigureAwait(false)).ToHashSet();
            var told = (await gitClient.ListIndexAsync(at, cancellationToken).ConfigureAwait(false)).Where(entry => !entry.IsSubmodule).Select(entry => entry.Name)
                .Concat(await gitClient.ListFilesAtCommitAsync(at, "HEAD", cancellationToken).ConfigureAwait(false));

            foreach (var name in told.Where(name => !held.Contains(name)).Distinct().ToList())
            {
                var file = Path.GetFullPath(Path.Combine(at, name.Text));

                if (!name.IsUtf8 || !PathContainment.IsInsideOrSame(Path.GetFullPath(at), file, PathCase.Compared))
                {
                    return false;
                }

                if (fileSystem.KindOf(file) is PathKind.None or PathKind.Directory)
                {
                    continue;
                }

                UnfollowedFiles.Delete(fileSystem, tree, file);
                fileSystem.RemoveEmptiedDirectories(at, Path.GetDirectoryName(file));
            }

            return true;
        }
        catch (Exception untold) when (KnownCauses.Answerable(untold) || untold is LinkOnTheWayException)
        {
            return false;
        }
    }

    /// <summary>
    /// What the move of the tree at <paramref name="tree"/> from <paramref name="from"/> to <paramref name="to"/> discards of
    /// what an agent changed in its submodules, which no fold takes: a line for each that goes or moves, asked before the move,
    /// naming each file but one git ignores. git is asked only where the tree holds a submodule.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="tree">The tree's root.</param>
    /// <param name="from">The commit the tree stands at, as its record names it.</param>
    /// <param name="to">The commit it is moved to.</param>
    /// <param name="cancellationToken">Stops git.</param>
    public async Task<IReadOnlyList<string>> DiscardedAsync(string mainCheckoutRoot, string tree, string from, string to, CancellationToken cancellationToken)
    {
        var place = await PlaceOfAsync(tree, cancellationToken).ConfigureAwait(false);

        if (from == to || !HoldsAny(place))
        {
            return [];
        }

        var common = await CommonOfAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false);
        var kept = (await ListAsync(mainCheckoutRoot, common, to, cancellationToken).ConfigureAwait(false))
            .Where(one => one.Missing is null)
            .ToDictionary(one => (one.Path, one.GitDirectory), one => one.Commit);
        var said = new List<string>();

        foreach (var one in await ListAsync(mainCheckoutRoot, common, from, cancellationToken).ConfigureAwait(false))
        {
            var moves = kept.TryGetValue((one.Path, one.GitDirectory), out var next);

            if (next != one.Commit && await ChangedInAsync(place, one, cancellationToken).ConfigureAwait(false) is [_, ..] changed)
            {
                // What git tracks is written over; a file it does not track stays, but where the next commit holds one.
                said.Add(moves
                    ? $"submodule '{ReportText.Printable(one.Path)}' moves, and what no fold takes there is discarded, but a file git does not track where its next commit has none: {Names.All(changed)}"
                    : $"submodule '{ReportText.Printable(one.Path)}' goes, and what no fold takes there with it: {Names.All(changed)}");
            }
        }

        return said;
    }

    /// <summary>What an agent changed in the submodule <paramref name="one"/> of the tree at <paramref name="place"/>, as git's status names each path; nothing where it is not placed there.</summary>
    private async Task<IReadOnlyList<string>> ChangedInAsync(TreePlace place, AgentSubmodule one, CancellationToken cancellationToken)
    {
        var at = Path.Combine(place.Tree, one.Path);

        return fileSystem.KindOf(Path.Combine(at, GitFile.Name)) == PathKind.File && fileSystem.KindOf(Path.Combine(place.Git, one.GitDirectory)) == PathKind.Directory
            ? [.. (await gitClient.GetStatusAsync(at, cancellationToken).ConfigureAwait(false)).SelectMany(change => change.Paths).Select(path => path.Quoted)]
            : [];
    }

    /// <summary>
    /// Places the submodules of <paramref name="to"/> in the tree at <paramref name="tree"/>, which git has just moved there: one
    /// that stands there already brought to the commit recorded, and any other placed as at the tree's making.
    /// </summary>
    /// <param name="name">The tree's address, which names each ref.</param>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="tree">The tree's root.</param>
    /// <param name="to">The commit it stands at now.</param>
    /// <param name="listed">What <see cref="TakeOutAsync"/> answered.</param>
    /// <param name="discards">Whether whatever was written in one is discarded, as in the tree of an agent that only reads; else one that stands at its commit is left as it is.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <param name="copy">Whether the tree is a copy of the engine's, whose submodules' git directories were emptied (<see cref="PutBackAsync"/>): each file is told from the commit by what it holds, never by an index written there.</param>
    /// <returns>What is said of each, and why one could not be placed; null where all were.</returns>
    public async Task<(IReadOnlyList<string> Said, string? Failure)> PlaceMovedAsync(string name, string mainCheckoutRoot, string tree, string to, IReadOnlyList<AgentSubmodule>? listed, bool discards, CancellationToken cancellationToken, bool copy = false)
    {
        if (listed is null && !NamesAny(tree))
        {
            return ([], null);
        }

        var common = await CommonOfAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false);
        var now = listed ?? await ListAsync(mainCheckoutRoot, common, to, cancellationToken).ConfigureAwait(false);

        return ([.. SaidIn(tree, now)], await PlaceAsync(name, tree, common, now, discards, cancellationToken, copy).ConfigureAwait(false));
    }

    /// <summary>
    /// What an agent that works in the tree at <paramref name="tree"/>, made at <paramref name="commit"/>, is told and held to of
    /// its submodules. git is asked only where the tree names one.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="tree">The tree's root.</param>
    /// <param name="commit">The commit it was made at or brought to.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <returns>The path of each, at any depth, from the tree's root; and what is said of each that is empty there, with what brings it.</returns>
    public async Task<(IReadOnlyList<string> Paths, IReadOnlyList<string> Empty)> InTreeAsync(string mainCheckoutRoot, string tree, string commit, CancellationToken cancellationToken)
    {
        if (!NamesAny(tree))
        {
            return ([], []);
        }

        var common = await CommonOfAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false);
        var listed = await ListAsync(mainCheckoutRoot, common, commit, cancellationToken).ConfigureAwait(false);

        // One the main checkout fetched since is empty there still, until the tree is next brought to a commit.
        return (
            [.. listed.Select(one => one.Path)],
            [.. listed
                .Where(one => fileSystem.IsDirectoryOrRaise(Path.Combine(tree, one.Path)) && !fileSystem.StandsAtNameOrUnlooked(Path.Combine(tree, one.Path, GitFile.Name)))
                .Select(one => $"{ReportText.Printable(one.Path)}: {one.Missing ?? "fetched in the main checkout since this tree was made"}")]);
    }

    /// <summary>
    /// What an agent changed in each submodule of the tree at <paramref name="tree"/>, which no fold takes, said a line each with
    /// the files; none, with git asked nothing, where the tree holds no submodule.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="tree">The tree's root.</param>
    /// <param name="commit">The commit it was made at or brought to.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <param name="mended">The submodules its work may change, whose changes a fold takes; none where null.</param>
    public async Task<IReadOnlyList<string>> NotFoldedAsync(string mainCheckoutRoot, string tree, string commit, CancellationToken cancellationToken, IReadOnlyList<string>? mended = null)
    {
        var place = await PlaceOfAsync(tree, cancellationToken).ConfigureAwait(false);

        if (!HoldsAny(place))
        {
            return [];
        }

        var common = await CommonOfAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false);
        var said = new List<string>();

        foreach (var one in (await ListAsync(mainCheckoutRoot, common, commit, cancellationToken).ConfigureAwait(false)).Where(one => mended?.Contains(one.Path, StringComparer.Ordinal) != true))
        {
            if (await ChangedInAsync(place, one, cancellationToken).ConfigureAwait(false) is [_, ..] changed)
            {
                said.Add($"submodule '{ReportText.Printable(one.Path)}' holds what no fold takes, as it is a repository of its own: {Names.All(changed)}");
            }
        }

        return said;
    }

    /// <summary>
    /// Removes the ref that keeps a commit alive for the tree <paramref name="name"/> from each of the main checkout's
    /// repositories of its submodules, those of one it has since removed among them; one that is gone keeps none. git is asked
    /// only of a repository that holds the ref, or keeps its refs where the tool does not read them.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="name">The tree's address.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <returns>Each ref that could not be removed, named with its repository, and why.</returns>
    public async Task<IReadOnlyList<(string Ref, string Why)>> ForgetAsync(string mainCheckoutRoot, string name, CancellationToken cancellationToken)
    {
        var left = new List<(string Ref, string Why)>();
        var reference = WorktreeKeepalive.BaseRef(name);
        var open = new Queue<string>();

        try
        {
            open.Enqueue(Path.Combine((await PlaceOfAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false)).Git, "modules"));

            // A submodule's name can hold slashes, so a directory that is no repository is part of one; no link is gone through.
            while (open.TryDequeue(out var modules))
            {
                if (fileSystem.KindOf(modules) != PathKind.Directory)
                {
                    continue;
                }

                foreach (var directory in fileSystem.EnumerateDirectories(modules).Where(directory => fileSystem.KindOf(directory) == PathKind.Directory))
                {
                    if (!fileSystem.StandsAtNameOrUnlooked(Path.Combine(directory, "HEAD")))
                    {
                        open.Enqueue(directory);
                        continue;
                    }

                    open.Enqueue(Path.Combine(directory, "modules"));

                    if (MayHold(directory, reference)
                        && await gitClient.RunInRepositoryAsync(directory, ["update-ref", "-d", reference], cancellationToken).ConfigureAwait(false) is { Succeeded: false } kept)
                    {
                        left.Add(($"{reference} in '{ReportText.Printable(directory)}'", kept.FailureMessage));
                    }
                }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            left.Add(($"{reference} in the submodules of '{ReportText.Printable(mainCheckoutRoot)}'", ex.Message));
        }

        return left;

        bool MayHold(string repository, string asked)
            => fileSystem.StandsAtNameOrUnlooked(Path.Combine(repository, asked))
                || fileSystem.StandsAtNameOrUnlooked(Path.Combine(repository, "reftable"))
                || (fileSystem.IsFileOrUnlooked(Path.Combine(repository, "packed-refs")) && fileSystem.ReadAllText(Path.Combine(repository, "packed-refs")).Contains(asked, StringComparison.Ordinal));
    }

    /// <summary>
    /// What the submodules of <paramref name="commit"/> add to a tree of an agent made at it: the bytes their files come to, and
    /// how long the longest path of one is from the tree's root, a file of its git directory's among them, with the longest
    /// of their git directories, from the repository's. Nothing of one the main checkout lends no file of. A file Git LFS keeps counts for its pointer.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="commit">The commit, which names a submodule.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">git could not say it.</exception>
    public async Task<(long Bytes, int Longest, string? GitDirectory)> MeasureAsync(string mainCheckoutRoot, string commit, CancellationToken cancellationToken)
    {
        var common = await CommonOfAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false);
        var (bytes, longest, deepest) = (0L, 0, (string?)null);

        foreach (var one in (await ListAsync(mainCheckoutRoot, common, commit, cancellationToken).ConfigureAwait(false)).Where(one => one.Missing is null))
        {
            var listed = await gitClient.RunInRepositoryAsync(LenderOf(common, one), ["ls-tree", "-r", "-l", "-z", "--full-tree", one.Commit], cancellationToken).ConfigureAwait(false);
            longest = Math.Max(longest, $"{GitFile.Name}/{one.GitDirectory}/{LongestOfItsOwn}".Length);
            deepest = deepest?.Length >= one.GitDirectory.Length ? deepest : one.GitDirectory;

            // '<mode> <type> <object> <size>TAB<path>', the size padded, and '-' for what is no file.
            foreach (var (fields, path) in Records(listed, $"the files of the submodule '{ReportText.Printable(one.Path)}'"))
            {
                bytes += long.TryParse(fields[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var size) ? size : 0;
                longest = Math.Max(longest, one.Path.Length + 1 + path.Length);
            }
        }

        return (bytes, longest, deepest);
    }

    /// <summary>The longest name git or this owner makes in a submodule's git directory: a mirror and what a build does in it aside.</summary>
    private const string LongestOfItsOwn = "objects/info/alternates.lock";

    /// <summary>What is said of each of <paramref name="submodules"/> that the tree at <paramref name="tree"/> has a directory for: a sparse checkout leaves one out, and an agent may delete it.</summary>
    /// <param name="tree">The tree's root, which stands at their commit.</param>
    /// <param name="submodules">What <see cref="ListAsync"/> listed.</param>
    public IEnumerable<string> SaidIn(string tree, IReadOnlyList<AgentSubmodule> submodules)
        => submodules.Where(one => fileSystem.KindOf(Path.Combine(tree, one.Path)) == PathKind.Directory).Select(one => one.Said);

    /// <summary>A tree, with its own git directory and the directory every name of that one is held from: the tree, or for a linked worktree the common directory.</summary>
    private sealed record TreePlace(string Tree, string Git, string Anchor)
    {
        /// <summary>Whether the tree is a repository of its own, whose configuration is its own too.</summary>
        public bool Own => Anchor == Tree;

        /// <summary>The configuration of the repository it is of.</summary>
        public string Configuration => Path.Combine(Own ? Git : Anchor, "config");
    }

    /// <summary>Whether the tree at <paramref name="tree"/> holds the file its commit names submodules in, looked at with no git started.</summary>
    /// <param name="tree">The tree's root.</param>
    public bool NamesAny(string tree) => fileSystem.IsFileOrUnlooked(Path.Combine(tree, FileName));

    /// <summary>
    /// Whether the commit the tree at <paramref name="tree"/> stands at may record a submodule, looked at with no git started: the tree names one, or holds the repository of one
    /// though the file that names it was taken out - or is no repository of its own, whose submodules' stand elsewhere.
    /// </summary>
    /// <param name="tree">The tree's root.</param>
    public bool MayRecordAny(string tree)
        => NamesAny(tree) || fileSystem.IsFileOrUnlooked(Path.Combine(tree, GitFile.Name)) || fileSystem.IsDirectoryOrUnlooked(Path.Combine(tree, GitFile.Name, "modules"));

    private async Task<TreePlace> PlaceOfAsync(string tree, CancellationToken cancellationToken)
        => await GitFile.NamedAsync(fileSystem, tree, cancellationToken).ConfigureAwait(false) is { } linked
            ? new TreePlace(tree, linked, NestedRepository.SharedBy(linked))
            : new TreePlace(tree, Path.Combine(tree, GitFile.Name), tree);

    /// <summary>The main checkout's common directory, whole: what holds the objects it lends.</summary>
    private async Task<string> CommonOfAsync(string mainCheckoutRoot, CancellationToken cancellationToken)
        => Path.GetDirectoryName(await AgentRepositoryMark.ObjectsOfAsync(gitClient, fileSystem, mainCheckoutRoot, cancellationToken).ConfigureAwait(false))!;

    /// <summary>Whether a submodule was placed in the tree at <paramref name="place"/>: its own <c>modules/</c>, which the isolation makes empty, holds something.</summary>
    private bool HoldsAny(TreePlace place)
    {
        var modules = Path.Combine(place.Git, "modules");

        return fileSystem.IsDirectoryOrRaise(modules) && fileSystem.EnumerateDirectories(modules).Any();
    }

    /// <summary>
    /// Places each submodule <paramref name="submodules"/> lends in the tree at <paramref name="tree"/>, which stands at the
    /// commit they were listed of and holds an empty directory for each: its commit kept alive in the main checkout's
    /// repository of it, its files written, and checked out. One whose directory the tree does not hold - a sparse checkout
    /// leaves it out - is passed over with those inside it. Why one could not be, with the refs written for the tree taken
    /// back; null where all were.
    /// </summary>
    /// <param name="name">The tree's address, which names each ref.</param>
    /// <param name="tree">The tree's root, a repository of its own.</param>
    /// <param name="common">The main checkout's common directory, whole.</param>
    /// <param name="submodules">What <see cref="ListAsync"/> listed.</param>
    /// <param name="discards">Whether whatever was written in one that stands there already is discarded.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <param name="copy">As <see cref="PlaceMovedAsync"/> takes it.</param>
    /// <exception cref="IOException">A file of one could not be written: a link on the way among it.</exception>
    public async Task<string?> PlaceAsync(string name, string tree, string common, IReadOnlyList<AgentSubmodule> submodules, bool discards, CancellationToken cancellationToken, bool copy = false)
    {
        var place = await PlaceOfAsync(tree, cancellationToken).ConfigureAwait(false);
        var stood = HoldsAny(place);
        var placed = new List<AgentSubmodule>();
        var whole = false;

        try
        {
            // git takes nothing out of the directory of one that is no repository there, so what was written in one the main
            // checkout lends nothing of is taken out here.
            foreach (var one in submodules.Where(one => discards && one.Missing is not null && one.In.Length == 0))
            {
                var at = Path.Combine(tree, one.Path);

                if (fileSystem.KindOf(at) == PathKind.Directory)
                {
                    UnfollowedFiles.DeleteDirectory(fileSystem, tree, at);
                    UnfollowedFiles.CreateDirectory(fileSystem, tree, at);
                }
            }

            foreach (var one in submodules.Where(one => one.Missing is null))
            {
                if (!fileSystem.IsDirectoryOrRaise(Path.Combine(tree, one.Path)))
                {
                    continue;
                }

                placed.Add(one);

                if (await PlaceOneAsync(name, place, common, one, submodules, discards, copy, cancellationToken).ConfigureAwait(false) is { } failure)
                {
                    return $"its submodule '{ReportText.Printable(one.Path)}' could not be placed: {failure}";
                }
            }

            // A linked worktree's configuration is the main checkout's, which names its submodules itself.
            if (place.Own)
            {
                Name(tree, submodules, placed);
            }

            whole = true;

            return null;
        }
        finally
        {
            // A move stopped part way is finished by the next, which the refs of what stands there already must outlive.
            if (!whole && !stood)
            {
                foreach (var one in placed)
                {
                    _ = await gitClient.RunInRepositoryAsync(LenderOf(common, one), ["update-ref", "-d", WorktreeKeepalive.BaseRef(name)], CancellationToken.None).ConfigureAwait(false);
                }
            }
        }
    }

    private async Task<string?> PlaceOneAsync(string name, TreePlace place, string common, AgentSubmodule one, IReadOnlyList<AgentSubmodule> submodules, bool discards, bool copy, CancellationToken cancellationToken)
    {
        var lender = LenderOf(common, one);
        var tree = place.Tree;
        var from = copy && fileSystem.KindOf(Path.Combine(place.Git, one.GitDirectory)) == PathKind.Directory
            ? await gitClient.RunInRepositoryAsync(lender, ["rev-parse", "--verify", "--quiet", $"{WorktreeKeepalive.BaseRef(name)}^{{commit}}"], cancellationToken).ConfigureAwait(false)
            : null;

        if (await gitClient.RunInRepositoryAsync(lender, ["update-ref", WorktreeKeepalive.BaseRef(name), one.Commit], cancellationToken).ConfigureAwait(false) is { Succeeded: false } kept)
        {
            return GitFailure.Said($"its commit {ReportText.Commit(one.Commit)} could not be kept alive in '{ReportText.Printable(lender)}': {kept.FailureMessage}", kept);
        }

        var at = Path.Combine(tree, one.Path);
        var gitDirectory = Path.Combine(place.Git, one.GitDirectory);

        // What git takes for a repository: a HEAD, objects and refs, by its own layout of one.
        UnfollowedFiles.CreateDirectory(fileSystem, place.Anchor, Path.Combine(gitDirectory, "objects", GitAlternates.Information));
        UnfollowedFiles.CreateDirectory(fileSystem, place.Anchor, Path.Combine(gitDirectory, "refs", "heads"));
        Write(Path.Combine(gitDirectory, "objects", GitAlternates.Information, GitAlternates.FileName), Path.Combine(lender, "objects") + "\n");
        Write(Path.Combine(gitDirectory, "config"), Configuration(place, lender, at, gitDirectory, one, submodules));

        if (one.Shallow)
        {
            UnfollowedFiles.Copy(fileSystem, lender, Path.Combine(lender, "shallow"), place.Anchor, Path.Combine(gitDirectory, "shallow"));
        }

        var head = Path.Combine(gitDirectory, "HEAD");
        var stands = fileSystem.IsFileOrUnlooked(head) ? Head() : null;

        if (stands is null)
        {
            Write(head, "ref: refs/heads/main\n");
        }

        UnfollowedFiles.Write(fileSystem, tree, Path.Combine(at, GitFile.Name), stream => stream.Write(Encoding.UTF8.GetBytes($"gitdir: {Relative(at, gitDirectory)}\n")));

        if (stands == one.Commit && !discards)
        {
            return null;
        }

        // Without it git would write every file again, and a build in the copy would start over.
        if (from is { Succeeded: true, OutputLines: [var was] }
            && await gitClient.RunAsync(at, AgentRepositories.IndexOf(was), cancellationToken: cancellationToken).ConfigureAwait(false) is { Succeeded: false } unread)
        {
            return GitFailure.Said($"git could not compare its files with {ReportText.Commit(was)}: {unread.FailureMessage}", unread);
        }

        var checkedOut = await gitClient.RunAsync(at, ["checkout", "--quiet", "--force", "--detach", one.Commit], cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!checkedOut.Succeeded)
        {
            return GitFailure.Said($"git could not check out {ReportText.Commit(one.Commit)} in it: {checkedOut.FailureMessage}", checkedOut);
        }

        // Of one just placed too: its directory may have held what an agent wrote there while it was empty.
        if (discards)
        {
            var cleaned = await gitClient.RunAsync(at, ["clean", "--quiet", "--force", "--force", "-d", "-x"], cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!cleaned.Succeeded)
            {
                return GitFailure.Said($"git could not take out of it what it does not track: {cleaned.FailureMessage}", cleaned);
            }

            // A commit made in it is discarded with the rest, so its log, which a deletion reads, says nothing of it.
            var log = Path.Combine(gitDirectory, "logs", "HEAD");

            if (fileSystem.KindOf(log) == PathKind.File)
            {
                UnfollowedFiles.Delete(fileSystem, place.Anchor, log);
            }
        }

        // git's exit code is not taken as proof.
        return Head() == one.Commit ? null : $"it was checked out at {ReportText.Commit(one.Commit)}, and its HEAD names another";

        string Head()
        {
            using var opened = new StreamReader(UnfollowedFiles.OpenRead(fileSystem, place.Anchor, head));

            return opened.ReadToEnd().Trim();
        }

        void Write(string path, string text) => UnfollowedFiles.Write(fileSystem, place.Anchor, path, stream => stream.Write(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>
    /// <paramref name="one"/> with what the main checkout's repository of it says of the commit recorded, by one git that
    /// fetches nothing; or why it lends none.
    /// </summary>
    private async Task<AgentSubmodule> LentAsync(string mainCheckoutRoot, string common, AgentSubmodule one, CancellationToken cancellationToken)
    {
        if (!IsPlaceable(one.Name))
        {
            return one with { Missing = $"its name in {FileName}, '{ReportText.Printable(one.Name)}', is no directory's here" };
        }

        var lender = LenderOf(common, one);

        if (!fileSystem.IsDirectoryOrRaise(Path.Combine(lender, "objects")))
        {
            return one with
            {
                Missing = fileSystem.IsDirectoryOrUnlooked(Path.Combine(mainCheckoutRoot, one.Path, GitFile.Name))
                    ? "the main checkout keeps its repository inside its work tree, where no agent's tree can borrow from it: 'git submodule absorbgitdirs' there moves it to git's own place for it"
                    : $"the main checkout never fetched it: {Brings(one)}",
            };
        }

        var asked = await gitClient
            .RunInRepositoryAsync(lender, ["rev-parse", "--show-object-format", "--is-shallow-repository", $"{one.Commit}^{{commit}}"], cancellationToken)
            .ConfigureAwait(false);

        Answered(asked, one);

        if (!asked.Succeeded || asked.OutputLines is not [var format, var shallow, var commit] || commit != one.Commit)
        {
            return one with { Missing = $"the main checkout's repository of it holds no commit {ReportText.Commit(one.Commit)}: {Brings(one)}" };
        }

        // A partial clone holds a commit whose files it may lack, and fetches each as it is read; the tree's own repository has
        // nowhere to fetch one from. Asked of such a one alone, for the walk is of every object of the commit's tree.
        if (Entries(lender, Path.Combine(lender, "config")).Any(entry => entry is { Section: "extensions", Key: "partialclone" } or { Section: "remote", Key: "promisor" })
            && !await HoldsWholeAsync(lender, one, cancellationToken).ConfigureAwait(false))
        {
            return one with { Missing = $"the main checkout's repository of it, a partial clone, lacks files of commit {ReportText.Commit(one.Commit)}: {Brings(one)}" };
        }

        return one with { ObjectFormat = format, Shallow = shallow == "true" };
    }

    /// <summary>Whether the repository at <paramref name="lender"/> holds every object of the tree of the commit <paramref name="one"/> is recorded at, nothing fetched.</summary>
    private async Task<bool> HoldsWholeAsync(string lender, AgentSubmodule one, CancellationToken cancellationToken)
    {
        var walked = await gitClient
            .RunInRepositoryAsync(lender, ["rev-list", "--objects", "--no-object-names", "--missing=print", $"{one.Commit}^{{tree}}"], cancellationToken)
            .ConfigureAwait(false);

        Answered(walked, one);

        // One it lacks is listed with a '?' before its id; a git that will not say is one whose files are not known to be there.
        return walked.Succeeded && !walked.OutputLines.Any(line => line.StartsWith('?'));
    }

    /// <summary>Raises a question of <paramref name="one"/>'s repository no git answered - this tool would not ask it there, or it did not finish - which is never read as one that lends nothing.</summary>
    private static void Answered(GitCommandResult asked, AgentSubmodule one)
    {
        if (asked.NotAsked || asked.TimedOut)
        {
            throw GitFailure.Of($"git could not be asked what the repository of submodule '{ReportText.Printable(one.Path)}' holds: {asked.FailureSentence}", met: asked);
        }
    }

    /// <summary>What brings a submodule the main checkout lacks, said for whoever works there: the harness fetches nothing itself.</summary>
    private static string Brings(AgentSubmodule one)
        => $"'git submodule update --init --recursive -- {ReportText.Printable(one.Outermost)}' there brings it, for the trees made after";

    /// <summary>The main checkout's repository of <paramref name="one"/>, whole: at git's own place for it, below the common directory.</summary>
    private static string LenderOf(string common, AgentSubmodule one) => Path.GetFullPath(Path.Join(common, one.GitDirectory));

    /// <summary>Whether <paramref name="name"/> is one git makes a directory of below its <c>modules/</c>, which it never leaves: each part of it one name of an entry here.</summary>
    private static bool IsPlaceable(string name)
        => name.Split('/').All(HeldDirectory.IsOneName);

    /// <summary>
    /// The configuration of a submodule's repository in the tree: what <c>git init</c> probed for the tree's own, its work
    /// tree, no housekeeping, the main checkout's settings of its text, its large files read where the main checkout keeps
    /// them and never fetched, and the submodules placed in it, whose addresses git else writes here itself, into a file the
    /// isolation seals.
    /// </summary>
    private string Configuration(TreePlace place, string lender, string at, string gitDirectory, AgentSubmodule one, IReadOnlyList<AgentSubmodule> submodules)
    {
        List<(string, string)> core = [("repositoryformatversion", one.ObjectFormat == "sha1" ? "0" : "1"), ("bare", "false"), ("logAllRefUpdates", "true"), ("worktree", Relative(gitDirectory, at))];
        core.AddRange(Core(place.Anchor, place.Configuration, ProbedKeys));
        core.AddRange(Core(lender, Path.Combine(lender, "config"), TextKeys));

        var text = new StringBuilder(GitConfigText.Section("core", core))
            .Append(GitConfigText.Section("gc", [("auto", "0")]))
            .Append(GitConfigText.Section("maintenance", [("auto", "false")]))
            .Append(GitConfigText.Section("fetch", [("writeCommitGraph", "false")]))
            .Append(GitConfigText.Section("lfs", [("storage", Path.Combine(lender, "lfs")), ("url", new Uri(lender).AbsoluteUri), ("skipDownloadErrors", "true")]));

        if (one.ObjectFormat != "sha1")
        {
            text.Append(GitConfigText.Section("extensions", [("objectFormat", one.ObjectFormat)]));
        }

        foreach (var within in submodules.Where(within => within.Missing is null && within.In == one.Path))
        {
            text.Append(Section(within));
        }

        return text.ToString();
    }

    /// <summary>Names the tree's own submodules in its configuration, as git does where one is brought by <c>git submodule init</c>.</summary>
    private void Name(string tree, IReadOnlyList<AgentSubmodule> submodules, List<AgentSubmodule> placed)
    {
        if (placed.Count == 0)
        {
            return;
        }

        var configuration = Path.Combine(tree, GitFile.Name, "config");
        var named = Entries(tree, configuration).Where(entry => entry is { Section: "submodule", Key: "active", Subsection: not null }).Select(entry => entry.Subsection!).ToHashSet(StringComparer.Ordinal);
        var sections = string.Concat(submodules.Where(one => one is { Missing: null, In.Length: 0 } && !named.Contains(one.Name)).Select(Section));

        if (sections.Length > 0)
        {
            var text = fileSystem.ReadAllText(configuration);
            fileSystem.WriteAllTextAtomic(configuration, (text.EndsWith('\n') ? text : text + "\n") + sections, CancellationToken.None);
        }
    }

    private static string Section(AgentSubmodule one) => GitConfigText.Subsection("submodule", one.Name, [("active", "true"), ("url", one.Url)]);

    /// <summary>The settings of <paramref name="keys"/> the configuration at <paramref name="path"/> itself sets in its core section, the last of each.</summary>
    private IEnumerable<(string Key, string Value)> Core(string root, string path, IReadOnlySet<string> keys)
        => Entries(root, path)
            .Where(entry => entry is { Section: "core", Subsection: null } && keys.Contains(entry.Key))
            .GroupBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(set => (set.Key, set.Last().Value ?? "true"));

    /// <summary>What a configuration file sets, read by the tool through no link; nothing where it is none git reads, which git then refuses itself.</summary>
    private IReadOnlyList<GitConfigEntry> Entries(string root, string path)
    {
        using var opened = UnfollowedFiles.OpenRead(fileSystem, root, path);
        using var bytes = new MemoryStream();
        opened.CopyTo(bytes);

        try
        {
            return GitConfigText.ReadBytes(bytes.ToArray());
        }
        catch (FormatException)
        {
            return [];
        }
    }

    /// <summary>Where <paramref name="to"/> stands from <paramref name="from"/>, as git writes such a path.</summary>
    private static string Relative(string from, string to) => PathContainment.Forward(Path.GetRelativePath(from, to));

    /// <summary>Each submodule a <c>.gitmodules</c> gives a path, by that path: its name and its address as written.</summary>
    private static Dictionary<string, (string Name, string Url)> Named(GitCommandResult listed, string asked)
    {
        Ensure(listed, asked);

        var modules = new Dictionary<string, (string? Path, string Url)>(StringComparer.Ordinal);

        // '<section>.<name>.<key>LF<value>', the section and the key lowercased, a name's own dots among it.
        foreach (var entry in listed.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(entry => entry.Split('\n', 2)))
        {
            if (entry is [var key, var value] && key.StartsWith("submodule.", StringComparison.Ordinal) && key.LastIndexOf('.') is var last && last > "submodule.".Length)
            {
                var name = key["submodule.".Length..last];
                var was = modules.GetValueOrDefault(name, (null, string.Empty));
                modules[name] = key[(last + 1)..] switch { "path" => (value.TrimEnd('/'), was.Url), "url" => (was.Path, value), _ => was };
            }
        }

        var byPath = new Dictionary<string, (string, string)>(StringComparer.Ordinal);

        foreach (var (name, (path, url)) in modules)
        {
            if (!string.IsNullOrEmpty(path))
            {
                byPath[path] = (name, url);
            }
        }

        return byPath;
    }

    /// <summary>The entries <c>git ls-tree -z</c> printed: <c>&lt;mode&gt; &lt;type&gt; &lt;object&gt;TAB&lt;path&gt;</c>.</summary>
    private static List<(string Mode, string Object, string Path)> Entries(GitCommandResult listed, string asked)
        => [.. Records(listed, asked).Where(entry => entry.Fields.Length == 3).Select(entry => (entry.Fields[0], entry.Fields[2], entry.Path))];

    /// <summary>Each record <c>git ls-tree -z</c> printed: the fields before its tab, and its path.</summary>
    private static IEnumerable<(string[] Fields, string Path)> Records(GitCommandResult listed, string asked)
    {
        Ensure(listed, asked);

        return listed.StandardOutput
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Split('\t', 2))
            .Where(entry => entry.Length == 2)
            .Select(entry => (entry[0].Split(' ', StringSplitOptions.RemoveEmptyEntries), entry[1]));
    }

    private static void Ensure(GitCommandResult result, string asked)
    {
        if (!result.Succeeded)
        {
            throw GitFailure.Of($"git could not list {asked}: {result.FailureMessage}", met: result);
        }
    }
}
