using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The one owner of a copy of a commit the engine keeps in a run's temp between its uses: a detached worktree of the main
/// checkout's, brought to stand on a commit and taken away, each under the main tree's lock, for both write into the
/// repository's git directory as a fold's commit does. What is read or built in it holds nothing of the main tree. Whoever
/// uses one says who else may (<see cref="RerunTree"/>, <see cref="AdvisorCopies"/>); the run's deletion takes away every one left.
/// </summary>
/// <param name="worktrees">Makes, moves, finds and takes away the copy.</param>
/// <param name="fileSystem">Looks at what stands at the copy's place.</param>
/// <param name="output">Says why one is made again, and what could not be taken away.</param>
/// <param name="command">The word what it says is said under.</param>
/// <param name="what">What the copy is for, as its messages name it: <c>red tests are run again in</c>.</param>
/// <param name="again">What making one again costs, as its message ends the clause: <c>, its builds cold</c>.</param>
internal sealed class KeptCopy(IWorktreeService worktrees, IFileSystem fileSystem, IHarnessOutput output, string command, string what, string again)
{
    /// <summary>
    /// The copy at <paramref name="copy"/> standing on <paramref name="commit"/>: kept where git records it there, detached at
    /// that commit, with its directory a worktree still; moved to it in place, what its builds left kept so they stay
    /// incremental, where it stands detached on another; made - an old one taken away first - where git records none, and
    /// where one it records cannot be moved, saying why. One git holds locked is made again as well: git locks a worktree until
    /// its first files are all written, and records its commit before them, so one whose making was killed says it stands
    /// there and holds a part of it. One that stands ready is found without the main tree's lock, which a leg on the main tree
    /// may hold for as long as it runs.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="copy">Where the copy is, or is to be.</param>
    /// <param name="commit">The commit, whole.</param>
    /// <param name="cancellationToken">Stops the wait for the lock, and git.</param>
    /// <param name="room">Claims the room on the disk it takes, asked where one is made and an old one is out of the way; null where none is asked for.</param>
    /// <param name="waits">Waits where the room is short, the main tree's lock let go of meanwhile, for a fold frees some too; null where a copy short of room is refused.</param>
    /// <exception cref="HarnessException">It could not be made, by the code its making answered, or the disk has no room for it (<see cref="HarnessExit.Refused"/>).</exception>
    public async Task StandAsync(string main, string copy, string commit, CancellationToken cancellationToken, Func<CancellationToken, Task<(TreeRoomShort? Short, IDisposable Claim)>>? room = null, RoomWait? waits = null)
    {
        while (await StoodAsync(main, copy, commit, room, cancellationToken).ConfigureAwait(false) is { } lacks)
        {
            if (waits is null || !await waits.AgainAsync(lacks, cancellationToken).ConfigureAwait(false))
            {
                throw new HarnessException(HarnessExit.Refused, $"The copy {what} was not made of commit {ReportText.Commit(commit)}, for want of room on the disk: {ReportText.Sentence(lacks.Said)}");
            }
        }
    }

