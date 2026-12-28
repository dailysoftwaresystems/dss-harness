using System.Text;
using DssHarness.Core.Anchors;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What one path of a view of a tree holds: a file holding its bytes, what they are, and whether it can be run.</summary>
/// <param name="File">A file whose bytes the path is to hold, as a work tree holds them.</param>
/// <param name="Digest">The SHA-256 of those bytes.</param>
/// <param name="Executable">Whether it is one that can be run; never on a platform that keeps no such bit.</param>
public sealed record ViewFile(string File, string Digest, bool Executable)
{
    /// <summary>
    /// The root of the tree <see cref="File"/> is in, where that is a place an isolated process writes - it is then read
    /// relative to its directory held from there, with no link on the way (<see cref="UnfollowedFiles"/>); null for a file
    /// of the run's own, which no such process moves.
    /// </summary>
    public string? Root { get; init; }
}

/// <summary>One path of a tree with a work item's change of it taken out, or why it could not be.</summary>
/// <param name="Path">The path, relative to the tree's root with forward separators.</param>
/// <param name="Holds">What it is to hold once taken out; null where it is to hold no file, or the change is untaken.</param>
/// <param name="Taken">Whether a side of the change was taken out of it: what it held was the item's, and is no longer.</param>
/// <param name="Untaken">Why the change cannot be taken out and leave what others made of the file; null where it was.</param>
public sealed record TakenOut(string Path, ViewFile? Holds, bool Taken, string? Untaken);

/// <summary>
/// The one owner of taking a work item's change of one file out of a tree and leaving everyone else's there, by the rule
/// the item's sides were kept for (<see cref="ItemFileSides"/>): its sides taken out newest first, each over what the tree
/// holds by then. Where it holds the side the item made (<see cref="ItemFileSides.After"/>, by digest and bit), it is to
/// hold what was before it (<see cref="ItemFileSides.Before"/>), or no file; where it holds what was before, the change was
/// taken out already, or never came in; and where it holds anything else, others changed the file too: merged as
/// <c>git merge-file</c> merges, from what the item made, as what both held, into what the tree holds, with what was before
/// as the side merged in (<see cref="IGitClient.MergeAsync"/>) - clean, it keeps all they did, its bit as a merge's is
/// (<see cref="TwoChanges.MergedBit"/>); in conflict, not merged, of a path whose <c>merge</c> attribute asks for another
/// merge, or where a side is a link or none is there to merge from, the change cannot be taken out without theirs, and it
/// says so. An anchor registry the rows an item filed changed (<see cref="ItemFileSides.Rows"/>) is never merged as text:
/// where it holds neither side, the item's rows are taken out by row, through the registry's owner
/// (<see cref="AnchorRegistryDocument.TakeOut"/>) - every other row left as it is, another item's filed beside the item's
/// among them, and nothing taken where none of the item's rows is in. Nothing is written into the tree here: what the path
/// is to hold is answered, a merged file checked out as the tree's rules check it out into the scratch directory given.
/// </summary>
/// <param name="git">Merges, and checks a merged blob out.</param>
/// <param name="fileSystem">Reads what a merge gave, and keeps it in the scratch directory.</param>
/// <param name="permissions">Says whether the platform keeps a file's bit to run.</param>
public sealed class OwnTakeOut(IGitClient git, IFileSystem fileSystem, IFilePermissions permissions)
{
    /// <summary>What the three sides of a merge that takes a change out are called in a conflict's markers.</summary>
    private static readonly GitMergeNames Names = new("what the tree holds", "the item's change", "before the item's change");

