using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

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
/// nothing. A content is written before anything names it, and one that is kept already is never written again. What a
/// tree holds is opened once, from its directory held from the tree's root with no link on the way
/// (<see cref="UnfollowedFiles"/>), and is taken only where what was read is what was weighed: whatever else reads it
/// reads what was written of it here, which is gone with this one where it is not kept.
/// </remarks>
/// <param name="git">Checks out what a commit holds.</param>
/// <param name="fileSystem">Reads each side, and keeps and reads each content.</param>
/// <param name="permissions">How a content is kept.</param>
/// <param name="warn">Says that what was written and not kept could not be removed, and why.</param>
/// <param name="main">The main checkout's root.</param>
/// <param name="layout">The run's layout.</param>
/// <param name="alone">
/// Whether nothing is kept in the run's records, for a reader that may write nothing of a run: what would be is written where
/// what is read and not kept is, gone with this, and what the run keeps already is found there still.
/// </param>
internal sealed class OwnContents(
    IGitClient git,
    IFileSystem fileSystem,
    IFilePermissions permissions,
    Action<string> warn,
    string main,
    OrchestratorLayout layout,
    bool alone = false) : IDisposable
{
    /// <summary>What the run keeps.</summary>
    private readonly KeptContents _kept = new(fileSystem, permissions, layout.OwnContentFile);

    /// <summary>Where a side is kept: the run's records, or the scratch where nothing is to be written there.</summary>
    private KeptContents Keeping => alone ? InScratch : _kept;

    /// <summary>What is written and gone with this.</summary>
    private KeptContents InScratch => field ??= new(fileSystem, permissions, InScratchFile);

    /// <summary>Each content kept or looked for: where it is, or why it is not to be used, so one that many changes name is read once.</summary>
    private readonly Dictionary<string, (string? File, string? Why)> _found = new(StringComparer.Ordinal);

    /// <summary>Where what is read and not kept is written.</summary>
    private ScratchDirectory? _scratch;

    /// <inheritdoc/>
    public void Dispose() => _scratch?.Dispose();

    /// <summary>Where the content of <paramref name="digest"/> is written where it is not kept.</summary>
    private string InScratchFile(string digest) => Path.Combine((_scratch ??= new ScratchDirectory(fileSystem, "changes", warn)).Path, digest);

    /// <summary>Where the content of <paramref name="digest"/> is once a side of it was kept: where it was found before, if it was.</summary>
    private string FileOf(string digest) => _found.TryGetValue(digest, out var found) && found.File is { } file ? file : alone ? InScratchFile(digest) : layout.OwnContentFile(digest);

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
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            why = $"the copy kept of what both trees held could not be read: {ex.Message.TrimEnd('.')}";
        }

        return (await ContentAsync(digest, cancellationToken).ConfigureAwait(false)).File is { } content ? (content, null) : (null, why);
    }

    /// <summary>
    /// A file that holds what the tree at <paramref name="root"/> was weighed to hold at <paramref name="path"/>, which
    /// nothing but this writes or moves: the content the run keeps, kept now where <paramref name="keep"/> asks for it, and
    /// otherwise one that is gone with this. Or why there is none, to follow the side it is.
    /// </summary>
    /// <param name="root">The tree.</param>
    /// <param name="path">The path, as git names it.</param>
    /// <param name="held">What it was weighed to hold there.</param>
    /// <param name="keep">Whether the run is to keep it.</param>
    /// <param name="cancellationToken">Stops the reading and the writing.</param>
    public async Task<(string? File, string? Why)> CopyAsync(string root, string path, FileIdentity held, bool keep, CancellationToken cancellationToken)
    {
        if (keep)
        {
            _ = await KeepFileAsync(held, root, In(root, path), cancellationToken).ConfigureAwait(false);
        }

        if (_found.TryGetValue(held.Digest, out var found) && found.File is not null)
        {
            return found;
        }

        return await InScratch.KeepAsync(held.Digest, root, In(root, path), cancellationToken).ConfigureAwait(false) is { } why
            ? (null, $"it could not be read as it was weighed: {why}")
            : (InScratchFile(held.Digest), null);
    }

    /// <summary>
    /// A file that holds <paramref name="contents"/>, bytes no file holds - a registry as rows leave it - under
    /// <paramref name="digest"/>, theirs: the content the run keeps, kept now where <paramref name="keep"/> asks for it, and
    /// otherwise one that is gone with this, as <see cref="CopyAsync"/> gives a file of a tree. Or why there is none, to
    /// follow the side it is.
    /// </summary>
    /// <param name="digest">The SHA-256 of <paramref name="contents"/>.</param>
    /// <param name="contents">The bytes.</param>
    /// <param name="keep">Whether the run is to keep them.</param>
    /// <param name="cancellationToken">Stops the writing.</param>
    public async Task<(string? File, string? Why)> WrittenAsync(string digest, byte[] contents, bool keep, CancellationToken cancellationToken)
    {
        if (keep && !(_found.TryGetValue(digest, out var kept) && kept.File is not null))
        {
            _ = await KeepBytesAsync(contents, executable: false, link: false, cancellationToken).ConfigureAwait(false);
        }

        if (_found.TryGetValue(digest, out var found) && found.File is not null)
        {
            return found;
        }

        var (_, why) = await InScratch.KeepAsync(contents, cancellationToken).ConfigureAwait(false);

        return why is null ? (InScratchFile(digest), null) : (null, $"it could not be written as it was weighed: {why}");
    }

    /// <summary>
    /// Keeps both sides of each of <paramref name="own"/> and answers them, in its order, each with whether some of what lies
    /// between them may be another's (<see cref="MayBeOthers"/>): none of a path whose sides are not given
    /// (<see cref="AgentOwnPath.Unread"/>) or hold the same, nor of one whose sides could not both be kept, which is added
    /// to <paramref name="doubts"/>.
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
                : path.After is { } file ? await KeepFileAsync(file, worktree, In(worktree, path.Path), cancellationToken).ConfigureAwait(false)
                : Kept.Nothing;

            var unknown = ownerUnknown.Contains(path.Path) || MayBeOthers(path, before.Side, after.Side, cancellationToken);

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
            var before = await KeepFileAsync(registry.Before, main, In(main, registry.Path), cancellationToken).ConfigureAwait(false);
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
    /// Whether the change of <paramref name="path"/> may be the main tree's too, however little of it: it moved there, and
    /// it is not proved that every piece of the change, however little of a declaration it is, stands apart from all the
    /// main tree made of the file (<see cref="SequenceApart"/>). The three are held to each other line by line and byte for
    /// byte, as they were kept and weighed, so nothing is proved of what is no text in lines, holds other content now or
    /// cannot be read, nor where the main tree added the file too, or took it out. Whether it can be run is a piece of its
    /// own, told of the file's own entry (<see cref="ItemChanges.Tell"/>): where the main tree holds the bit the agent gave
    /// it, that entry is not known to be the agent's, and the sides are known only where every entry of the path is
    /// (<c>ItemChanges.KnownOfPart</c>), so they are not weighed for it here.
    /// </summary>
    /// <param name="path">The path, as it was weighed.</param>
    /// <param name="before">What both trees held there, as it is kept; null where that was no file, or it could not be kept.</param>
    /// <param name="after">What the agent made of it, as it is kept; null where it left no file, or that could not be kept.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private bool MayBeOthers(AgentOwnPath path, FlowOwnSide? before, FlowOwnSide? after, CancellationToken cancellationToken)
    {
        if (!path.MainMoved)
        {
            return false;
        }

        if (path.Main is not { } theirs || before is null or { Link: true } || after is { Link: true })
        {
            return true;
        }

        IReadOnlyList<UInt128>? Lines(string? root, string file, string digest)
        {
            try
            {
                using var read = UnfollowedFiles.OpenReadIn(fileSystem, root, file);
                var held = ContentLines.Of(read, cancellationToken);

                return held.Content == digest ? held.Lines : null;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return null;
            }
        }

        // What it holds is what both held, and only whether it can be run moved.
        return theirs.Digest != before.Digest
            && (Lines(root: null, FileOf(before.Digest), before.Digest) is not { } was
                || (after is null ? [] : Lines(root: null, FileOf(after.Digest), after.Digest)) is not { } made
                || Lines(main, In(main, path.Path), theirs.Digest) is not { } others
                || !SequenceApart.Of(was, made, others).All);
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
    /// What the agent's base holds at each path of <paramref name="own"/> that lies in a submodule, by path: a file of what git holds there, for no reader of the main
    /// repository's blobs finds it; or why there is none. No other path is answered.
    /// </summary>
    /// <param name="own">The paths, as they were weighed.</param>
    /// <param name="cancellationToken">Stops git, the reading and the writing.</param>
    public async Task<IReadOnlyDictionary<string, CodeFileSide>> CommittedInSubmodulesAsync(IEnumerable<AgentOwnPath> own, CancellationToken cancellationToken)
    {
        var committed = own.Where(path => path.Before is TwoChangeAncestor.Committed).ToList();
        var tree = new TreeGit(git, await FoldLedger.SubmodulesOfAsync(git, fileSystem, main, [.. committed.Select(path => path.Path)], null, cancellationToken).ConfigureAwait(false));

        return tree.Mended.Count == 0
            ? new Dictionary<string, CodeFileSide>()
            : (await KeepCommittedAsync([.. committed.Where(path => tree.RepositoryOf(path.Path) is not null)], cancellationToken).ConfigureAwait(false))
                .ToDictionary(kept => kept.Key, kept => kept.Value.Side is { } side ? (CodeFileSide)new CodeFileSide.Bytes(FileOf(side.Digest), side.Digest) : new CodeFileSide.Unread(kept.Value.Why!), StringComparer.Ordinal);
    }

    /// <summary>
    /// Keeps what the agent's base holds at each path of <paramref name="own"/> told from it, by path, each asked of the repository it lies in
    /// (<see cref="KeepCommittedAsync(string, Func{string, string}, IReadOnlyList{AgentOwnPath}, Dictionary{string, Kept}, CancellationToken)"/>).
    /// </summary>
    private async Task<IReadOnlyDictionary<string, Kept>> KeepCommittedAsync(IReadOnlyList<AgentOwnPath> own, CancellationToken cancellationToken)
    {
        var kept = new Dictionary<string, Kept>(StringComparer.Ordinal);
        var committed = own.Where(path => path.Before is TwoChangeAncestor.Committed).ToList();
        var tree = new TreeGit(git, await FoldLedger.SubmodulesOfAsync(git, fileSystem, main, [.. committed.Select(path => path.Path)], null, cancellationToken).ConfigureAwait(false));

        foreach (var there in committed.GroupBy(path => tree.PlaceOf(main, path.Path).Directory, StringComparer.Ordinal))
        {
            await KeepCommittedAsync(there.Key, path => tree.PlaceOf(main, path).Path, [.. there], kept, cancellationToken).ConfigureAwait(false);
        }

        return kept;
    }

    /// <summary>
    /// Adds to <paramref name="kept"/> what the agent's base holds at each path of <paramref name="committed"/>, all of the repository at <paramref name="repository"/>,
    /// which names each as <paramref name="named"/> says: each file as the main
    /// checkout would check it out - all of them asked of git at once, which says of each it cannot write why, so that one
    /// costs no other its side - and each link's target as git stores it.
    /// </summary>
    private async Task KeepCommittedAsync(string repository, Func<string, string> named, IReadOnlyList<AgentOwnPath> committed, Dictionary<string, Kept> kept, CancellationToken cancellationToken)
    {
        var entries = committed.Select(path => (path.Path, Entry: (TwoChangeAncestor.Committed)path.Before!)).ToList();
        var files = entries.Where(one => !one.Entry.Link).ToList();
        var links = entries.Where(one => one.Entry.Link).ToList();

        if (files.Count > 0)
        {
            try
            {
                _ = await git.CheckedOutTogetherAsync(
                    repository,
                    [.. files.Select(one => (named(one.Path), one.Entry.Blob))],
                    async (written, unwritten) =>
                    {
                        foreach (var (path, entry) in files)
                        {
                            kept[path] = unwritten.TryGetValue(named(path), out var why)
                                ? Kept.Not(why)
                                : await KeepWrittenAsync(In(written, named(path)), entry.Executable, cancellationToken).ConfigureAwait(false);
                        }

                        return true;
                    },
                    cancellationToken).ConfigureAwait(false);
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                foreach (var (path, _) in files)
                {
                    kept[path] = Kept.Not(ex.Message);
                }
            }
        }

        if (links.Count > 0)
        {
            var targets = await git.ReadBlobsAsync(repository, [.. links.Select(one => one.Entry.Blob)], cancellationToken).ConfigureAwait(false);

            foreach (var ((path, entry), target) in links.Zip(targets))
            {
                kept[path] = target is null
                    ? Kept.Not($"git holds no blob '{entry.Blob}'")
                    : await KeepBytesAsync(target, executable: false, link: true, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Keeps what both trees share as <paramref name="held"/>, wherever it is found (<see cref="SharedAsync"/>).</summary>
    private async Task<Kept> KeepSharedAsync(SharedCopies shared, TwoChangeAncestor.Shared held, CancellationToken cancellationToken)
    {
        var (file, why) = await SharedAsync(shared, held.Digest, cancellationToken).ConfigureAwait(false);

        return file is null
            ? new Kept(null, why)
            : await KeepFileAsync(new FileIdentity(held.Digest, held.Executable), root: null, file, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Keeps the file git wrote to <paramref name="written"/>.</summary>
    private async Task<Kept> KeepWrittenAsync(string written, bool executable, CancellationToken cancellationToken)
    {
        try
        {
            var content = await FileContentHash.OfAsync(fileSystem, written, cancellationToken).ConfigureAwait(false);

            return await KeepFileAsync(new FileIdentity(content.Content, executable), root: null, written, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return Kept.Not(ex.Message);
        }
    }

    /// <summary>
    /// Keeps <paramref name="file"/>, whose bytes <paramref name="holding"/> holds: read from <paramref name="root"/> with no
    /// link on the way, or as it is where that is null, and not at all where its content is found already.
    /// </summary>
    private async Task<Kept> KeepFileAsync(FileIdentity file, string? root, string holding, CancellationToken cancellationToken)
        => KeptAs(
            file.Digest,
            file.Executable,
            link: false,
            _found.TryGetValue(file.Digest, out var found) && found.File is not null
                ? null
                : await Keeping.KeepAsync(file.Digest, root, holding, cancellationToken).ConfigureAwait(false));

    /// <summary>Keeps <paramref name="contents"/>, bytes no file holds.</summary>
    private async Task<Kept> KeepBytesAsync(byte[] contents, bool executable, bool link, CancellationToken cancellationToken)
    {
        var (digest, why) = await Keeping.KeepAsync(contents, cancellationToken).ConfigureAwait(false);

        return KeptAs(digest, executable, link, why);
    }

    /// <summary>The side kept under <paramref name="digest"/>, whose content is found from here on; or, given <paramref name="why"/>, why it was not kept.</summary>
    private Kept KeptAs(string digest, bool executable, bool link, string? why)
    {
        if (why is not null)
        {
            return Kept.Not(why);
        }

        _found[digest] = (FileOf(digest), null);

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
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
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
