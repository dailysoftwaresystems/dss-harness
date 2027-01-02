using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Sync;

/// <content>Giving a copy the repositories of the tree's submodules.</content>
public sealed partial class SyncService
{
    /// <summary>What a sync is to do for the submodules of a copy, weighed before anything is written there.</summary>
    /// <param name="Placed">Each submodule checked out in the tree, what its repository in the copy is to be given, and whether one is there.</param>
    /// <param name="Gone">Where the copy keeps a repository a sync made for a submodule, and the tree has none checked out there: each by its path as the copy spells it.</param>
    private sealed record SubmodulesToCarry(IReadOnlyList<(TreeSubmodule Submodule, HistoryToCarry History, bool There)> Placed, IReadOnlyList<string> Gone)
    {
        /// <summary>
        /// The pack of what each of <see cref="Placed"/> lacks, in their order, and the commit it leaves out: made before
        /// anything is written there (<see cref="PackedAsync"/>), so a history that cannot be packed leaves the copy as it was.
        /// </summary>
        public IReadOnlyList<(GitHistoryPack? Pack, string? LeftOut)> Packs { get; init; } = [];

        /// <summary>Whether the sync changes any of them, but for writing its index again.</summary>
        public bool Changes => Gone.Count > 0 || Placed.Any(each => !each.There || each.History.Asked is not null);
    }

    /// <summary>
    /// Asks the copy, in one question, what it holds of each submodule checked out in the tree, and whose repository stands
    /// at every other directory of it that holds one. Nothing is asked of a copy to be made, nor where there is neither.
    /// </summary>
    /// <exception cref="HarnessException">
    /// A repository stands in the copy where its index records a submodule, the tree has none there, and no sync made it: it
    /// is refused naming it, with nothing deleted.
    /// </exception>
    private static async Task<SubmodulesToCarry> WeighSubmodulesAsync(
        SyncSource source,
        SyncManifest destination,
        ISyncTransport transport,
        string destinationRoot,
        bool created,
        CancellationToken cancellationToken)
    {
        List<TreeSubmodule> placed = [.. source.Submodules.All.Where(submodule => submodule.History is not null)];

        // As the copy finds names: one it spells otherwise is the tree's, renamed before anything is carried.
        var wanted = placed.Select(submodule => submodule.Path).ToHashSet(destination.Names);
        List<string> others = [.. destination.Repositories.Where(path => !wanted.Contains(path))];

        if (created || (placed.Count == 0 && others.Count == 0))
        {
            return new([.. placed.Select(submodule => (submodule, HistoryToCarry.Of(submodule.History, null), false))], []);
        }

        var held = await transport
            .InspectSubmodulesAsync(
                destinationRoot,
                [.. placed.Select(submodule => new SubmoduleAsked(submodule.Path, submodule.History)), .. others.Select(path => new SubmoduleAsked(path, null))],
                cancellationToken)
            .ConfigureAwait(false);
        List<(string Path, SubmoduleHeld Held)> standing = [.. others.Zip(held.Skip(placed.Count))];

        var notCheckedOut = source.Submodules.All.Where(submodule => submodule.History is null).Select(submodule => submodule.Path).ToHashSet(destination.Names);

        return standing.Find(each => each.Held is { Made: false, Recorded: true }).Path is { } theirs
            ? throw SyncRefusals.Unmade($"{transport.Host}: "
                + (notCheckedOut.Contains(theirs)
                    ? $"'{theirs}/.git' in '{destinationRoot}' is the repository of a submodule that is not checked out in this tree, and no sync made it: what it holds may be "
                        + $"nowhere else. Nothing was deleted. Check it out here ('git submodule update --init -- {theirs}'), or move it away there, and sync again."
                    : LocalSyncTransport.NotMadeByASync(destinationRoot, theirs)))
            : new(
                [.. placed.Zip(held, (submodule, there) => (submodule, HistoryToCarry.Of(submodule.History, there.Repository), there.Repository is not null))],
                [.. standing.Where(each => each.Held.Made).Select(each => each.Path)]);
    }

    /// <summary>
    /// <paramref name="submodules"/> with the pack of what each lacks there. Before the copy is made, marked or written: git
    /// that cannot pack one - a repository that is damaged here - refuses the copy with it as it was, and a dry run as the
    /// sync it previews.
    /// </summary>
    private async Task<SubmodulesToCarry> PackedAsync(SyncSource source, SubmodulesToCarry submodules, CancellationToken cancellationToken)
    {
        var packs = new List<(GitHistoryPack? Pack, string? LeftOut)>(submodules.Placed.Count);

        foreach (var (submodule, history, _) in submodules.Placed)
        {
            cancellationToken.ThrowIfCancellationRequested();

            packs.Add(history is { Asked: not null, Mismatch: null, Held.Holds: false }
                ? await PackLackedAsync(submodule.Packs!, Path.Combine(source.Context.Layout.RepositoryRoot, submodule.Path), history.Held, cancellationToken).ConfigureAwait(false)
                : (null, null));
        }

        return submodules with { Packs = packs };
    }

