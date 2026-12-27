using System.Collections.Concurrent;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Worktrees;

/// <summary>
/// The room on the disk the worktrees of a run's agents take: read before each is made, and claimed beside the heavy legs' of this
/// machine till it is (<see cref="MachineDispatchQueue.ClaimForATree"/>), so no two trees, of one run or of several, and no build
/// admitted beside them count the same free room. What a tree needs is <see cref="WorktreeRoom"/>'s to say; it leaves free what a
/// build leaves by the machine's or the repository's <c>admission.minFreeGiB</c>, where a section declares admission.
/// </summary>
/// <param name="queue">Keeps the claims on this machine's room.</param>
/// <param name="fileSystem">Reads the room, and whether a tree is there.</param>
/// <param name="gitClient">Says what a commit's files come to.</param>
/// <param name="admission">Says what a build is to leave free.</param>
public sealed class AgentTreeRooms(MachineDispatchQueue queue, IFileSystem fileSystem, IGitClient gitClient, TreeAdmission admission)
{
    private readonly ConcurrentDictionary<(string Run, string Step), SlotEntry> _claimed = new();

    /// <summary>
    /// The room for the trees of <paramref name="run"/>'s agents, as a session of it asks: what one needs is what the main checkout's
    /// HEAD holds as the session begins, read once.
    /// </summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="run">The run.</param>
    /// <param name="command">The command that drives it, as a line names who claims the room.</param>
    /// <param name="warn">Says once why the room is not checked, or is for a part of the files alone, where it cannot be for all.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">A section that declares admission could not be read.</exception>
    public async Task<IAgentTreeRoom> OfAsync(HarnessContext context, string run, string command, Action<string> warn, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return await ReadAsync(context, run, command, "HEAD", context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root), $"a worktree of '{run}'", "an agent's worktree", warn, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Claims the room for one copy of a commit that is to stand in the temp of <paramref name="run"/>, as an agent's worktree's is claimed and beside it:
    /// asked as the copy is about to be made, given back as the claim is disposed of, made or not.
    /// </summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="run">The run.</param>
    /// <param name="command">What makes the copy, as a line names who claims the room.</param>
    /// <param name="place">Where it is to stand.</param>
    /// <param name="commit">The commit.</param>
    /// <param name="what">The copy, as the words of what it needs name it.</param>
    /// <param name="warn">Says why the room is not checked, or is for a part of the files alone.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>What it is short of, nothing claimed then; else the claim.</returns>
    /// <exception cref="HarnessException">A section that declares admission could not be read.</exception>
    public async Task<(TreeRoomShort? Short, IDisposable Claim)> ForACopyAsync(HarnessContext context, string run, string command, string place, string commit, string what, Action<string> warn, CancellationToken cancellationToken)
        => (await OfACopyAsync(context, run, command, place, commit, what, warn, cancellationToken).ConfigureAwait(false)).Take();

    /// <summary>As <see cref="ForACopyAsync"/>, what the copy takes read once, for one that asks for its room again until it has it.</summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="run">The run.</param>
    /// <param name="command">What makes the copy, as a line names who claims the room.</param>
    /// <param name="place">Where it is to stand.</param>
    /// <param name="commit">The commit.</param>
    /// <param name="what">The copy, as the words of what it needs name it.</param>
    /// <param name="warn">Says why the room is not checked, or is for a part of the files alone.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">A section that declares admission could not be read.</exception>
    public async Task<CopyRoom> OfACopyAsync(HarnessContext context, string run, string command, string place, string commit, string what, Action<string> warn, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(place);
        var room = await ReadAsync(context, run, command, commit, place, what, what, warn, cancellationToken).ConfigureAwait(false);

        return new(() => (room.Asked(place), new ClaimOfACopy(this, run, place)));
    }

    /// <summary>The room for one copy, asked for as often as its maker looks.</summary>
    /// <param name="take">Claims it, or says what it is short of.</param>
    public sealed class CopyRoom(Func<(TreeRoomShort? Short, IDisposable Claim)> take)
    {
        /// <summary>What it is short of now, nothing claimed then; else the claim.</summary>
        public (TreeRoomShort? Short, IDisposable Claim) Take() => take();
    }

    /// <summary>The claim a copy's room is held by; it gives back nothing where none was claimed.</summary>
    private sealed class ClaimOfACopy(AgentTreeRooms rooms, string run, string place) : IDisposable
    {
        /// <inheritdoc/>
        public void Dispose() => rooms.GiveBack(run, place);
    }

    /// <summary>The room for trees of <paramref name="revision"/> below <paramref name="trees"/>, its size read now.</summary>
    private async Task<OfRun> ReadAsync(HarnessContext context, string run, string command, string revision, string trees, string made, string what, Action<string> warn, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(run);

        var main = context.Layout.MainCheckoutRoot;
        var size = new GitCheckOutSize(0, 0);
        string? unasked = null;

        try
        {
            if (await gitClient.ResolveCommitAsync(main, revision, cancellationToken).ConfigureAwait(false) is { } head)
            {
                size = await WorktreeRoom.OnDiskAsync(gitClient, fileSystem, main, head, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            unasked = ex.Message;
        }

        var leaves = (await admission.RuleAsync(main, cancellationToken).ConfigureAwait(false))?.Rule.MinFreeBytes ?? 0;
        var room = new OfRun(this, trees, run, command, size.Bytes, leaves, made, what, warn);

        if (unasked is not null)
        {
            room.SayUnchecked(unasked);
        }
        else if (size.Untold > 0)
        {
            warn($"The room on the disk is checked before {made} is made for what is known of it: {ReportText.Counted(size.Untold, "file")} it would hold {(size.Untold == 1 ? "is" : "are")} not in this repository, a partial clone, which does not say how large.");
        }

        return room;
    }

    /// <summary>Gives back what the step <paramref name="step"/> of <paramref name="run"/> claimed, its agent's tree made or never to be; nothing where it claimed none.</summary>
    /// <param name="run">The run.</param>
    /// <param name="step">The step's instance.</param>
    public void GiveBack(string run, string step)
    {
        if (_claimed.TryRemove((run, step), out var claim))
        {
            queue.GiveBackATree(claim);
        }
    }

    /// <summary>The room as one session of a run asks for it.</summary>
    private sealed class OfRun(AgentTreeRooms rooms, string trees, string run, string command, long bytes, long leaves, string made, string what, Action<string> warn) : IAgentTreeRoom
    {
        private bool _unchecked;

        /// <summary>What says that the run holds worktrees, while it works; null where nothing does.</summary>
        private SlotEntry? _holding;

        /// <summary>Whether a worktree of the run is on the disk, or was.</summary>
        private bool _made = rooms.FileSystemHolds(Path.Combine(trees, run));

        /// <inheritdoc/>
        public bool Holds(string agent) => rooms.FileSystemHolds(WorktreeAddress.Nested(run, agent).PathUnder(trees));

        /// <inheritdoc/>
        public TreeRoomShort? Short() => Asked(step: null);

        /// <inheritdoc/>
        public TreeRoomShort? Take(string step)
        {
            var asked = Asked(step);

            if (asked is null)
            {
                _made = true;
                Works(atWork: true);
            }

            return asked;
        }

        /// <inheritdoc/>
        public void GiveBack(string step) => rooms.GiveBack(run, step);

        /// <inheritdoc/>
        public void Works(bool atWork)
        {
            if (atWork == _holding is not null || (atWork && (!_made || bytes == 0 || _unchecked)))
            {
                return;
            }

            if (_holding is { } holding)
            {
                rooms.LetGo(holding);
                _holding = null;
                return;
            }

            try
            {
                _holding = rooms.Holding(run, command, trees);
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                SayUnchecked(ex.Message);
            }
        }

        /// <summary>What the room is short of for one tree; null where it fits, claimed then for <paramref name="step"/>, or for no step claimed by none.</summary>
        internal TreeRoomShort? Asked(string? step)
        {
            if (bytes == 0)
            {
                return null;
            }

            var room = new RoomNeed(bytes, leaves == 0 ? "as its files come to" : $"as its files come to, beside the {DiskSpace.Size(leaves)} its admission.minFreeGiB leaves free", trees, string.Empty);

            try
            {
                var (standing, claim) = rooms.Claims(run, command, step, trees, room, leaves);

                if (standing.Unmeasured is { } why)
                {
                    SayUnchecked($"the room on the disk could not be measured: {why}");
                    return null;
                }

                if (standing.Fits && claim is not null)
                {
                    rooms._claimed[(run, step!)] = claim;
                }

                return standing.Fits
                    ? null
                    : new TreeRoomShort(
                        standing.Describe(room, what)
                            + (standing.HoldingTrees.Count == 0 ? string.Empty : $", where {string.Join("; ", standing.HoldingTrees.Select(holder => holder.Describe()))} hold{(standing.HoldingTrees.Count == 1 ? "s" : string.Empty)} worktrees of its own"),
                        [.. standing.Claimants.Concat(standing.HoldingTrees).Select(holder => holder.Describe())])
                    {
                        Unnamed = standing.Describe(room, what, names: false)
                            + (standing.HoldingTrees.Count == 0 ? string.Empty : $", where {ReportText.Counted(standing.HoldingTrees.Count, "other")} on this machine hold worktrees"),
                    };
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                SayUnchecked(ex.Message);
                return null;
            }
        }

        /// <summary>Says once that the room is not checked, and why: a run never stands still for a room nothing can say.</summary>
        public void SayUnchecked(string why)
        {
            if (!_unchecked)
            {
                _unchecked = true;
                warn($"The room on the disk is not checked before {made} is made: {ReportText.Sentence(why)}");
            }
        }
    }

    private SlotEntry? Holding(string run, string command, string trees) => queue.HoldTrees(run, command, trees);

    private void LetGo(SlotEntry holding) => queue.GiveBackATree(holding);

    private bool FileSystemHolds(string path) => fileSystem.IsDirectoryOrRaise(path);

    private (RoomStanding Standing, SlotEntry? Claim) Claims(string run, string command, string? step, string trees, RoomNeed room, long leaves)
        => queue.ClaimForATree(run, command, step, trees, room, leaves);
}
