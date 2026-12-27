using DssHarness.Core.Anchors;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>A path of a view that may not hold what the tree without the item's changes holds, and why.</summary>
/// <param name="Path">The path, relative to the tree's root with forward separators; a name that is not UTF-8 as git quotes it.</param>
/// <param name="Why">Why.</param>
public sealed record RerunUntaken(string Path, string Why);

/// <summary>A view of a tree without one work item's changes, written into the copy its red tests are run again in (<see cref="RerunTree"/>).</summary>
/// <param name="Copy">The copy's root, which holds the view.</param>
/// <param name="TakenOut">Each path a side of the item's change was taken out of, in ordinal order.</param>
/// <param name="Untaken">
/// Each path the view may hold otherwise than the tree without the item's changes, with why: a change that cannot be taken
/// out without what others made of the file - left as the tree holds it, never half taken out - a side or a file that
/// could not be read, a path that could not be written; in ordinal order.
/// </param>
/// <param name="Untold">What of the item's changes could not be told and names no path, where any could not; null where everything was.</param>
public sealed record RerunView(string Copy, IReadOnlyList<string> TakenOut, IReadOnlyList<RerunUntaken> Untaken, string? Untold)
{
    /// <summary>Whether the view is the tree without the item's changes: nothing untaken, nothing untold.</summary>
    public bool Whole => Untaken.Count == 0 && Untold is null;
}

/// <summary>
/// One kept copy per tree whose red tests are run again without one work item's changes, and the one owner of its views.
/// </summary>
/// <remarks>
/// <para>
/// The copy is a detached worktree of the commit the tree stands on, in the run's temp (<see cref="OrchestratorLayout.RerunCopy"/>),
/// made by the one owner of such copies (<see cref="IWorktreeService.CreateCopyAsync"/>) under the main tree's lock - its
/// making writes into the repository's git directory, as a fold's commit does - moved to the commit in place where it
/// stands on another (<see cref="IWorktreeService.MoveCopyAsync"/>), what its builds left kept, and made again only where
/// it cannot be moved, saying why, or git no longer records it. It is kept between views and moves, so the builds of the
/// legs run in it stay incremental, and taken away with its agent (<see cref="TakeAwayAsync"/>) or with the run.
/// </para>
/// <para>
/// A view is what each path of the copy is to hold: every path the tree holds otherwise than the commit, tracked or not, as
/// git lists them (<see cref="GitDiffering"/>), with the tree's bytes and bit, read once with no link on the way - and each
/// side of the item's change taken out of it, newest first (<see cref="OwnTakeOut"/>). It is written where the copy holds
/// otherwise and nowhere else - compared by content and bit, so a path the last view left alike keeps its time - and each
/// path the copy holds apart from its commit that the view does not name is put back to the commit. What is to hold no file
/// goes first, so a file and a directory of one name make room for each other. Nothing is read or written through a link:
/// the tree and the copy are both places an isolated process writes. One view of a copy at a time: its caller holds it.
/// </para>
/// </remarks>
/// <param name="worktrees">Makes, finds and takes away the copy.</param>
/// <param name="git">Lists what differs, and puts a path back to the commit.</param>
/// <param name="fileSystem">Reads the tree and writes the copy.</param>
/// <param name="permissions">Says whether the platform keeps a file's bit to run.</param>
/// <param name="platform">How this machine compares paths.</param>
/// <param name="output">Says what of a view's scratch, or of a copy taken away, could not be removed.</param>
/// <param name="takeOut">Takes an item's change of one file out.</param>
public sealed class RerunTree(IWorktreeService worktrees, IGitClient git, IFileSystem fileSystem, IFilePermissions permissions, IHostPlatform platform, IHarnessOutput output, OwnTakeOut takeOut)
{
    /// <summary>The word what a view and a copy's taking away say is said under.</summary>
    public const string Command = "rerun";

    /// <summary>Why a name that is not UTF-8 is untaken.</summary>
    public const string NotUtf8 = "its name is not UTF-8, which a view can neither write nor put back";

