using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A <c>commit</c> step: commits the folds upstream of it in the flow - every visit and
/// iteration of them, never a sibling's - from the run's ledger of its folds (<see cref="FoldLedger.Owed"/>), and no
/// other work. With nothing upstream owed it is done, <c>committed</c> false, and runs no git at all. Otherwise it works
/// on the branch the run started on alone (<see cref="FlowRunPlace.OffItsBranch"/>) - the main checkout on another fails
/// it 13, nothing staged. A fold upstream whose intent nobody settled - a crash cut it off - leaves what it wrote untold,
/// and fails the step 13, nothing staged. It requires an empty index, and holds each path to what its fold left there:
/// one that holds anything else - edited and not committed, or its fold's change undone - fails the step 13 and nothing
/// is staged, for a commit of the rest would be half a fold. A path git ignores is marked so and left out, whatever it
/// holds, and answered under <c>ignored</c>; one HEAD holds as the tree does (<see cref="FoldLedger.DifferingAsync"/>) -
/// what its fold left, or a person's later change of it - was committed by hand, and is marked taken by HEAD. One left to
/// stage that the index marks assume-unchanged or skip-worktree, which <c>git add</c> would not stage, fails it 13. With
/// anything left, its message is filled (<see cref="CommitTemplate"/>) - none fails it 12 - and the rest is written to the
/// ledger as one staged set before the first <c>git add</c>, staged by explicit path, committed once (<c>-s</c> where
/// <c>commit.signOff</c>), and marked committed where the commit stands on the commit the branch named before it alone and
/// changes the set against it and nothing else; git refusing - a hook among the reasons - unstages it and fails the step
/// 20, and a commit that is not the set's alone - a hook staged more, or moved the branch to a commit of its own on
/// another parent - is left as it is for a person, the set left staged with it in the ledger, and fails the step 20. A staged set an attempt
/// before left is settled first: committed where HEAD moved and holds each of its paths as the set staged it, else
/// unstaged, its paths owed still. Everything from its first read of the main tree's git to the commit's own check is
/// done under one hold of the main tree's lock (<see cref="MainTreeWriteLock"/>), so a side-task's write between what
/// the step weighed and what it stages cannot reach the commit; the step's own stop ends the wait, nothing read or
/// staged, and its output says what it waited out. The folds upstream are those the engine read where the step started (<c>folds</c>).
/// The commit runs the repository's commit hooks inside the operating system's isolation of the agents' work
/// (<see cref="ExecutionGrounds.OfHooks"/>), as <c>isolation</c> in its output says; where this machine has none,
/// <c>agentPolicy.isolation: required</c> fails it 14 before anything is staged, and <c>preferred</c> runs them outside.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the run's ledger of its folds.</param>
/// <param name="ledger">Writes the commit's staged set, and what became of it.</param>
/// <param name="git">Reads the main tree's branch, status, index, HEAD, what it holds and what git ignores, and what a commit took.</param>
/// <param name="publisher">Stages, commits and unstages.</param>
/// <param name="fileSystem">Reads what the main tree holds at each path, and writes the message the commit is given.</param>
/// <param name="isolation">Decides the isolation the commit's hooks run inside.</param>
public sealed class CommitStepRunner(
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    OrchestrationStore store,
    FoldLedger ledger,
    IGitClient git,
    IGitPublisher publisher,
    IFileSystem fileSystem,
    IAgentIsolation isolation) : IFlowStepTypeRunner
{
    private readonly MainTreeCommits _commits = new(git, publisher);

    /// <inheritdoc/>
    public string Type => "commit";

    /// <inheritdoc/>
    /// <remarks>
    /// What git, or its start, does not answer the step asks around the commit is no end of the commit's: it is unmeasured, to
    /// be run again as the retry table waits (<see cref="Unanswered"/>), and the next run settles what this one staged or
    /// committed. A commit that stands whose id could not be read is said so, in its own code.
    /// </remarks>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        try
        {
            return await RunAskedAsync(run, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception raised) when ((KnownCauses.Answerable(raised) || raised is Processes.ProgramStartException) && raised is not HarnessException { ExitCode: HarnessExit.Incomplete } && Unanswered.Ending(raised) is { } ending)
        {
            throw ending;
        }
    }

    /// <summary>The step's work (<see cref="RunAsync"/>).</summary>
    private async Task<FlowStepResult> RunAskedAsync(FlowStepRun run, CancellationToken cancellationToken)
    {

        var (place, context) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);
        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        var main = place.Repository;
        var upstream = FlowStepKeys.ReadAtStart(run, "folds");
        var owed = FoldLedger.Owed(store.ReadFolds(layout), upstream);

        // Nothing owed and no intent untold: there is nothing to commit, nor a set an attempt before left staged, for a set
        // stages paths owed until a commit takes them.
        if (owed.Paths.Count == 0 && owed.Ignored.Count == 0 && owed.Unsettled.Count == 0)
        {
            return MadeBefore(layout, run, upstream);
        }

        // The tree's lock, from the first read of the main tree's git to the commit's own check: the branch, a set an
        // attempt before left staged, the index, each path's digest and its marks are read under it, so what is staged and
        // committed is what they weighed - a side-task's write or leg waits it out, as the step waits out theirs, and
        // what the step waited out for it is what its record says. The step's own stop ends the wait, nothing read or
        // staged. One hold for all of it: a second take on another thread would wait on this one forever.
        using var tree = await MainTreeWriteLock.TakeAsync(main, cancellationToken).ConfigureAwait(false);

        // The run's work is committed on the branch it started on, or not at all.
        if (place.OffItsBranch(run.Spelling, await git.GetBranchAsync(main, cancellationToken).ConfigureAwait(false), "staged") is { } off)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.Refused, off);
        }

        if (await SettleAsync(run, layout, main, upstream, tree, cancellationToken).ConfigureAwait(false) is { } settled)
        {
            return settled;
        }

        if (owed.Unsettled.Count > 0)
        {
            return FlowStepResult.Ended(
                passed: false,
                HarnessExit.Refused,
                $"'{run.Spelling}' commits the folds upstream of it, and {string.Join(", ", owed.Unsettled.Select(fold => $"'{run.Ids.Said(fold.Instance)}'"))} left a fold's intent nobody settled, so what it wrote cannot be told: run that step again, then resume. Nothing was staged.");
        }

        // The index is the person's until the commit stages: anything in it would be swept into the commit.
        var status = await git.ReadStatusAsync(main, cancellationToken).ConfigureAwait(false);

        if (status.Where(entry => entry.IsStaged).ToList() is { Count: > 0 } held)
        {
            return FlowStepResult.Ended(
                passed: false,
                HarnessExit.Refused,
                $"'{run.Spelling}' commits only what the run's folds wrote, and the index holds {Names.Line([.. held.Select(entry => entry.Line)], "git status")}: commit or unstage it, then resume. Nothing was staged.");
        }

        // A path git ignores no commit takes, whatever it holds: it is marked so, and left out - asked again each time, as
        // the rules may have changed. One below a link is none the tree holds, and is asked of nothing that would look
        // through the link: git ignores none such. What is owed is read again once each path is marked as git answers now.
        var uncommitted = owed.Paths.Select(path => path.Path).Concat(owed.Ignored).Distinct(StringComparer.Ordinal).ToList();
        var linked = uncommitted.Where(path => UnfollowedFiles.IsBelowLink(fileSystem, main, path)).ToHashSet(StringComparer.Ordinal);
        var ignored = await git.FindIgnoredAsync(main, [.. uncommitted.Where(path => !linked.Contains(path))], cancellationToken).ConfigureAwait(false);
        ledger.Ignored(layout, uncommitted, ignored);

        var weighed = FoldLedger.Owed(store.ReadFolds(layout), upstream).Paths;
        var head = await git.ResolveCommitAsync(main, "HEAD", cancellationToken).ConfigureAwait(false);
        var differing = head is null ? null : await FoldLedger.DifferingAsync(git, fileSystem, main, [.. weighed.Select(path => path.Path)], cancellationToken, head).ConfigureAwait(false);
        var staging = new List<(FoldOwedPath Path, string? Holds)>();
        var byHand = new List<(FoldOwedPath Path, string? Holds)>();
        var changed = new List<FoldOwedPath>();

        foreach (var path in weighed)
        {
            var full = Path.Combine(main, path.Path);
            var below = linked.Contains(path.Path);
            var holds = below ? null : await FileContentHash.OfFileAsync(fileSystem, full, cancellationToken).ConfigureAwait(false);
            var clean = differing?.Contains(path.Path) == false;

            // Where no file is, a path that holds anything else - a directory, a repository made there among what one may
            // be - is no deletion a fold left, whatever HEAD holds: changed since. Staged, git rm would ask a repository
            // there for the state of its work tree, which its own git answers by running its own configuration. Nor is one
            // below a link, which git stages nothing of or looks through, until HEAD holds none there either.
            if (below ? !clean : holds is null && fileSystem.KindOf(full) != PathKind.None)
            {
                changed.Add(path);
                continue;
            }

            // What its fold left, still to commit or committed by hand; else, held as HEAD holds it and not what the folds
            // found there, a commit made by hand of the path as a person changed it after; else changed since - edited and
            // not committed, or the fold's change undone - which a commit of the rest would leave half a fold.
            if (string.Equals(holds, path.Digest, StringComparison.Ordinal) || (clean && !string.Equals(holds, path.Before, StringComparison.Ordinal)))
            {
                (clean ? byHand : staging).Add((path, holds));
            }
            else
            {
                changed.Add(path);
            }
        }

        if (changed.Count > 0)
        {
            return FlowStepResult.Ended(
                passed: false,
                HarnessExit.Refused,
                $"{Names.Line([.. changed.Select(path => $"'{path.Path}' (folded by '{run.Ids.Said(path.LeftBy)}')")], $"git status, against the run's {Path.GetFileName(store.StandsIn(layout.FoldsFile))}")} {(changed.Count == 1 ? "has" : "have")} changed since; "
                + $"commit or restore {(changed.Count == 1 ? "it" : "them")}, then resume. Nothing was staged.");
        }

        // git add stages nothing of a path the index marks assume-unchanged, and refuses one it marks skip-worktree: a
        // commit of the rest would be half a fold.
        if (await MarkedAsync(main, [.. staging.Select(path => path.Path.Path)], cancellationToken).ConfigureAwait(false) is { Count: > 0 } marked)
        {
            return FlowStepResult.Ended(
                passed: false,
                HarnessExit.Refused,
                $"'{run.Spelling}' commits what its folds left at {Names.Line(marked, "git ls-files -v")}, which git add would not stage: clear each mark with git update-index "
                + "--no-assume-unchanged -- <path>, or --no-skip-worktree, then resume. Nothing was staged.");
        }

        if (byHand.Count > 0)
        {
            ledger.Committed(layout, ledger.Staging(layout, run.Instance, run.Attempt, head, CommitPathsOf(byHand), FoldsOf(byHand)), head!);
        }

        if (staging.Count == 0)
        {
            return MadeBefore(layout, run, upstream, tree.Waited);
        }

        // The message is filled only where there is something to commit, and before anything is staged.
        if (CommitTemplate.Message(context.Config.Commit, run.Step.Message, run.Step.Variables, out var unwritten) is not { } message)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, $"'{run.Spelling}' {unwritten}. Nothing was staged.");
        }

        // The commit runs the repository's hooks, the agents' work among what they read: inside the isolation, decided
        // before anything is staged, so a step refused for want of it leaves the index as it found it - the user's SSH agent
        // reached where the commit is signed with an ssh key.
        var signsWithSsh = await GitSsh.SignsCommitsWithSshAsync(git, main, cancellationToken).ConfigureAwait(false);
        using var hooks = await isolation.ForExecutionAsync(context.Config, ExecutionGrounds.OfHooks(context.Config, context.Layout.MainCheckoutRoot, main, signsWithSsh), context.Layout.MainCheckoutRoot, cancellationToken)
            .ConfigureAwait(false);

        if (hooks.Refusal($"'{run.Spelling}'") is { } unisolated)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.ToolMissing, $"{unisolated}. Nothing was staged.");
        }

        var messageFile = layout.InstanceCommitMessageFile(fileSystem, run.Instance);
        fileSystem.CreateDirectory(Path.GetDirectoryName(messageFile)!);
        fileSystem.WriteAllTextAtomic(messageFile, message, cancellationToken);

        var id = ledger.Staging(layout, run.Instance, run.Attempt, head, CommitPathsOf(staging), FoldsOf(staging));
        var paths = staging.Select(path => path.Path.Path).ToList();
        var limit = WorkflowStepTypes.CommandLimitOf(run.Step);

        // A command that did not finish in time (21) leaves the set staged as it stands, for the next attempt to settle.
        var made = await _commits.MadeAsync(
            main,
            [.. staging.Where(path => path.Holds is not null).Select(path => path.Path.Path)],
            [.. staging.Where(path => path.Holds is null).Select(path => path.Path.Path)],
            messageFile,
            context.Config.Commit.SignOff,
            limit,
            hooks.ForProcess,
            cancellationToken).ConfigureAwait(false);

        if (made.Refused is { } refused)
        {
            // git said no - a hook among the reasons: what was staged goes back out of the index, owed still, and the step
            // fails with what git said. Where git will not unstage it either, the set stays staged for the next attempt to
            // settle, as a cancelled attempt's does.
            if (made.NotUnstaged is { } unstaging)
            {
                return FlowStepResult.Refused(
                    refused,
                    $"'{run.Spelling}': " + ReportText.Clauses([refused.Message, $"what it staged could not be unstaged ({unstaging.Message}): fix what git reported, then resume, which settles it."]) + hooks.BesideTheHooksWords,
                    Isolated(hooks));
            }

            ledger.Unstaged(layout, id);
            return FlowStepResult.Refused(refused, $"'{run.Spelling}': {ReportText.Clause(refused.Message)}; what it staged was unstaged: fix what git reported, then resume.{hooks.BesideTheHooksWords}", Isolated(hooks));
        }

        var sha = made.Sha!;

        // What the hooks left in the main checkout's git directory that no git may go on over ends the step before any is.
        if (await hooks.AfterwardAsync(CancellationToken.None).ConfigureAwait(false) is { } left)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, $"'{run.Spelling}' made {ReportText.Commit(sha)}, and {left}.", Isolated(hooks));
        }

        // The commit is held to the set, over the commit the branch named before it: it stands on that one alone - a hook
        // may move the branch to a commit of its own, standing on another that carries anything - and changes the set's
        // paths alone against it - a hook may stage more into it, and git may leave a path of it out. One that is not the
        // set's alone is never undone - history is a person's to rewrite - and the set stays staged beside it, for the next
        // attempt to settle from what the person made of it.
        if (await _commits.StrayAsync(main, head, sha, paths, $"the run's {OrchestratorLayout.FoldsFileName}", cancellationToken).ConfigureAwait(false) is { } stray)
        {
            if (stray.Besides.Count > 0 || stray.Without.Count > 0)
            {
                ledger.Strayed(layout, id, new FlowCommitStray(sha, stray.Besides, stray.Without));
            }

            return FlowStepResult.Ended(
                passed: false,
                HarnessExit.CommandFailed,
                $"'{run.Spelling}' made {ReportText.Commit(sha)}, and it is not what its folds left alone: {stray.Said}"
                + $" - a hook, or git, made it so. The commit is left as it is: keep it, or undo it with {stray.Undo}, then resume, which settles it.",
                Isolated(hooks));
        }

        ledger.Committed(layout, id, sha);
        return Done(committed: true, sha, paths, FoldLedger.IgnoredOf(store.ReadFolds(layout), upstream), tree.Waited, hooks);
    }

    /// <summary>
    /// Settles each staged set an attempt of this step left - its commit made or not, a crash between telling which: where
    /// HEAD moved, the tree holds at each of its paths what the set staged there, and HEAD holds it so
    /// (<see cref="FoldLedger.DifferingAsync"/>), the commit took them, and the step is done with it; else no commit did -
    /// a HEAD another commit moved, its paths put back, reads clean in git's status all the same - so what the index holds
    /// of it is unstaged and the set marked so, owed still, for this attempt to stage again whole. Under the step's one hold
    /// of the tree's lock, <paramref name="tree"/>: what a settle unstages is written to the main tree's index, as the
    /// staging it settles was.
    /// </summary>
    private async Task<FlowStepResult?> SettleAsync(FlowStepRun run, OrchestratorLayout layout, string main, IReadOnlyList<string> upstream, MachineWideHold tree, CancellationToken cancellationToken)
    {
        foreach (var left in store.ReadFolds(layout)?.StagedBy(run.Instance) ?? [])
        {
            var head = await git.ResolveCommitAsync(main, "HEAD", cancellationToken).ConfigureAwait(false);
            var paths = left.Paths.Select(path => path.Path).ToList();

            if (head is not null
                && !string.Equals(head, left.Head, StringComparison.Ordinal)
                && await AsStagedAsync(main, left.Paths, cancellationToken).ConfigureAwait(false)
                && (await FoldLedger.DifferingAsync(git, fileSystem, main, paths, cancellationToken, head).ConfigureAwait(false)).Count == 0)
            {
                if (left.Strayed is null && await SweptAsync(run, layout, main, left, head, paths, cancellationToken).ConfigureAwait(false) is { } swept)
                {
                    return swept;
                }

                ledger.Committed(layout, left.Id, head);
                return Done(committed: true, head, paths, FoldLedger.IgnoredOf(store.ReadFolds(layout), upstream), tree.Waited);
            }

            var status = await git.ReadStatusAsync(main, cancellationToken).ConfigureAwait(false);

            if (FoldLedger.DifferingOf(status.Where(entry => entry.IsStaged)).Intersect(paths, StringComparer.Ordinal).ToList() is { Count: > 0 } held)
            {
                await publisher.UnstageAsync(main, held, WorkflowStepTypes.CommandLimitOf(run.Step), cancellationToken).ConfigureAwait(false);
            }

            ledger.Unstaged(layout, left.Id);
        }

        return null;
    }

    /// <summary>
    /// What a commit found to hold the staged set <paramref name="left"/> took besides, said once as one just made is: the
    /// attempt that made it may have ended before it read what it made. The commit is the first since the set was staged that
    /// took a path of it - one made on it since, a person's or another step's, is none of the set's - and it is held to its own
    /// parent, for one made between the staging and it is no part of it; one of several parents is a merge, which no staging
    /// makes. The set stays staged
    /// with what that commit took kept beside it (<see cref="FlowCommitEntry.Strayed"/>), so the next attempt settles it from
    /// what the person made of it. Null where it took nothing besides.
    /// </summary>
    private async Task<FlowStepResult?> SweptAsync(FlowStepRun run, OrchestratorLayout layout, string main, FlowCommitEntry left, string head, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        // git lists the newest first.
        if ((await git.CountTouchesAsync(main, left.Head, head, paths, StringComparison.Ordinal, cancellationToken).ConfigureAwait(false)).LastOrDefault()?.Commit is not { } took
            || await git.ParentsOfAsync(main, took, cancellationToken).ConfigureAwait(false) is not { Count: <= 1 } parents)
        {
            return null;
        }

        if (await _commits.StrayAsync(main, parents.SingleOrDefault(), took, paths, $"the run's {OrchestratorLayout.FoldsFileName}", cancellationToken).ConfigureAwait(false) is not { Besides.Count: > 0 } stray)
        {
            return null;
        }

        ledger.Strayed(layout, left.Id, new FlowCommitStray(took, stray.Besides, stray.Without));

        return FlowStepResult.Ended(
            passed: false,
            HarnessExit.CommandFailed,
            $"what '{run.Spelling}' staged is in {ReportText.Commit(took)}, and that is not what its folds left alone: {stray.Said}."
            + $" The commit is left as it is: keep it, or undo it{(string.Equals(took, head, StringComparison.Ordinal) ? string.Empty : ", and every commit made after it,")} with {stray.Undo}, then resume, which settles it.");
    }

    /// <summary>
    /// Whether the main tree holds at each of <paramref name="paths"/> what a staged set staged there: its digest, or no
    /// file for a deletion - and none below a link, where nothing is looked up.
    /// </summary>
    private async Task<bool> AsStagedAsync(string main, IReadOnlyList<FlowCommitPath> paths, CancellationToken cancellationToken)
    {
        foreach (var path in paths)
        {
            var holds = UnfollowedFiles.IsBelowLink(fileSystem, main, path.Path)
                ? null
                : await FileContentHash.OfFileAsync(fileSystem, Path.Combine(main, path.Path), cancellationToken).ConfigureAwait(false);

            if (!string.Equals(holds, path.Digest, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Each of <paramref name="paths"/> the index marks assume-unchanged or skip-worktree, quoted with its mark: git add
    /// stages nothing of the one, and refuses the other.
    /// </summary>
    private async Task<IReadOnlyList<string>> MarkedAsync(string main, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        if (paths.Count == 0)
        {
            return [];
        }

        return
        [
            .. (await git.ListIndexAsync(main, paths, cancellationToken).ConfigureAwait(false))
                .Where(entry => entry.IsAssumedUnchanged || entry.IsSkipWorktree)
                .DistinctBy(entry => entry.Name.Quoted, StringComparer.Ordinal)
                .Select(entry => $"'{entry.Path}' ({string.Join(", ", [.. entry.IsAssumedUnchanged ? ["assume-unchanged"] : Array.Empty<string>(), .. entry.IsSkipWorktree ? ["skip-worktree"] : Array.Empty<string>()])})"),
        ];
    }

    /// <summary>
    /// The step done with nothing left to commit: with the commit an attempt of it made before - its ending cut off before
    /// it was recorded - where one did, else having committed nothing. A set it marked taken by HEAD, which it found there,
    /// is no commit of its own. Where it found that under the tree's lock, how long it waited for the lock is said.
    /// </summary>
    private FlowStepResult MadeBefore(OrchestratorLayout layout, FlowStepRun run, IReadOnlyList<string> upstream, TimeSpan waited = default)
    {
        var file = store.ReadFolds(layout);
        var ignored = FoldLedger.IgnoredOf(file, upstream);

        return file?.NewestCommits(run.Instance).FirstOrDefault(commit => commit.Sha != commit.Head) is { } made
            ? Done(committed: true, made.Sha, [.. made.Paths.Select(path => path.Path)], ignored, waited)
            : Done(committed: false, sha: null, [], ignored, waited);
    }

    /// <summary>The paths of a staged set, each with what the main tree holds there.</summary>
    private static IReadOnlyList<FlowCommitPath> CommitPathsOf(IEnumerable<(FoldOwedPath Path, string? Holds)> paths)
        => [.. paths.Select(path => new FlowCommitPath(path.Path.Path, path.Holds))];

    /// <summary>Every fold the paths settle, each once.</summary>
    private static IReadOnlyList<string> FoldsOf(IEnumerable<(FoldOwedPath Path, string? Holds)> paths)
        => [.. paths.SelectMany(path => path.Path.Folds).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// The step done: whether it committed, the commit, the paths it took, those its folds changed that git ignores,
    /// where it ran git's commit, the isolation the repository's hooks ran under, and, where it waited for the tree's
    /// lock, how long and what it waited for.
    /// </summary>
    private static FlowStepResult Done(bool committed, string? sha, IReadOnlyList<string> paths, IReadOnlyList<string> ignored, TimeSpan waited, ExecutionIsolation? hooks = null)
    {
        var output = new JsonObject
        {
            ["committed"] = committed,
            ["sha"] = sha,
            ["paths"] = new JsonArray([.. paths.Select(path => (JsonNode?)path)]),
            ["ignored"] = new JsonArray([.. ignored.Select(path => (JsonNode?)path)]),
        };

        if (hooks is not null)
        {
            output["isolation"] = hooks.Record.ToOutput();
        }

        return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: MainTreeWriteLock.WaitedFor(waited, output));
    }

    /// <summary>What a step that ran git's commit and failed answers: the isolation the repository's hooks ran under.</summary>
    private static JsonObject Isolated(ExecutionIsolation hooks) => new() { ["isolation"] = hooks.Record.ToOutput() };
}