    /// <summary>
    /// What <paramref name="path"/> of the tree <paramref name="tree"/> is to hold once each of <paramref name="newestFirst"/>
    /// is taken out of what it holds - <paramref name="held"/>, or no file - newest first, by the rule this class says.
    /// </summary>
    /// <param name="tree">The work tree whose rules a merge is stored and checked out by.</param>
    /// <param name="item">The work item whose change it is, as what cannot be taken out names it.</param>
    /// <param name="path">The path, relative to the tree's root with forward separators.</param>
    /// <param name="held">What the path holds before any is taken out, a file of the run's own; null where it holds no file.</param>
    /// <param name="newestFirst">The item's sides of the path, the newest first.</param>
    /// <param name="rules">The repository's rules of an anchor id, which a registry's rows are read by.</param>
    /// <param name="scratch">A directory of the caller's that each merged file is kept in until it is written.</param>
    /// <param name="cancellationToken">Cancels the reads and the git processes.</param>
    public async Task<TakenOut> OfAsync(string tree, string item, string path, ViewFile? held, IReadOnlyList<ItemFileSides> newestFirst, AnchorIdRules rules, string scratch, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentException.ThrowIfNullOrWhiteSpace(item);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(newestFirst);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentException.ThrowIfNullOrWhiteSpace(scratch);

        var now = held;
        var taken = false;

        TakenOut Untaken(string why) => new(path, null, taken, why);

        try
        {
            foreach (var sides in newestFirst)
            {
                if (sides.Before is { Link: true } || sides.After is { Link: true })
                {
                    return Untaken($"{item}'s change of '{path}' cannot be taken out: {NoMerge.Link.Said}");
                }

                if (Holds(now, sides.After))
                {
                    (now, taken) = (sides.Before is { } before ? new ViewFile(before.File, before.Digest, before.Executable) : null, true);
                    continue;
                }

                if (Holds(now, sides.Before))
                {
                    continue;
                }

                if (sides is { Rows: true, Before: { } weighed, After: { } applied } && now is not null)
                {
                    var rows = AnchorRegistryDocument.TakeOut(await TextAsync(now.File, now.Root, cancellationToken).ConfigureAwait(false), await TextAsync(weighed.File, null, cancellationToken).ConfigureAwait(false), await TextAsync(applied.File, null, cancellationToken).ConfigureAwait(false), rules);

                    if (rows.Untaken is { } why)
                    {
                        return Untaken($"{item}'s rows of '{path}' cannot be taken out: {why}");
                    }

                    if (rows.Text is { } text)
                    {
                        var kept = Path.Combine(scratch, Guid.NewGuid().ToString("N"));
                        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);

                        await fileSystem.WriteAllBytesAtomicAsync(kept, bytes, cancellationToken).ConfigureAwait(false);
                        (now, taken) = (new ViewFile(kept, FileContentHash.Of(bytes), now.Executable), true);
                    }

                    continue;
                }

                if (now is null)
                {
                    return Untaken($"taking out {item}'s change of '{path}' conflicts with what else changed it: the tree holds no file there, which others took away since");
                }

                if (sides.Before is not { } was)
                {
                    return Untaken($"taking out {item}'s change of '{path}' conflicts with what else changed it: {item} made the file, and others changed it since, so taking it away would take theirs too");
                }

                if (sides.After is not { } made)
                {
                    return Untaken($"taking out {item}'s change of '{path}' conflicts with what else changed it: {item} took the file away, and others made one there since, so nothing both held is there to merge from");
                }

                // The rules a merge is stored and checked out by are those of the repository the path lies in.
                var place = new TreeGit(git, await FoldLedger.SubmodulesOfAsync(git, fileSystem, tree, [path], null, cancellationToken).ConfigureAwait(false)).PlaceOf(tree, path);

                if (await TwoChanges.OtherMergeAsync(git, place.Directory, place.Path, cancellationToken).ConfigureAwait(false) is { } attribute)
                {
                    return Untaken($"{item}'s change of '{path}' cannot be taken out: {NoMerge.Attribute(attribute).Said}");
                }

                // What the item made is what both sides held; the tree's is the side merged into, what was before it the side
                // merged in - so a clean merge is what the tree holds with the item's change, and only it, undone.
                var merged = await git.MergeAsync(place.Directory, place.Path, [new GitContent.File(made.File), new GitContent.File(now.File), new GitContent.File(was.File)], Names, cancellationToken).ConfigureAwait(false);

                if (merged.NotStored is { } unstored)
                {
                    return Untaken($"{item}'s change of '{path}' cannot be taken out: {NoMerge.NotStored(unstored).Said}");
                }

                if (merged.NotMerged is { } refused)
                {
                    return Untaken($"{item}'s change of '{path}' cannot be taken out: {NoMerge.NotMerged(refused).Said}");
                }

                if (merged.Blob is not { } blob)
                {
                    return Untaken($"taking out {item}'s change of '{path}' conflicts with what else changed it, in {merged.ConflictsSaid}");
                }

                var bit = TwoChanges.MergedBit(ancestor: made.Executable, ours: now.Executable, theirs: was.Executable);
                var file = Path.Combine(scratch, Guid.NewGuid().ToString("N"));

                try
                {
                    await git.CheckedOutAsync(
                            place.Directory,
                            place.Path,
                            blob,
                            bit,
                            written =>
                            {
                                fileSystem.CopyFile(written, file, overwrite: true);
                                return Task.FromResult(true);
                            },
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
                {
                    return Untaken($"{item}'s change of '{path}' cannot be taken out: {NoMerge.NotCheckedOut(ex.Message).Said}");
                }

                var digest = (await FileContentHash.OfAsync(fileSystem, file, cancellationToken).ConfigureAwait(false)).Content;
                (now, taken) = (new ViewFile(file, digest, bit && permissions.KeepsExecutable), true);
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is HarnessException failed && HarnessExit.Failed(failed.ExitCode))
        {
            return Untaken($"{item}'s change of '{path}' could not be taken out: {ex.Message.TrimEnd('.')}");
        }

        return new TakenOut(path, now, taken, null);
    }

    /// <summary>The text of <paramref name="file"/>, read below <paramref name="root"/> with no link on the way where one is given.</summary>
    private async Task<string> TextAsync(string file, string? root, CancellationToken cancellationToken)
    {
        var stream = root is null ? fileSystem.OpenRead(file) : UnfollowedFiles.OpenRead(fileSystem, root, file);

        await using (stream.ConfigureAwait(false))
        {
            using var reader = new StreamReader(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), detectEncodingFromByteOrderMarks: false);

            return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Whether what a path holds - <paramref name="now"/> - is <paramref name="side"/>: no file for no side, else the side's
    /// bytes, and its bit where the platform keeps one.
    /// </summary>
    private bool Holds(ViewFile? now, ItemSide? side)
        => side is null
            ? now is null
            : now is not null
                && string.Equals(now.Digest, side.Digest, StringComparison.OrdinalIgnoreCase)
                && (!permissions.KeepsExecutable || now.Executable == side.Executable);
}