    /// <summary>
    /// The copy of <paramref name="tree"/> - <paramref name="agent"/>'s, or the main tree for none - brought to a view of it
    /// without <paramref name="without"/>: the copy made, or moved, to stand on <paramref name="commit"/>, then each
    /// path written as this class says.
    /// </summary>
    /// <param name="layout">The run's layout, whose temp keeps the copy.</param>
    /// <param name="main">The main checkout's root, whose worktree the copy is.</param>
    /// <param name="tree">The tree whose view it is: the agent's worktree, or the main checkout.</param>
    /// <param name="agent">The agent whose tree it is; null for the main tree.</param>
    /// <param name="commit">The commit the tree stands on, as <see cref="IGitClient.ResolveCommitAsync"/> gives it.</param>
    /// <param name="without">What the item changed itself, its sides among it (<see cref="ItemChanges.OfAsync"/>).</param>
    /// <param name="rules">The repository's rules of an anchor id, which an anchor registry's rows are taken out by.</param>
    /// <param name="cancellationToken">Stops the making, the reads and the writes between paths.</param>
    /// <exception cref="HarnessException">
    /// The copy could not be made - by the code its making answered, a place the walk could not see past that stopped it
    /// part way (13) kept as the cause - or git could not list what differs from the commit.
    /// </exception>
    public Task<RerunView> ViewAsync(OrchestratorLayout layout, string main, string tree, string? agent, string commit, ItemOwnChanges without, AnchorIdRules rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(without);

        return ViewAsync(layout, main, tree, agent, commit, [without], rules, cancellationToken);
    }

    /// <summary>
    /// The copy of <paramref name="tree"/> brought to a view of it without the changes of each work item of
    /// <paramref name="without"/> at once: as a view without one item's, every item's sides of a path taken out together,
    /// newest first by the order the run made them (<see cref="ItemFileSides.Place"/>), each by its own item's rule.
    /// </summary>
    /// <param name="layout">The run's layout, whose temp keeps the copy.</param>
    /// <param name="main">The main checkout's root, whose worktree the copy is.</param>
    /// <param name="tree">The tree whose view it is: the agent's worktree, or the main checkout.</param>
    /// <param name="agent">The agent whose tree it is; null for the main tree.</param>
    /// <param name="commit">The commit the tree stands on, as <see cref="IGitClient.ResolveCommitAsync"/> gives it.</param>
    /// <param name="without">What each item changed itself, its sides among it.</param>
    /// <param name="rules">The repository's rules of an anchor id, which an anchor registry's rows are taken out by.</param>
    /// <param name="cancellationToken">Stops the making, the reads and the writes between paths.</param>
    /// <exception cref="HarnessException">
    /// The copy could not be made - by the code its making answered, a place the walk could not see past that stopped it
    /// part way (13) kept as the cause - or git could not list what differs from the commit.
    /// </exception>
    public async Task<RerunView> ViewAsync(OrchestratorLayout layout, string main, string tree, string? agent, string commit, IReadOnlyList<ItemOwnChanges> without, AnchorIdRules rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(main);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);
        ArgumentNullException.ThrowIfNull(without);
        ArgumentNullException.ThrowIfNull(rules);

        var copy = layout.RerunCopy(agent);
        await KeptAsync(main, copy, commit, cancellationToken).ConfigureAwait(false);

        var untaken = new List<RerunUntaken>();
        var doubts = without.SelectMany(item => item.Doubts).ToList();
        var untold = doubts.Where(doubt => doubt.Path is null).Select(doubt => doubt.Why).Distinct(StringComparer.Ordinal).ToList();

        // A path the items' changes doubt is never taken for taken out, whatever else is known of it.
        untaken.AddRange(doubts.Where(doubt => doubt.Path is not null).Select(doubt => new RerunUntaken(doubt.Path!, doubt.Why)));

        // Each path's sides, the newest first, with whose each is: each item's record keeps them oldest first, and the
        // run's order puts several items' in one.
        var sides = new Dictionary<string, List<(string Item, ItemFileSides Side)>>(StringComparer.Ordinal);

        foreach (var (item, side) in without
            .SelectMany(item => item.Sides.Select((side, at) => (Item: item.Spelling, Side: side, At: at)))
            .OrderByDescending(each => each.Side.Place)
            .ThenByDescending(each => each.At)
            .Select(each => (each.Item, each.Side)))
        {
            if (!sides.TryGetValue(side.Path, out var of))
            {
                sides[side.Path] = of = [];
            }

            of.Add((item, side));
        }