    /// <summary>
    /// Makes each submodule of the copy a repository of its own, as it is in the tree: its HEAD at the tree's commit, sent
    /// what it lacks of that as the copy's own is, and its index holding its files. In as few requests as the packs fill,
    /// and one that places them all: a request to a host costs a connection and a start there.
    /// </summary>
    private async Task CarrySubmodulesAsync(
        SyncSource source,
        SubmodulesToCarry submodules,
        SyncPlan plan,
        ISyncTransport transport,
        string destinationRoot,
        CancellationToken cancellationToken)
    {
        if (submodules.Placed.Count == 0)
        {
            return;
        }

        var executable = source.Executable;
        var place = new List<SubmodulePlaced>(submodules.Placed.Count);
        var batch = new List<SubmodulePiece>();
        var gathered = 0L;

        foreach (var ((submodule, history, _), (pack, leftOut)) in submodules.Placed.Zip(submodules.Packs))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var format = submodule.History!.ObjectFormat;

            if (pack is not null)
            {
                await InPiecesAsync(
                        transport,
                        $"{destinationRoot}/{submodule.Path}",
                        pack,
                        () => transport.BeginHistoryAsync(destinationRoot, submodule.Path, pack.Name, pack.Bytes, (int)SyncServe.LargestBatch, cancellationToken),
                        async (offset, bytes) =>
                        {
                            // Sent before this piece joins it, so a request never holds more than the budget.
                            if (batch.Count > 0 && (gathered + bytes.LongLength > SyncServe.LargestBatch || batch.Count >= SyncServe.MostFilesInABatch))
                            {
                                await SendAsync().ConfigureAwait(false);
                            }

                            batch.Add(new SubmodulePiece(submodule.Path, format, pack.Name, offset, bytes));
                            gathered += bytes.LongLength;
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            // Each file by its path from the submodule's own root; one the copy holds beyond a link is outside it.
            List<string> files = [.. submodule.Files.Where(path => !plan.IsBeyondALink(path))];

            place.Add(new SubmodulePlaced(
                submodule.Path,
                format,
                history.Asked is { } asked ? new GitHistoryTaken(asked, pack?.Name, leftOut) : null,
                new IndexHolds(
                    [.. files.Select(submodule.Below)],
                    files.Where(executable.Contains).Select(submodule.Below).ToHashSet(StringComparer.Ordinal),
                    source.Submodules.RecordedIn(submodule.Path))));
        }

        if (batch.Count > 0)
        {
            await SendAsync().ConfigureAwait(false);
        }

        var moved = await transport.PlaceSubmodulesAsync(destinationRoot, place, cancellationToken).ConfigureAwait(false);

        for (var at = 0; at < place.Count; at++)
        {
            if (moved[at] is { } head && place[at].Taken is { } taken)
            {
                SayHeadMoved(transport, $"{destinationRoot}/{place[at].Path}", submodules.Placed[at].Submodule.History!, submodules.Packs[at].Pack, head);
            }
        }

        async Task SendAsync()
        {
            await transport.SendSubmoduleHistoryAsync(destinationRoot, batch, cancellationToken).ConfigureAwait(false);
            batch = [];
            gathered = 0;
        }
    }

    /// <summary>
    /// The pack of what a copy's repository lacks of the history <paramref name="packs"/> is of, and the commit it leaves out:
    /// the repository's own HEAD, where that is held whole there and in <paramref name="tree"/> too, which so can tell what it
    /// gives. Made once for every copy that lacks the same, and removed with the reading.
    /// </summary>
    /// <param name="packs">The reading's packs.</param>
    /// <param name="tree">The work tree they are packed in: the tree's, or a submodule's of it.</param>
    /// <param name="held">What the copy's repository holds.</param>
    /// <param name="cancellationToken">Stops the packing.</param>
    private async Task<(GitHistoryPack Pack, string? LeftOut)> PackLackedAsync(HistoryPacks packs, string tree, GitHistoryHeld held, CancellationToken cancellationToken)
    {
        // git asked in the tree for the copy, through the one owner of that ask.
        var leftOut = held.HeadHeld
            && held.Head is { } theirs
            && await SyncRefusals.AskedOfTheTreeAsync(tree, () => _gitClient.ResolveCommitAsync(tree, theirs, cancellationToken)).ConfigureAwait(false) is not null
                ? theirs
                : null;

        return (await packs.ForAsync(leftOut, cancellationToken, held.TagsHeld).ConfigureAwait(false), leftOut);
    }

    /// <summary>What refuses a copy whose repository at <paramref name="place"/> names its objects another way than the tree's, which can hold no commit of it.</summary>
    private static HarnessException NamesObjectsOtherwise(ISyncTransport transport, string place, (string Mine, string Theirs) mismatch) => new(
        HarnessExit.Refused,
        $"{transport.Host}: the git repository at '{place}' names its objects by {mismatch.Theirs}, and this "
        + $"tree's by {mismatch.Mine}, so it can hold no commit of this tree's, and git there would answer about HEAD "
        + "for another tree. Nothing was changed. In a copy this tool made, the '.git' directory holds nothing a sync "
        + "does not make again: remove it there and sync again. A clone somebody made holds their commits in it: "
        + "move it aside, or give the host another repositoryPath.");
}
