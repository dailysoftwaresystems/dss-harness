using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What both sides of the files a run's agents changed themselves hold, kept in the run's own records for the run's life,
/// each content once under its SHA-256 (<see cref="OrchestratorLayout.OwnContentFile"/>): the one place they are kept, and
/// found again. Nothing else holds them once a fold is made - a worktree goes with its agent, and the copies kept beside a
/// seed go as the seed moves on.
/// </summary>
/// <remarks>
/// They are kept byte for byte, as plain files; whether one can be run, or is a link, is said beside its digest
/// (<see cref="FlowOwnSide"/>). A file a commit holds is kept as the main checkout would check it out, by its attributes
/// and never the agent's, for those are the bytes its tree holds it in. A side that cannot be kept is a doubt, and stops
/// nothing. A content is written before anything names it, and one that is kept already is never written again.
/// </remarks>
/// <param name="git">Checks out what a commit holds.</param>
/// <param name="fileSystem">Reads each side, and keeps and reads each content.</param>
/// <param name="permissions">How a content is kept.</param>
/// <param name="main">The main checkout's root.</param>
/// <param name="layout">The run's layout.</param>
internal sealed class OwnContents(IGitClient git, IFileSystem fileSystem, IFilePermissions permissions, string main, OrchestratorLayout layout)
{
    /// <summary>What the three sides of a file a change is taken out of are called.</summary>
    private static readonly GitMergeNames WithoutIt = new("the main tree", "with the change", "without it");

    private readonly KeptContents _kept = new(fileSystem, permissions, layout.OwnContentFile);

    /// <summary>Each content kept or looked for: where it is, or why it is not to be used, so one that many changes name is read once.</summary>
    private readonly Dictionary<string, (string? File, string? Why)> _found = new(StringComparer.Ordinal);