        var fromTree = await GitDiffering.NamesAsync(git, tree, commit, cancellationToken).ConfigureAwait(false);
        var inCopy = await GitDiffering.NamesAsync(git, copy, commit, cancellationToken).ConfigureAwait(false);

        untaken.AddRange(fromTree.Concat(inCopy).Where(name => !name.IsUtf8).Select(name => name.Quoted).Distinct(StringComparer.Ordinal).Select(name => new RerunUntaken(name, NotUtf8)));

        var viewed = fromTree.Where(name => name.IsUtf8).Select(name => name.Text).Concat(sides.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var named = viewed.ToHashSet(StringComparer.Ordinal);
        var back = inCopy.Where(name => name.IsUtf8 && !named.Contains(name.Text)).Select(name => name.Text).ToList();
        var wanted = new List<(string Path, ViewFile? Holds)>();
        var taken = new List<string>();
        var lookups = new List<(string Path, UpwardLookup Lookup)>();

        // The tree's files a side is taken out of are kept here, and each merge, until the view is written: in the run's
        // temp, on the copy's volume.
        using var scratch = new ScratchDirectory(fileSystem, Command, why => output.Warn(Command, why), layout.TempDirectory);
        fileSystem.CreateDirectory(scratch.Path);

        foreach (var path in viewed)
        {
            var newest = sides.GetValueOrDefault(path);
            var (held, unread) = await HeldAsync(tree, path, newest is null ? null : scratch.Path, cancellationToken).ConfigureAwait(false);

            if (unread is not null)
            {
                untaken.Add(new RerunUntaken(path, unread));
                continue;
            }

            if (newest is null)
            {
                wanted.Add((path, held));
                continue;
            }

            var outcome = await TakenOutAsync(copy, path, held, newest, rules, scratch.Path, cancellationToken).ConfigureAwait(false);

            if (outcome.Untaken is { } why)
            {
                // Left as the tree holds it, never half taken out: the view says it is not the tree without the item.
                untaken.Add(new RerunUntaken(path, why));
                wanted.Add((path, held));
                continue;
            }

            if (outcome.Taken)
            {
                taken.Add(path);

                if (UpwardLookups.LookedFor(path) is { } lookup)
                {
                    lookups.Add((path, lookup));
                }
            }

            wanted.Add((path, outcome.Holds));
        }

        await WriteAsync(copy, commit, wanted, back, untaken, cancellationToken).ConfigureAwait(false);

        // A file a build looks for above what it builds, taken out, is looked for in the copy as the view left it, then above
        // it: in the main checkout, which holds the copy, where the lookup leaves the copy and one of its name stands there.
        foreach (var (path, lookup) in lookups)
        {
            if (Reached(main, copy, path, lookup) is ({ } above, var imported))
            {
                untaken.Add(new RerunUntaken(path, imported
                    ? $"it is taken out, and the file of its name a build reads above what it builds may import one above itself, where the main checkout holds '{above}' above the copy: the copy would read the main tree's too"
                    : lookup.Reach == UpwardReach.Nearest
                    ? $"it is taken away, and a build looks for it above what it builds, where the main checkout holds '{above}' above the copy: the copy would read the main tree's"
                    : $"it is taken out, and a build reads every file of its name above what it builds, where the main checkout holds '{above}' above the copy: the copy would read the main tree's too"));
            }
        }

        return new RerunView(
            copy,
            taken,
            [.. untaken.OrderBy(path => path.Path, StringComparer.Ordinal)],
            untold.Count == 0 ? null : ReportText.Apart(untold));
    }