    /// <summary>Has the copy stand once: null where it does, and what it is short of, nothing made, where the disk has no room for it.</summary>
    private async Task<TreeRoomShort?> StoodAsync(string main, string copy, string commit, Func<CancellationToken, Task<(TreeRoomShort? Short, IDisposable Claim)>>? room, CancellationToken cancellationToken)
    {
        if (Ready(await worktrees.FindCopyAsync(main, copy, cancellationToken).ConfigureAwait(false), copy, commit))
        {
            return null;
        }

        using (await MainTreeWriteLock.TakeAsync(main, cancellationToken).ConfigureAwait(false))
        {
            var found = await worktrees.FindCopyAsync(main, copy, cancellationToken).ConfigureAwait(false);
            string? cold;

            if (Ready(found, copy, commit))
            {
                return null;
            }

            if (found is { Branch: null, Commit: not null, LockReason: null } && fileSystem.KindOf(Path.Combine(copy, ".git")) == PathKind.File)
            {
                var moved = await worktrees.MoveCopyAsync(main, copy, commit, cancellationToken).ConfigureAwait(false);

                if (moved.Succeeded)
                {
                    return null;
                }

                cold = moved.Outcome.Message.TrimEnd('.');
            }
            else
            {
                cold = found switch
                {
                    null => null,
                    { LockReason: not null } => "git holds it locked, as it does one whose files were not all written",
                    { Branch: { } branch } => $"it stands on branch '{branch}', not detached on a commit",
                    { Commit: null } => "git records no commit it stands on",
                    _ => "its directory holds no .git file of a worktree, so git cannot move it",
                };
            }

            if (cold is not null)
            {
                output.Warn(command, $"the copy {what} is made again{again}: {cold}");
            }

            var (lacks, claimed) = room is null ? (null, null) : await ClaimedAsync(room).ConfigureAwait(false);
            using var held = claimed;

            if (lacks is not null)
            {
                return lacks;
            }

            var made = await worktrees.CreateCopyAsync(main, copy, commit, cancellationToken).ConfigureAwait(false);

            if (!made.Succeeded)
            {
                throw KnownCauses.RefusalOf(
                    made.Outcome,
                    $"The copy {what} could not be made of commit {ReportText.Commit(commit)}: {ReportText.Sentence(made.Outcome.Message)}");
            }

            return null;
        }

        async Task<(TreeRoomShort? Short, IDisposable? Claim)> ClaimedAsync(Func<CancellationToken, Task<(TreeRoomShort? Short, IDisposable Claim)>> ask)
        {
            // What an old one takes is free once it is gone; one that cannot be taken away is said by the making, which tries it too.
            if (fileSystem.StandsAtNameOrUnlooked(copy))
            {
                _ = await worktrees.RemoveCopyAsync(main, copy).ConfigureAwait(false);
            }

            return await ask(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Whether the copy git records as <paramref name="found"/> stands whole on <paramref name="commit"/>. One whose commit
    /// names submodules is never said to: git moves the copy's HEAD before they are placed, so a stop between them left a copy
    /// that stands at the commit and holds none, or another's.
    /// </summary>
    private bool Ready(GitWorktree? found, string copy, string commit)
        => found is { Branch: null, Commit: { } stands, LockReason: null }
            && string.Equals(stands, commit, StringComparison.OrdinalIgnoreCase)
            && fileSystem.KindOf(Path.Combine(copy, ".git")) == PathKind.File
            && !fileSystem.StandsAtNameOrUnlooked(Path.Combine(copy, AgentSubmodules.FileName));

    /// <summary>
    /// Takes away the copy at <paramref name="copy"/>, where one is there: the wait for the main tree's lock ends with the
    /// caller's stop, nothing taken away, and once held the taking away is never interrupted. What could not be taken away
    /// is said, and answered; null where it was, or none was there.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="copy">Where the copy is.</param>
    /// <param name="cancellationToken">Ends the wait for the main tree's lock alone.</param>
    /// <exception cref="HarnessException">A place the walk could not see past stopped it part way, raised in the removal's own words.</exception>
    public async Task<string?> TakeAwayAsync(string main, string copy, CancellationToken cancellationToken)
    {
        using var held = await MainTreeWriteLock.TakeAsync(main, cancellationToken).ConfigureAwait(false);

        return await TakenAwayAsync(main, copy).ConfigureAwait(false);
    }

    /// <summary>
    /// As <see cref="TakeAwayAsync"/>, waiting for nothing: where a leg or a write holds the main tree's lock the copy is left, and said, for the next that needs a copy at
    /// that place takes it over and the run's deletion takes it away. What an answer is ready behind is taken away so.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="copy">Where the copy is.</param>
    public async Task<string?> TakeAwayIfFreeAsync(string main, string copy)
    {
        using var held = MainTreeWriteLock.TakeIfFree(main);

        if (held is not null)
        {
            return await TakenAwayAsync(main, copy).ConfigureAwait(false);
        }

        return fileSystem.StandsAtNameOrUnlooked(copy) ? Left(copy, "the main tree's lock is held") : null;
    }

    /// <summary>Takes the copy away, the main tree's lock held.</summary>
    private async Task<string?> TakenAwayAsync(string main, string copy)
    {
        string? left;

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

        return left is null ? null : Left(copy, left);
    }

    private string Left(string copy, string why)
    {
        var left = $"the copy '{copy}' {what} is left: {why}; the run's deletion takes it away";
        output.Warn(command, left);
        return left;
    }
}