    /// <summary>Where the tree at <paramref name="root"/> holds <paramref name="path"/>.</summary>
    /// <param name="root">The tree.</param>
    /// <param name="path">The path, as git names it.</param>
    public static string In(string root, string path) => Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    /// A file that holds what both trees share under <paramref name="digest"/>: the copy kept beside the agent's seed, or,
    /// where that is gone or changed, the content the run keeps, as it does what an earlier fold left in both. Or why there
    /// is neither, to follow the side it is.
    /// </summary>
    /// <param name="shared">The copies kept beside the agent's seed.</param>
    /// <param name="digest">The SHA-256 the seed records.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public async Task<(string? File, string? Why)> SharedAsync(SharedCopies shared, string digest, CancellationToken cancellationToken)
    {
        string why;

        try
        {
            switch (await shared.FindAsync(digest, cancellationToken).ConfigureAwait(false))
            {
                case { Holds: true } copy:
                    return (copy.File, null);

                case null:
                    why = "no copy of what both trees held was kept";
                    break;

                default:
                    why = "the copy kept of what both trees held no longer holds it";
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            why = $"the copy kept of what both trees held could not be read: {ex.Message.TrimEnd('.')}";
        }

        return (await ContentAsync(digest, cancellationToken).ConfigureAwait(false)).File is { } content ? (content, null) : (null, why);
    }

    /// <summary>
    /// Keeps both sides of each of <paramref name="own"/> and answers them, in its order, each with whether some of what lies
    /// between them may be another's: none of a path whose sides are not given (<see cref="AgentOwnPath.Unread"/>) or hold the
    /// same, nor of one whose sides could not both be kept, which is added to <paramref name="doubts"/>.
    /// </summary>
    /// <param name="own">What the agent changed itself.</param>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="shared">The copies kept beside its seed.</param>
    /// <param name="ownerUnknown">Each path nothing was told of, whose change may be the main tree's.</param>
    /// <param name="doubts">Where each side that could not be kept is added.</param>
    /// <param name="cancellationToken">Stops the reading and the writing.</param>
    public async Task<IReadOnlyList<FlowOwnSides>> KeepAsync(
        IReadOnlyList<AgentOwnPath> own,
        string worktree,
        SharedCopies shared,
        IReadOnlySet<string> ownerUnknown,
        List<FlowOwnDoubt> doubts,
        CancellationToken cancellationToken)
    {
        var committed = await KeepCommittedAsync(own, cancellationToken).ConfigureAwait(false);
        var sides = new List<FlowOwnSides>(own.Count);

        foreach (var path in own)
        {
            var before = path.Before switch
            {
                null => Kept.Nothing,
                TwoChangeAncestor.Shared held => await KeepSharedAsync(shared, held, cancellationToken).ConfigureAwait(false),
                _ => committed[path.Path],
            };
            var after = path.Link is { } target ? await KeepBytesAsync(WholeFiles.BytesOf(target), executable: false, link: true, cancellationToken).ConfigureAwait(false)
                : path.After is { } file ? await KeepFileAsync(file, In(worktree, path.Path), cancellationToken).ConfigureAwait(false)
                : Kept.Nothing;

            var unknown = ownerUnknown.Contains(path.Path) || await HeldAlikeAsync(path, before.Side, after.Side, cancellationToken).ConfigureAwait(false);

            Add(new FlowOwnSides(path.Path, before.Side, after.Side, unknown ? true : null), before.Why, after.Why, sides, doubts);
        }

        return sides;
    }

    /// <summary>
    /// Keeps both sides of each of <paramref name="registries"/> - the main tree's file, and that file as the rows leave it -
    /// and answers them, in its order, as <see cref="KeepAsync"/> does of the agent's files.
    /// </summary>
    /// <param name="registries">Each registry the rows the agent filed change.</param>
    /// <param name="doubts">Where each side that could not be kept is added.</param>
    /// <param name="cancellationToken">Stops the reading and the writing.</param>
    public async Task<IReadOnlyList<FlowOwnSides>> KeepRegistriesAsync(IReadOnlyList<AgentOwnRegistry> registries, List<FlowOwnDoubt> doubts, CancellationToken cancellationToken)
    {
        var sides = new List<FlowOwnSides>(registries.Count);

        foreach (var registry in registries)
        {
            var before = await KeepFileAsync(registry.Before, In(main, registry.Path), cancellationToken).ConfigureAwait(false);
            var after = await KeepBytesAsync(WholeFiles.BytesOf(registry.After), registry.Before.Executable, link: false, cancellationToken).ConfigureAwait(false);

            Add(new FlowOwnSides(registry.Path, before.Side, after.Side, Rows: true), before.Why, after.Why, sides, doubts);
        }

        return sides;
    }

    /// <summary>Where the content of <paramref name="side"/> is kept, read again and hashed; or why it is not to be used, to follow the side it is.</summary>
    /// <param name="side">One side of a change.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public async Task<(ItemSide? Side, string? Why)> FindAsync(FlowOwnSide side, CancellationToken cancellationToken)
    {
        var (file, why) = await ContentAsync(side.Digest, cancellationToken).ConfigureAwait(false);

        return file is null ? (null, why) : (new ItemSide(file, side.Digest, side.Executable == true, side.Link == true), null);
    }

    /// <summary>
    /// Whether the main tree holds some of the change of <paramref name="path"/> alike, however little of a declaration it
    /// is, or that cannot be told: taken out of the main tree's file, into which nothing of it was folded, as it is taken out
    /// of any (<see cref="ItemFileSides"/>), the change is to leave that file as it is. A change that cannot be taken out of
    /// it, for it conflicts or is no text, takes nothing of another's out with it.
    /// </summary>
    /// <param name="path">The path, as it was weighed.</param>
    /// <param name="before">What both trees held there, as it is kept; null where that was no file, or it could not be kept.</param>
    /// <param name="after">What the agent made of it, as it is kept; null where it left no file, or that could not be kept.</param>
    /// <param name="cancellationToken">Stops the merge.</param>
    private async Task<bool> HeldAlikeAsync(AgentOwnPath path, FlowOwnSide? before, FlowOwnSide? after, CancellationToken cancellationToken)
    {
        // The main tree's file is named where it moved alone: where it did not, it holds none of the change.
        if (path.Main is not { } theirs || before is null || after is null)
        {
            return false;
        }

        if (theirs.Digest == after.Digest)
        {
            return true;
        }

        try
        {
            var without = await git.MergeAsync(
                main,
                path.Path,
                [new GitContent.File(layout.OwnContentFile(after.Digest)), new GitContent.File(In(main, path.Path)), new GitContent.File(layout.OwnContentFile(before.Digest))],
                WithoutIt,
                cancellationToken).ConfigureAwait(false);

            return without.Blob is { } left && (await git.HashWorkingFilesAsync(main, [path.Path], cancellationToken).ConfigureAwait(false))[0] != left;
        }
        catch (HarnessException)
        {
            return true;
        }
    }

    /// <summary>
    /// Adds <paramref name="both"/> to <paramref name="sides"/> where each side was kept, or held nothing, and they differ;
    /// and why each that was not is, to <paramref name="doubts"/>.
    /// </summary>
    private static void Add(FlowOwnSides both, string? beforeUnkept, string? afterUnkept, List<FlowOwnSides> sides, List<FlowOwnDoubt> doubts)
    {
        if (beforeUnkept is null && afterUnkept is null)
        {
            if (both.Before != both.After)
            {
                sides.Add(both);
            }

            return;
        }

        if (beforeUnkept is not null)
        {
            doubts.Add(new FlowOwnDoubt(both.Path, CodeFileSides.BeforeUnread(beforeUnkept)));
        }

        if (afterUnkept is not null)
        {
            doubts.Add(new FlowOwnDoubt(both.Path, CodeFileSides.AfterUnread(afterUnkept)));
        }
    }

    /// <summary>
    /// Keeps what the agent's base holds at each path of <paramref name="own"/> told from it, by path: each file as the main
    /// checkout would check it out - all of them asked of git at once, and each alone where that failed, so one it cannot
    /// write costs no other its side - and each link's target as git stores it.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, Kept>> KeepCommittedAsync(IReadOnlyList<AgentOwnPath> own, CancellationToken cancellationToken)
    {
        var kept = new Dictionary<string, Kept>(StringComparer.Ordinal);
        var committed = own.Where(path => path.Before is TwoChangeAncestor.Committed).Select(path => (path.Path, Entry: (TwoChangeAncestor.Committed)path.Before!)).ToList();
        var files = committed.Where(one => !one.Entry.Link).ToList();
        var links = committed.Where(one => one.Entry.Link).ToList();

        if (files.Count > 0)
        {
            try
            {
                _ = await git.CheckedOutTogetherAsync(
                    main,
                    [.. files.Select(one => (one.Path, one.Entry.Blob))],
                    async written =>
                    {
                        foreach (var (path, entry) in files)
                        {
                            kept[path] = await KeepWrittenAsync(In(written, path), entry.Executable, cancellationToken).ConfigureAwait(false);
                        }

                        return true;
                    },
                    cancellationToken).ConfigureAwait(false);
            }
            catch (HarnessException)
            {
                foreach (var (path, entry) in files)
                {
                    try
                    {
                        kept[path] = await git.CheckedOutAsync(
                            main,
                            path,
                            entry.Blob,
                            executable: false,
                            written => KeepWrittenAsync(written, entry.Executable, cancellationToken),
                            cancellationToken).ConfigureAwait(false);
                    }
                    catch (HarnessException ex)
                    {
                        kept[path] = Kept.Not(ex.Message);
                    }
                }
            }
        }

        if (links.Count > 0)
        {
            var targets = await git.ReadBlobsAsync(main, [.. links.Select(one => one.Entry.Blob)], cancellationToken).ConfigureAwait(false);

            foreach (var ((path, entry), target) in links.Zip(targets))
            {
                kept[path] = target is null
                    ? Kept.Not($"git holds no blob '{entry.Blob}'")
                    : await KeepBytesAsync(target, executable: false, link: true, cancellationToken).ConfigureAwait(false);
            }
        }

        return kept;
    }

    /// <summary>Keeps what both trees share as <paramref name="held"/>, wherever it is found (<see cref="SharedAsync"/>).</summary>
    private async Task<Kept> KeepSharedAsync(SharedCopies shared, TwoChangeAncestor.Shared held, CancellationToken cancellationToken)
    {
        var (file, why) = await SharedAsync(shared, held.Digest, cancellationToken).ConfigureAwait(false);

        return file is null
            ? new Kept(null, why)
            : await KeepFileAsync(new FileIdentity(held.Digest, held.Executable), file, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Keeps the file git wrote to <paramref name="written"/>.</summary>
    private async Task<Kept> KeepWrittenAsync(string written, bool executable, CancellationToken cancellationToken)
    {
        try
        {
            var content = await FileContentHash.OfAsync(fileSystem, written, cancellationToken).ConfigureAwait(false);

            return await KeepFileAsync(new FileIdentity(content.Content, executable), written, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Kept.Not(ex.Message);
        }
    }

    /// <summary>Keeps <paramref name="file"/>, whose bytes <paramref name="holding"/> holds.</summary>
    private async Task<Kept> KeepFileAsync(FileIdentity file, string holding, CancellationToken cancellationToken)
        => KeptAs(file.Digest, file.Executable, link: false, await _kept.KeepAsync(file.Digest, holding, cancellationToken).ConfigureAwait(false));

    /// <summary>Keeps <paramref name="contents"/>, bytes no file holds.</summary>
    private async Task<Kept> KeepBytesAsync(byte[] contents, bool executable, bool link, CancellationToken cancellationToken)
    {
        var (digest, why) = await _kept.KeepAsync(contents, cancellationToken).ConfigureAwait(false);

        return KeptAs(digest, executable, link, why);
    }

    /// <summary>The side kept under <paramref name="digest"/>, whose content is found from here on; or, given <paramref name="why"/>, why it was not kept.</summary>
    private Kept KeptAs(string digest, bool executable, bool link, string? why)
    {
        if (why is not null)
        {
            return Kept.Not(why);
        }

        _found[digest] = (layout.OwnContentFile(digest), null);

        return new Kept(new FlowOwnSide(digest, executable ? true : null, link ? true : null), null);
    }

    /// <summary>Where the run keeps the content of <paramref name="digest"/>, read and hashed the first time it is asked; or why it is not to be used.</summary>
    private async Task<(string? File, string? Why)> ContentAsync(string digest, CancellationToken cancellationToken)
    {
        if (!_found.TryGetValue(digest, out var found))
        {
            try
            {
                found = await _kept.FindAsync(digest, cancellationToken).ConfigureAwait(false) switch
                {
                    null => (null, "the content kept of it is gone"),
                    { Holds: false } => (null, "the content kept of it no longer holds it"),
                    var content => (content.File, null),
                };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                found = (null, $"the content kept of it could not be read: {ex.Message.TrimEnd('.')}");
            }

            _found[digest] = found;
        }

        return found;
    }

    /// <summary>One side as it was kept - no <see cref="Side"/> where nothing was there - or why it was not, to follow the side it is.</summary>
    private sealed record Kept(FlowOwnSide? Side, string? Why)
    {
        /// <summary>Nothing was there.</summary>
        public static Kept Nothing { get; } = new(null, null);

        /// <summary>It could not be kept: <paramref name="why"/>.</summary>
        public static Kept Not(string why) => new(null, $"it could not be kept: {why.TrimEnd('.')}");
    }
}