    /// <summary>
    /// The main checkout's file of the name <paramref name="lookup"/> is that a build in the copy at or below the directory
    /// <paramref name="path"/> stands in reads, the view written: its lookup walks the copy as the view left it, from that
    /// directory up to the copy's root, going on past each file of its name as the name's reader does
    /// (<see cref="UpwardLookup.GoesOn"/>) - where it reads the nearest alone, a file of its name there is the one read, but
    /// one of MSBuild's that may import one above itself; and where it reads every one above, one there that says the search
    /// ends at it ends it - and leaving the copy, walks the main checkout <paramref name="main"/>, which holds the copy, from
    /// the copy's parent up to its root: the nearest file there, relative to the main checkout's root, and whether the walk
    /// left the copy past a file a reader of the nearest alone may import it from. Above is null where the lookup never
    /// leaves the copy, or the main checkout holds none above it.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="copy">The copy's root.</param>
    /// <param name="path">The path taken out, relative to the tree's root with forward separators.</param>
    /// <param name="lookup">The name it is that a build looks for above what it builds (<see cref="UpwardLookups.LookedFor"/>).</param>
    private (string? Above, bool Imported) Reached(string main, string copy, string path, UpwardLookup lookup)
    {
        var top = Path.GetFullPath(copy).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var root = Path.GetFullPath(main).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var imported = false;

        for (var directory = Path.GetFullPath(Path.Combine(top, path[..^lookup.Name.Length])).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); ; directory = Path.GetDirectoryName(directory)!)
        {
            var file = Path.Combine(directory, lookup.Name);

            if (fileSystem.IsFileOrUnlooked(file))
            {
                if (!GoesOn(lookup, file))
                {
                    return (null, false);
                }

                imported |= lookup.Reach == UpwardReach.Nearest;
            }

            if (string.Equals(directory, top, platform.PathComparison))
            {
                break;
            }
        }

        for (var directory = Path.GetDirectoryName(top); directory is not null; directory = Path.GetDirectoryName(directory))
        {
            var file = Path.Combine(directory, lookup.Name);

            if (fileSystem.IsFileOrUnlooked(file))
            {
                return (PathContainment.Forward(Path.GetRelativePath(root, file)), imported);
            }

            if (string.Equals(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), root, platform.PathComparison))
            {
                break;
            }
        }

        return (null, imported);
    }

    /// <summary>
    /// Whether a search for files of its name goes on past the copy's <paramref name="file"/> (<see cref="UpwardLookup.GoesOn"/>);
    /// true where it cannot be read, so what the search reaches above is weighed.
    /// </summary>
    private bool GoesOn(UpwardLookup lookup, string file)
    {
        try
        {
            return lookup.GoesOn(() => fileSystem.ReadAllText(file));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return true;
        }
    }

    /// <summary>
    /// What each file <paramref name="without"/> changed is in <paramref name="tree"/> with that change taken out of it, as a view holds it (<see cref="ViewAsync(OrchestratorLayout, string, string, string?, string, ItemOwnChanges, AnchorIdRules, CancellationToken)"/>),
    /// with no copy made; or why that is not known.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="without">What the item changed itself, its sides among it.</param>
    /// <param name="rules">The repository's rules of an anchor id.</param>
    /// <param name="temp">Where what is read is kept until it is answered.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    internal async Task<IReadOnlyList<FileBefore>> BeforeAsync(string tree, ItemOwnChanges without, AnchorIdRules rules, string temp, CancellationToken cancellationToken)
    {
        var doubts = without.Doubts.Where(doubt => doubt.Path is not null).GroupBy(doubt => doubt.Path!, StringComparer.Ordinal).ToDictionary(of => of.Key, of => of.First().Why, StringComparer.Ordinal);
        var before = doubts.Select(doubt => new FileBefore(doubt.Key, true, null, doubt.Value)).ToList();

        using var scratch = new ScratchDirectory(fileSystem, Command, why => output.Warn(Command, why), temp);
        fileSystem.CreateDirectory(scratch.Path);

        foreach (var file in without.Sides.Where(side => !doubts.ContainsKey(side.Path)).GroupBy(side => side.Path, StringComparer.Ordinal))
        {
            var (held, unread) = await HeldAsync(tree, file.Key, scratch.Path, cancellationToken).ConfigureAwait(false);
            var taken = unread is not null ? new TakenOut(file.Key, null, false, unread)
                : await TakenOutAsync(tree, file.Key, held, [.. file.Reverse().Select(side => (without.Spelling, side))], rules, scratch.Path, cancellationToken).ConfigureAwait(false);

            before.Add(taken.Untaken is { } why ? new FileBefore(file.Key, true, null, why)
                : taken.Holds is { } was ? FileBefore.Of(file.Key, await fileSystem.ReadAllBytesAsync(was.File, cancellationToken).ConfigureAwait(false))
                : new FileBefore(file.Key, false, null));
        }

        return before;
    }

    /// <summary>
    /// What <paramref name="path"/> is to hold once each side of <paramref name="newest"/> is taken out of
    /// <paramref name="held"/>, newest first: each run of one item's sides by that item's rule (<see cref="OwnTakeOut"/>),
    /// over what the one before it left; where one cannot be taken out, nothing is.
    /// </summary>
    private async Task<TakenOut> TakenOutAsync(string copy, string path, ViewFile? held, List<(string Item, ItemFileSides Side)> newest, AnchorIdRules rules, string scratch, CancellationToken cancellationToken)
    {
        var now = held;
        var taken = false;

        for (var at = 0; at < newest.Count;)
        {
            var item = newest[at].Item;
            var end = at;

            while (end < newest.Count && string.Equals(newest[end].Item, item, StringComparison.Ordinal))
            {
                end++;
            }

            var outcome = await takeOut.OfAsync(copy, item, path, now, [.. newest.GetRange(at, end - at).Select(each => each.Side)], rules, scratch, cancellationToken).ConfigureAwait(false);

            if (outcome.Untaken is not null)
            {
                return outcome with { Taken = taken || outcome.Taken };
            }

            (now, taken, at) = (outcome.Holds, taken || outcome.Taken, end);
        }

        return new TakenOut(path, now, taken, null);
    }

    /// <summary>
    /// Takes away the copy of <paramref name="agent"/>'s tree - or of the main tree, for none - where one is there, as the
    /// one owner of such copies takes one away (<see cref="IWorktreeService.RemoveCopyAsync"/>), under the main tree's lock:
    /// its wait for the lock ends with the step's stop, nothing taken away - the copy left for the next making, which takes
    /// it away first, or for the run's deletion (<see cref="MainTreeWriteLock.TakeAsync"/>) - and once held, the taking away
    /// is never interrupted. What could not be taken away is said, and answered; null where it was, or none was there.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="agent">The agent whose tree's copy it is; null for the main tree's.</param>
    /// <param name="cancellationToken">The step's stop, which ends the wait for the main tree's lock alone.</param>
    /// <exception cref="OperationCanceledException">The stop ended the wait, and nothing was taken away.</exception>
    /// <exception cref="HarnessException">
    /// The taking away stopped part way at a place the walk could not see past (<see cref="CommandOutcome.Untold"/>): raised
    /// in the removal's own code and words - what it left, the place, and how to finish it - the place carried on
    /// (<see cref="KnownCauses.RefusalOf"/>), never said as a copy left, to end the step naming the place.
    /// </exception>
    public async Task<string?> TakeAwayAsync(OrchestratorLayout layout, string main, string? agent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(main);

        var copy = layout.RerunCopy(agent);
        string? left;

        using (await MainTreeWriteLock.TakeAsync(main, cancellationToken).ConfigureAwait(false))
        {
            try
            {
                if (!fileSystem.StandsAtNameOrUnlooked(copy) && await worktrees.FindCopyAsync(main, copy, CancellationToken.None).ConfigureAwait(false) is null)
                {
                    return null;
                }

                var removed = await worktrees.RemoveCopyAsync(main, copy).ConfigureAwait(false);

                // A place that stopped the removal part way is raised in its own words - what it left, the place, and how to
                // finish it - the place carried on.
                removed.Outcome.RaiseUntold();

                left = removed.Succeeded ? null : removed.Outcome.Message.TrimEnd('.');
            }
            catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode) && ex.Untold is null)
            {
                left = $"whether git records a copy there could not be told: {ex.Message.TrimEnd('.')}";
            }
        }

        if (left is not null)
        {
            left = $"the copy '{copy}' red tests were run again in is left: {left}; the run's deletion takes it away";
            output.Warn(Command, left);
        }

        return left;
    }

    /// <summary>
    /// The copy at <paramref name="copy"/> standing on <paramref name="commit"/>: kept where git records it there, detached at
    /// that commit, with its directory a worktree still; moved to it in place, what its builds left kept so they stay
    /// incremental, where it stands detached on another; made - an old one taken away first - where git records none, and
    /// where one it records cannot be moved, saying why its builds start cold.
    /// </summary>
    private async Task KeptAsync(string main, string copy, string commit, CancellationToken cancellationToken)
    {
        using (await MainTreeWriteLock.TakeAsync(main, cancellationToken).ConfigureAwait(false))
        {
            var found = await worktrees.FindCopyAsync(main, copy, cancellationToken).ConfigureAwait(false);
            string? cold;

            if (found is { Branch: null, Commit: { } stands } && fileSystem.KindOf(Path.Combine(copy, ".git")) == PathKind.File)
            {
                // One whose commit names submodules is asked for them all the same: git moves the copy's HEAD before they are
                // placed, so a stop between them left a copy that stands at the commit and holds none, or another's.
                if (string.Equals(stands, commit, StringComparison.OrdinalIgnoreCase) && !fileSystem.StandsAtNameOrUnlooked(Path.Combine(copy, AgentSubmodules.FileName)))
                {
                    return;
                }

                var moved = await worktrees.MoveCopyAsync(main, copy, commit, cancellationToken).ConfigureAwait(false);

                if (moved.Succeeded)
                {
                    return;
                }

                cold = moved.Outcome.Message.TrimEnd('.');
            }
            else
            {
                cold = found switch
                {
                    null => null,
                    { Branch: { } branch } => $"it stands on branch '{branch}', not detached on a commit",
                    { Commit: null } => "git records no commit it stands on",
                    _ => "its directory holds no .git file of a worktree, so git cannot move it",
                };
            }

            if (cold is not null)
            {
                output.Warn(Command, $"the copy red tests are run again in is made again, its builds cold: {cold}");
            }

            var made = await worktrees.CreateCopyAsync(main, copy, commit, cancellationToken).ConfigureAwait(false);

            if (!made.Succeeded)
            {
                throw KnownCauses.RefusalOf(
                    made.Outcome,
                    $"The copy red tests are run again in could not be made of commit {ReportText.Commit(commit)}: {ReportText.Sentence(made.Outcome.Message)}");
            }
        }
    }

    /// <summary>
    /// What the tree holds at <paramref name="path"/>: its file, read once with no link on the way - kept into
    /// <paramref name="keepIn"/> where a side is to be taken out of it, so the take-out reads the run's own copy and never the
    /// tree again - or null for no file there, a directory or what lies below a link among it; or why it cannot be read.
    /// </summary>
    internal async Task<(ViewFile? Held, string? Unread)> HeldAsync(string tree, string path, string? keepIn, CancellationToken cancellationToken)
    {
        var file = Path.Combine(tree, path);

        try
        {
            // Below a link the tree holds nothing; a link of its own at the path is no file, and a view holds files alone.
            if (UnfollowedFiles.LinkOnTheWay(fileSystem, tree, file, itself: false) is not null)
            {
                return (null, null);
            }

            switch (fileSystem.KindOf(file))
            {
                case PathKind.Link:
                    return (null, $"the tree holds a link at '{path}', and a view holds files alone");

                case not PathKind.File:
                    return (null, null);
            }

            var read = UnfollowedFiles.OpenRead(fileSystem, tree, file);

            await using (read.ConfigureAwait(false))
            {
                var executable = UnfollowedFiles.IsExecutable(read) && permissions.KeepsExecutable;

                if (keepIn is null)
                {
                    return (new ViewFile(file, await FileContentHash.OfStreamAsync(read, cancellationToken).ConfigureAwait(false), executable) { Root = tree }, null);
                }

                var kept = Path.Combine(keepIn, Guid.NewGuid().ToString("N"));
                FileContent copied = default;

                fileSystem.WriteAtomic(kept, into => copied = VerifiedFileCopy.Hashed(read, into, cancellationToken), cancellationToken);
                return (new ViewFile(kept, copied.Content, executable), null);
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return (null, $"the tree's '{path}' could not be read: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>
    /// Writes a view into <paramref name="copy"/>: first each path that is to hold no file removed, with the directories that
    /// leaves empty; then each the view does not name put back to <paramref name="commit"/> where the commit holds one there;
    /// then each file written where the copy holds otherwise. A path that cannot be is untaken, and the rest go on.
    /// </summary>
    private async Task WriteAsync(string copy, string commit, IReadOnlyList<(string Path, ViewFile? Holds)> wanted, IReadOnlyList<string> back, List<RerunUntaken> untaken, CancellationToken cancellationToken)
    {
        var entries = back.Count == 0
            ? new Dictionary<string, GitEntry>(StringComparer.Ordinal)
            : await git.ListEntriesAtAsync(copy, commit, back, cancellationToken).ConfigureAwait(false);
        var checkedOut = back.Where(path => entries.TryGetValue(path, out var entry) && entry.IsBlob).ToList();

        foreach (var path in wanted.Where(one => one.Holds is null).Select(one => one.Path).Concat(back.Except(checkedOut, StringComparer.Ordinal)))
        {
            Removed(copy, path, untaken);
        }

        if (checkedOut.Count > 0)
        {
            try
            {
                await git.CheckOutAtAsync(copy, commit, checkedOut, cancellationToken).ConfigureAwait(false);
            }
            catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
            {
                untaken.AddRange(checkedOut.Select(path => new RerunUntaken(path, $"the copy's '{path}' could not be put back as its commit holds it: {ex.Message.TrimEnd('.')}")));
            }
        }

        foreach (var (path, holds) in wanted)
        {
            if (holds is not null)
            {
                await WrittenAsync(copy, path, holds, untaken, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Removes the copy's file at <paramref name="path"/>, where one is there, with the directories that leaves empty.</summary>
    private void Removed(string copy, string path, List<RerunUntaken> untaken)
    {
        var file = Path.Combine(copy, path);

        try
        {
            if (fileSystem.KindOf(file) is PathKind.None or PathKind.Directory)
            {
                return;
            }

            UnfollowedFiles.Delete(fileSystem, copy, file);
            fileSystem.RemoveEmptiedDirectories(copy, Path.GetDirectoryName(file));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            untaken.Add(new RerunUntaken(path, $"the copy's '{path}' could not be removed: {ex.Message.TrimEnd('.')}"));
        }
    }

    /// <summary>
    /// Writes <paramref name="holds"/> at the copy's <paramref name="path"/> where the copy holds otherwise - another content,
    /// another bit where the platform keeps one, a link, or no file - required to be what was read of it.
    /// </summary>
    private async Task WrittenAsync(string copy, string path, ViewFile holds, List<RerunUntaken> untaken, CancellationToken cancellationToken)
    {
        var file = Path.Combine(copy, path);

        try
        {
            var kind = fileSystem.KindOf(file);
            var over = HeldBaseline.AsFound;

            if (kind == PathKind.File && UnfollowedFiles.LinkOnTheWay(fileSystem, copy, file, itself: false) is null)
            {
                var now = await FileIdentity.OfUnfollowedAsync(fileSystem, copy, file, cancellationToken).ConfigureAwait(false);

                if (string.Equals(now.Digest, holds.Digest, StringComparison.OrdinalIgnoreCase) && (!permissions.KeepsExecutable || now.Executable == holds.Executable))
                {
                    return;
                }

                over = HeldBaseline.Of(now.Digest);
            }
            else if (kind == PathKind.Directory)
            {
                // A directory the removals emptied, standing where the file goes, makes room for it.
                fileSystem.RemoveEmptiedDirectories(copy, file);
            }

            _ = holds.Root is { } root
                ? await VerifiedFileCopy.CopyUnfollowedAsync(fileSystem, root, holds.File, copy, file, over, holds.Digest, cancellationToken).ConfigureAwait(false)
                : await VerifiedFileCopy.RewriteUnfollowedAsync(fileSystem, holds.File, copy, file, over, holds.Digest, holds.Executable, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            untaken.Add(new RerunUntaken(path, $"the copy's '{path}' could not be written: {ex.Message.TrimEnd('.')}"));
        }
    }
}
