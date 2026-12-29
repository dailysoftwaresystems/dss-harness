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
/// The commit runs the repository's commit hooks - or, where none stands and the machine's isolation lets git make no commit inside it, git alone with the hooks off (<see cref="ExecutionIsolation.GitAlone"/>) - inside the operating system's isolation of the agents' work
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
/// <param name="sshHosts">Says where ssh takes a submodule's push: nothing is committed in one that goes where no person was shown.</param>
public sealed class CommitStepRunner(
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    OrchestrationStore store,
    FoldLedger ledger,
    IGitClient git,
    IGitPublisher publisher,
    IFileSystem fileSystem,
    IAgentIsolation isolation,
    SshHostNames sshHosts) : IFlowStepTypeRunner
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

        if (await SettleAsync(run, layout, new Repository(main, null), upstream, tree, cancellationToken).ConfigureAwait(false) is { } settled)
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

        // Each submodule the folds wrote in, the innermost first, each a commit of its own on the run's branch there; then the
        // tree's own repository, whose commit takes the rest and records what was committed in each.
        var submodules = await FoldLedger.SubmodulesOfAsync(git, fileSystem, main, [.. owed.Paths.Select(path => path.Path), .. owed.Ignored], null, cancellationToken).ConfigureAwait(false);
        var places = new TreeGit(git, submodules);
        var made = new List<Recorded>();

        // Part of a fold is no commit's: one whose write ended part way left it at a path another fold wrote too, or is among
        // the folds upstream itself, and what its step settled of it since is that part. The commit of what puts that fold
        // right is another matter: the part is what its agent was handed and worked on. Asked before the first commit of any
        // repository, so none is made of a set another then refuses.
        var staged = owed.Paths.Select(path => path.Path).Concat(owed.Ignored).ToHashSet(StringComparer.Ordinal);

        foreach (var part in (await ledger.PartWayAsync(git, layout, main, cancellationToken).ConfigureAwait(false)).Where(fold => !run.Mends.Contains(fold.Fold.Instance, StringComparer.Ordinal)))
        {
            // One git ignores is in no commit; one it ignored before and no longer does is in this one.
            var written = part.Written.Where(staged.Contains).ToList();
            var ignored = await places.FindIgnoredAsync(main, [.. written.Where(path => !UnfollowedFiles.IsBelowLink(fileSystem, main, path))], cancellationToken).ConfigureAwait(false);

            if (written.Where(path => !ignored.Contains(path)).ToList() is { Count: > 0 } would)
            {
                return FlowStepResult.Ended(
                    passed: false,
                    HarnessExit.Refused,
                    $"'{run.Spelling}' would commit {Names.Line(would, $"the run's {OrchestratorLayout.FoldsFileName}")}, where the main tree holds part of {part.Said}. {part.Ends}. Nothing was staged.")
                    with { Cause = OutcomeCause.FoldUnfinished };
            }
        }

        foreach (var submodule in submodules.OrderByDescending(path => path.Count(letter => letter == '/')).ThenBy(path => path, StringComparer.Ordinal))
        {
            var own = new Repository(main, submodule);
            var (ended, commit) = await CommitAsync(run, context, place, layout, own, places, owed, made, upstream, tree, cancellationToken).ConfigureAwait(false);

            if (ended is not null)
            {
                return ended;
            }

            if (commit is not null)
            {
                made.Add(commit);
            }
        }

        return (await CommitAsync(run, context, place, layout, new Repository(main, null), places, owed, made, upstream, tree, cancellationToken).ConfigureAwait(false)).Ended!;
    }

    /// <summary>One repository of the tree, as a commit is made in it: its own, or a submodule's, whose paths the ledger says from the tree's root and git from the submodule's.</summary>
    /// <param name="Main">The tree's root.</param>
    /// <param name="Submodule">The submodule, by its path from there; null for the tree's own repository.</param>
    private sealed record Repository(string Main, string? Submodule)
    {
        /// <summary>Where git is asked.</summary>
        public string Directory => Submodule is null ? Main : Path.Combine(Main, Submodule);

        /// <summary>A path of the tree as this repository's git names it.</summary>
        public string In(string path) => Submodule is null ? path : path[(Submodule.Length + 1)..];

        /// <summary>A path of this repository's as the tree names it.</summary>
        public string From(string path) => Submodule is null ? path : $"{Submodule}/{path}";

        /// <summary>What a message says of a place that is not the main checkout.</summary>
        public string Said => Submodule is null ? string.Empty : $" in submodule '{Submodule}'";
    }

    /// <summary>What a commit step committed in a submodule, for the repository around it to record.</summary>
    /// <param name="Submodule">The submodule.</param>
    /// <param name="Sha">The commit that stands there.</param>
    /// <param name="Ids">The ledger's entries of it, and of what it records in turn.</param>
    /// <param name="Folds">The folds they settle.</param>
    private sealed record Recorded(string Submodule, string Sha, IReadOnlyList<string> Ids, IReadOnlyList<string> Folds);

    /// <summary>
    /// The commit of what is owed in one repository, under the tree's lock: how the step ended there, or what a submodule holds now for the repository around it to
    /// record - null where nothing of it is to be recorded. The tree's own repository always ends the step.
    /// </summary>
    private async Task<(FlowStepResult? Ended, Recorded? Made)> CommitAsync(
        FlowStepRun run,
        HarnessContext context,
        FlowRunPlace place,
        OrchestratorLayout layout,
        Repository own,
        TreeGit places,
        FoldOwed owed,
        IReadOnlyList<Recorded> made,
        IReadOnlyList<string> upstream,
        MachineWideHold tree,
        CancellationToken cancellationToken)
    {
        var (main, directory) = (own.Main, own.Directory);
        IReadOnlyList<Recorded> within = [.. made.Where(commit => places.RepositoryOf(commit.Submodule) == own.Submodule)];

        // The index is the person's until the commit stages: anything in it would be swept into the commit.
        var status = await git.ReadStatusAsync(directory, cancellationToken).ConfigureAwait(false);

        if (status.Where(entry => entry.IsStaged).ToList() is { Count: > 0 } held)
        {
            return Ended(
                HarnessExit.Refused,
                $"'{run.Spelling}' commits only what the run's folds wrote, and the index{own.Said} holds {Names.Line([.. held.Select(entry => entry.Line)], "git status")}: commit or unstage it, then resume. Nothing was staged.");
        }

        // A path git ignores no commit takes, whatever it holds: it is marked so, and left out - asked again each time, as
        // the rules may have changed. One below a link is none the tree holds, and is asked of nothing that would look
        // through the link: git ignores none such. What is owed is read again once each path is marked as git answers now.
        var uncommitted = owed.Paths.Select(path => path.Path).Concat(owed.Ignored).Where(path => places.RepositoryOf(path) == own.Submodule).Distinct(StringComparer.Ordinal).ToList();
        var linked = uncommitted.Where(path => UnfollowedFiles.IsBelowLink(fileSystem, main, path)).ToHashSet(StringComparer.Ordinal);
        var ignored = await places.FindIgnoredAsync(main, [.. uncommitted.Where(path => !linked.Contains(path))], cancellationToken).ConfigureAwait(false);
        ledger.Ignored(layout, uncommitted, ignored);

        var file = store.ReadFolds(layout);
        IReadOnlyList<FoldOwedPath> weighed = [.. FoldLedger.Owed(file, upstream).Paths.Where(path => places.RepositoryOf(path.Path) == own.Submodule)];
        var head = await git.ResolveCommitAsync(directory, "HEAD", cancellationToken).ConfigureAwait(false);

        if (own.Submodule is not null && weighed.Count == 0 && within.Count == 0)
        {
            return (null, null);
        }

        // In a submodule the run commits on a branch of its own, and only on the commit the tree records there or its own.
        var (branch, refused) = own.Submodule is null ? (null, null) : await BranchInAsync(run, place, own, places, file, head, cancellationToken).ConfigureAwait(false);

        if (refused is not null)
        {
            return (FlowStepResult.Ended(passed: false, HarnessExit.Refused, refused), null);
        }

        var differing = head is null ? null : (await FoldLedger.DifferingAsync(git, fileSystem, directory, [.. weighed.Select(path => own.In(path.Path))], cancellationToken, head).ConfigureAwait(false)).Select(own.From).ToHashSet(StringComparer.Ordinal);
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
            return Ended(
                HarnessExit.Refused,
                $"{Names.Line([.. changed.Select(path => $"'{path.Path}' (folded by '{run.Ids.Said(path.LeftBy)}')")], $"git status, against the run's {Path.GetFileName(layout.FoldsFile)}")} {(changed.Count == 1 ? "has" : "have")} changed since; "
                + $"commit or restore {(changed.Count == 1 ? "it" : "them")}, then resume. Nothing was staged.");
        }

        // What a fold wrote before a repository stood there, or an earlier version's, is no file of this tree's to commit.
        var apart = staging
            .Select(path => (path.Path.Path, In: NestedRepository.Above(fileSystem, main, path.Path.Path, own.Submodule)))
            .Where(path => path.In is not null)
            .ToList();

        if (apart.Count > 0)
        {
            return Ended(
                HarnessExit.Refused,
                $"'{run.Spelling}' commits what its folds left at {Names.Line([.. apart.Select(path => $"'{path.Path}' (in '{path.In}')")], "git status")}, in a directory that holds a .git of its own - "
                + "another repository, or another worktree - whose files are none of this tree's to commit: move that directory out of the tree, or restore the files there, then resume. Nothing was staged.");
        }

        // git add stages nothing of a path the index marks assume-unchanged, and refuses one it marks skip-worktree: a
        // commit of the rest would be half a fold.
        if (await MarkedAsync(own, [.. staging.Select(path => path.Path.Path)], cancellationToken).ConfigureAwait(false) is { Count: > 0 } marked)
        {
            return Ended(
                HarnessExit.Refused,
                $"'{run.Spelling}' commits what its folds left at {Names.Line(marked, "git ls-files -v")}, which git add would not stage: clear each mark with git update-index "
                + "--no-assume-unchanged -- <path>, or --no-skip-worktree, then resume. Nothing was staged.");
        }

        // Each submodule committed in, by the commit it stands at: recorded here already, by a person or by an attempt before,
        // or this commit's to record.
        var recorded = new List<Recorded>();
        var recording = new List<Recorded>();

        foreach (var commit in within)
        {
            if (await git.ResolveCommitAsync(Path.Combine(main, commit.Submodule), "HEAD", cancellationToken).ConfigureAwait(false) is var stands && stands != commit.Sha)
            {
                return Ended(HarnessExit.Refused, $"'{run.Spelling}' committed {ReportText.Commit(commit.Sha)} in submodule '{commit.Submodule}', and it stands at {(stands is null ? "no commit" : ReportText.Commit(stands))} since: put it back, then resume. Nothing was staged{own.Said}.");
            }

            var entry = head is null ? null : (await git.ListEntriesAtAsync(directory, head, [own.In(commit.Submodule)], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(own.In(commit.Submodule));
            (entry is { IsSubmodule: true } && entry.ObjectId == commit.Sha ? recorded : recording).Add(commit);
        }

        var ids = new List<string>();

        if (byHand.Count > 0 || recorded.Count > 0)
        {
            ids.Add(ledger.Staging(layout, run.Instance, run.Attempt, head, [.. CommitPathsOf(byHand), .. PointersOf(recorded)], FoldsOf(byHand, recorded), branch is null ? null : (own.Submodule!, branch.Name), IdsOf(recorded)));
            ledger.Committed(layout, ids[^1], head!);
        }

        if (staging.Count == 0 && recording.Count == 0)
        {
            return own.Submodule is null
                ? (MadeBefore(layout, run, upstream, tree.Waited), null)
                : (null, ids.Count == 0 ? null : new Recorded(own.Submodule, head!, [.. ids, .. IdsOf(recorded)], FoldsOf(byHand, recorded)));
        }

        // No commit is made in a repository nobody approved, whatever brought the work this far.
        if (own.Submodule is { } unasked && await SubmoduleBranches.NotApprovedAsync(run, git, main, unasked, platform, sshHosts, cancellationToken).ConfigureAwait(false) is { } unapproved)
        {
            return Ended(HarnessExit.Refused, $"{unapproved}. Nothing was staged{own.Said}.");
        }

        // The message is filled only where there is something to commit, and before anything is staged.
        if (CommitTemplate.Message(context.Config.Commit, run.Step.Message, run.Step.Variables, out var unwritten) is not { } message)
        {
            return Ended(HarnessExit.ConfigInvalid, $"'{run.Spelling}' {unwritten}. Nothing was staged{own.Said}.");
        }

        // The commit runs the repository's hooks, the agents' work among what they read: inside the isolation, decided
        // before anything is staged, so a step refused for want of it leaves the index as it found it - the user's SSH agent
        // reached where the commit is signed with an ssh key.
        var signsWithSsh = await GitSsh.SignsCommitsWithSshAsync(git, directory, cancellationToken).ConfigureAwait(false);
        using var hooks = await isolation.ForExecutionAsync(context.Config, ExecutionGrounds.OfHooks(context.Config, context.Layout.MainCheckoutRoot, directory, signsWithSsh), context.Layout.MainCheckoutRoot, cancellationToken)
            .ConfigureAwait(false);

        if (hooks.Refusal($"'{run.Spelling}'") is { } unisolated)
        {
            return Ended(HarnessExit.ToolMissing, $"{unisolated}. Nothing was staged{own.Said}.");
        }

        var messageFile = layout.InstanceCommitMessageFile(fileSystem, run.Instance);
        fileSystem.CreateDirectory(Path.GetDirectoryName(messageFile)!);
        fileSystem.WriteAllTextAtomic(messageFile, message, cancellationToken);

        var id = ledger.Staging(layout, run.Instance, run.Attempt, head, [.. CommitPathsOf(staging), .. PointersOf(recording)], FoldsOf(staging, recording), branch is null ? null : (own.Submodule!, branch.Name), IdsOf(recording));
        IReadOnlyList<string> paths = [.. staging.Select(path => own.In(path.Path.Path)), .. recording.Select(commit => own.In(commit.Submodule))];
        var limit = WorkflowStepTypes.CommandLimitOf(run.Step);

        if (branch is { Taken: false })
        {
            await publisher.OnBranchAsync(directory, branch.Name, branch.Made, limit, cancellationToken).ConfigureAwait(false);
        }

        // A command that did not finish in time (21) leaves the set staged as it stands, for the next attempt to settle.
        var commits = await _commits.MadeAsync(
            directory,
            [.. staging.Where(path => path.Holds is not null).Select(path => own.In(path.Path.Path)), .. recording.Select(commit => own.In(commit.Submodule))],
            [.. staging.Where(path => path.Holds is null).Select(path => own.In(path.Path.Path))],
            messageFile,
            context.Config.Commit.SignOff,
            limit,
            hooks.ForProcess,
            cancellationToken,
            hooks.GitAlone).ConfigureAwait(false);

        if (commits.Refused is { } refusal)
        {
            // git said no - a hook among the reasons: what was staged goes back out of the index, owed still, and the step
            // fails with what git said. Where git will not unstage it either, the set stays staged for the next attempt to
            // settle, as a cancelled attempt's does.
            if (commits.NotUnstaged is { } unstaging)
            {
                return (FlowStepResult.Refused(
                    refusal,
                    $"'{run.Spelling}'{own.Said}: " + ReportText.Clauses([refusal.Message, $"what it staged could not be unstaged ({unstaging.Message}): fix what git reported, then resume, which settles it."]) + hooks.BesideTheHooksWords,
                    Isolated(hooks)), null);
            }

            ledger.Unstaged(layout, id);
            return (FlowStepResult.Refused(refusal, $"'{run.Spelling}'{own.Said}: {ReportText.Clause(refusal.Message)}; what it staged was unstaged: fix what git reported, then resume.{hooks.BesideTheHooksWords}", Isolated(hooks)), null);
        }

        var sha = commits.Sha!;

        // What the hooks left in the main checkout's git directory that no git may go on over ends the step before any is.
        if (await hooks.AfterwardAsync(CancellationToken.None).ConfigureAwait(false) is { } left)
        {
            return (FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, $"'{run.Spelling}' made {ReportText.Commit(sha)}{own.Said}, and {left}.", Isolated(hooks)), null);
        }

        // The commit is held to the set, over the commit the branch named before it: it stands on that one alone - a hook
        // may move the branch to a commit of its own, standing on another that carries anything - and changes the set's
        // paths alone against it - a hook may stage more into it, and git may leave a path of it out. One that is not the
        // set's alone is never undone - history is a person's to rewrite - and the set stays staged beside it, for the next
        // attempt to settle from what the person made of it.
        if (await _commits.StrayAsync(directory, head, sha, paths, $"the run's {OrchestratorLayout.FoldsFileName}", cancellationToken).ConfigureAwait(false) is { } stray)
        {
            if (stray.Besides.Count > 0 || stray.Without.Count > 0)
            {
                ledger.Strayed(layout, id, new FlowCommitStray(sha, [.. stray.Besides.Select(own.From)], [.. stray.Without.Select(own.From)]));
            }

            return (FlowStepResult.Ended(
                passed: false,
                HarnessExit.CommandFailed,
                $"'{run.Spelling}' made {ReportText.Commit(sha)}{own.Said}, and it is not what its folds left alone: {stray.Said}"
                + $" - a hook, or git, made it so. The commit is left as it is: keep it, or undo it with {stray.Undo}, then resume, which settles it.",
                Isolated(hooks)), null);
        }

        ledger.Committed(layout, id, sha);

        return own.Submodule is null
            ? (Done(committed: true, sha, paths, store.ReadFolds(layout), upstream, tree.Waited, hooks), null)
            : (null, new Recorded(own.Submodule, sha, [.. ids, id, .. IdsOf(within)], [.. FoldsOf(byHand, recorded).Union(FoldsOf(staging, recording), StringComparer.Ordinal)]));

        static (FlowStepResult? Ended, Recorded? Made) Ended(int code, string why) => (FlowStepResult.Ended(passed: false, code, why), null);
    }

    /// <summary>The run's branch in a submodule.</summary>
    /// <param name="Name">Its short name.</param>
    /// <param name="Taken">Whether HEAD is on it.</param>
    /// <param name="Made">Whether it is still to be made.</param>
    private sealed record OwnBranch(string Name, bool Taken, bool Made);

    /// <summary>
    /// The branch the run commits on in the submodule <paramref name="own"/>, or why it may not: the one it committed on there before, else a new one of the run's
    /// name (<see cref="SubmoduleBranches.Names"/>), numbered where the submodule has such a branch, which is a person's. It begins at the commit the tree records, and no branch of a person's is moved: HEAD leaves the one it is on where it stands.
    /// </summary>
    private async Task<(OwnBranch? Branch, string? Refused)> BranchInAsync(FlowStepRun run, FlowRunPlace place, Repository own, TreeGit places, FlowFoldLedgerFile? file, string? head, CancellationToken cancellationToken)
    {
        var current = await git.GetBranchAsync(own.Directory, cancellationToken).ConfigureAwait(false);
        var last = file?.NewestIn(own.Submodule!);

        if (last?.Branch is { } before)
        {
            if (current == before)
            {
                return (new(before, Taken: true, Made: false), null);
            }

            // Left by a submodule update, which detaches HEAD where the branch stands; or never made, its step cut off first.
            var stands = await git.ResolveCommitAsync(own.Directory, $"refs/heads/{before}", cancellationToken).ConfigureAwait(false);

            return head is not null && (stands ?? last.Sha ?? last.Head) == head
                ? (new(before, Taken: false, Made: stands is null), null)
                : (null, $"'{run.Spelling}' commits{own.Said} on '{before}', the run's branch there, and it {(current is null ? "has its HEAD detached" : $"is on '{current}'")} at {(head is null ? "no commit" : ReportText.Commit(head))}: "
                    + $"check that branch out there, then resume. Nothing was staged{own.Said}.");
        }

        var recorded = await git.ResolveCommitAsync(own.Main, "HEAD", cancellationToken).ConfigureAwait(false) is { } tip ? await places.CommitInAsync(own.Main, tip, own.Submodule, cancellationToken).ConfigureAwait(false) : null;

        if (head is null || recorded != head)
        {
            return (null, $"'{run.Spelling}' commits{own.Said} on the commit the main tree records, {(recorded is null ? "which is none" : ReportText.Commit(recorded))}, and it stands at {(head is null ? "none" : ReportText.Commit(head))}: "
                + $"commit the newer one in the main tree, or run git submodule update -- {own.Submodule}, then resume. Nothing was staged{own.Said}.");
        }

        var listed = await git.RunAsync(own.Directory, ["for-each-ref", "--format=%(refname:lstrip=2)", "refs/heads"], cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!listed.Succeeded)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"git could not list the branches of submodule '{own.Submodule}': {listed.FailureSentence}");
        }

        var branches = listed.OutputLines;

        return (new(SubmoduleBranches.Free(place.Run, branches), Taken: false, Made: true), null);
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
    private async Task<FlowStepResult?> SettleAsync(FlowStepRun run, OrchestratorLayout layout, Repository around, IReadOnlyList<string> upstream, MachineWideHold tree, CancellationToken cancellationToken)
    {
        foreach (var left in store.ReadFolds(layout)?.StagedBy(run.Instance) ?? [])
        {
            var own = around with { Submodule = left.Repository };
            var head = await git.ResolveCommitAsync(own.Directory, "HEAD", cancellationToken).ConfigureAwait(false);
            var paths = left.Paths.Select(path => own.In(path.Path)).ToList();

            if (head is not null
                && !string.Equals(head, left.Head, StringComparison.Ordinal)
                && await AsStagedAsync(own.Main, left.Paths, cancellationToken).ConfigureAwait(false)
                && await HoldsAsync(own, left.Paths, head, cancellationToken).ConfigureAwait(false))
            {
                if (left.Strayed is null && await SweptAsync(run, layout, own, left, head, paths, cancellationToken).ConfigureAwait(false) is { } swept)
                {
                    return swept;
                }

                ledger.Committed(layout, left.Id, head);

                if (own.Submodule is null)
                {
                    return Done(committed: true, head, paths, store.ReadFolds(layout), upstream, tree.Waited);
                }

                // Made in a submodule, and the tree does not record it yet: the paths are owed until its own commit does.
                continue;
            }

            var status = await git.ReadStatusAsync(own.Directory, cancellationToken).ConfigureAwait(false);

            if (FoldLedger.DifferingOf(status.Where(entry => entry.IsStaged)).Intersect(paths, StringComparer.Ordinal).ToList() is { Count: > 0 } held)
            {
                await publisher.UnstageAsync(own.Directory, held, WorkflowStepTypes.CommandLimitOf(run.Step), cancellationToken).ConfigureAwait(false);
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
    private async Task<FlowStepResult?> SweptAsync(FlowStepRun run, OrchestratorLayout layout, Repository own, FlowCommitEntry left, string head, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        // git lists the newest first.
        if ((await git.CountTouchesAsync(own.Directory, left.Head, head, paths, StringComparison.Ordinal, cancellationToken).ConfigureAwait(false)).LastOrDefault()?.Commit is not { } took
            || await git.ParentsOfAsync(own.Directory, took, cancellationToken).ConfigureAwait(false) is not { Count: <= 1 } parents)
        {
            return null;
        }

        if (await _commits.StrayAsync(own.Directory, parents.SingleOrDefault(), took, paths, $"the run's {OrchestratorLayout.FoldsFileName}", cancellationToken).ConfigureAwait(false) is not { Besides.Count: > 0 } stray)
        {
            return null;
        }

        ledger.Strayed(layout, left.Id, new FlowCommitStray(took, [.. stray.Besides.Select(own.From)], [.. stray.Without.Select(own.From)]));

        return FlowStepResult.Ended(
            passed: false,
            HarnessExit.CommandFailed,
            $"what '{run.Spelling}' staged is in {ReportText.Commit(took)}{own.Said}, and that is not what its folds left alone: {stray.Said}."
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
            if (path.Commit is { } commit)
            {
                if (await git.ResolveCommitAsync(Path.Combine(main, path.Path), "HEAD", cancellationToken).ConfigureAwait(false) != commit)
                {
                    return false;
                }

                continue;
            }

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

    /// <summary>Whether the commit <paramref name="head"/> of <paramref name="own"/> holds each of <paramref name="paths"/> as the tree does: a file's content, and a submodule's commit.</summary>
    private async Task<bool> HoldsAsync(Repository own, IReadOnlyList<FlowCommitPath> paths, string head, CancellationToken cancellationToken)
    {
        IReadOnlyList<FlowCommitPath> submodules = [.. paths.Where(path => path.Commit is not null)];
        var held = submodules.Count == 0 ? null : await git.ListEntriesAtAsync(own.Directory, head, [.. submodules.Select(path => own.In(path.Path))], cancellationToken).ConfigureAwait(false);

        return submodules.All(path => held!.TryGetValue(own.In(path.Path), out var entry) && entry.IsSubmodule && entry.ObjectId == path.Commit)
            && (await FoldLedger.DifferingAsync(git, fileSystem, own.Directory, [.. paths.Where(path => path.Commit is null).Select(path => own.In(path.Path))], cancellationToken, head).ConfigureAwait(false)).Count == 0;
    }

    /// <summary>
    /// Each of <paramref name="paths"/> the index marks assume-unchanged or skip-worktree, quoted with its mark: git add
    /// stages nothing of the one, and refuses the other.
    /// </summary>
    private async Task<IReadOnlyList<string>> MarkedAsync(Repository own, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        if (paths.Count == 0)
        {
            return [];
        }

        return
        [
            .. (await git.ListIndexAsync(own.Directory, [.. paths.Select(own.In)], cancellationToken).ConfigureAwait(false))
                .Where(entry => entry.IsAssumedUnchanged || entry.IsSkipWorktree)
                .DistinctBy(entry => entry.Name.Quoted, StringComparer.Ordinal)
                .Select(entry => $"'{own.From(entry.Path)}' ({string.Join(", ", [.. entry.IsAssumedUnchanged ? ["assume-unchanged"] : Array.Empty<string>(), .. entry.IsSkipWorktree ? ["skip-worktree"] : Array.Empty<string>()])})"),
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

        return file?.NewestCommits(run.Instance).FirstOrDefault(commit => commit.Sha != commit.Head) is { } made
            ? Done(committed: true, made.Sha, [.. made.Paths.Select(path => path.Path)], file, upstream, waited)
            : Done(committed: false, sha: null, [], file, upstream, waited);
    }

    /// <summary>The paths of a staged set, each with what the main tree holds there.</summary>
    private static IReadOnlyList<FlowCommitPath> CommitPathsOf(IEnumerable<(FoldOwedPath Path, string? Holds)> paths)
        => [.. paths.Select(path => new FlowCommitPath(path.Path.Path, path.Holds))];

    /// <summary>Each submodule committed in, as the path the commit around it stages.</summary>
    private static IEnumerable<FlowCommitPath> PointersOf(IEnumerable<Recorded> submodules) => submodules.Select(commit => new FlowCommitPath(commit.Submodule, null, commit.Sha));

    /// <summary>The ledger's entries of what was committed in <paramref name="submodules"/>.</summary>
    private static IReadOnlyList<string> IdsOf(IEnumerable<Recorded> submodules) => [.. submodules.SelectMany(commit => commit.Ids).Distinct(StringComparer.Ordinal)];

    /// <summary>Every fold the paths settle, and what was committed in <paramref name="submodules"/>, each once.</summary>
    private static IReadOnlyList<string> FoldsOf(IEnumerable<(FoldOwedPath Path, string? Holds)> paths, IEnumerable<Recorded> submodules)
        => [.. paths.SelectMany(path => path.Path.Folds).Concat(submodules.SelectMany(commit => commit.Folds)).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// The step done: whether it committed, the commit, the paths it took, those its folds changed that git ignores, the
    /// newest commit the run made in each submodule with the branch it is on there,
    /// where it ran git's commit, the isolation the repository's hooks ran under, and, where it waited for the tree's
    /// lock, how long and what it waited for.
    /// </summary>
    private static FlowStepResult Done(bool committed, string? sha, IReadOnlyList<string> paths, FlowFoldLedgerFile? file, IReadOnlyList<string> upstream, TimeSpan waited, ExecutionIsolation? hooks = null)
    {
        var output = new JsonObject
        {
            ["committed"] = committed,
            ["sha"] = sha,
            ["paths"] = new JsonArray([.. paths.Select(path => (JsonNode?)path)]),
            ["ignored"] = new JsonArray([.. FoldLedger.IgnoredOf(file, upstream).Select(path => (JsonNode?)path)]),
        };

        if (file?.NewestInSubmodules is { Count: > 0 } submodules)
        {
            output["submodules"] = new JsonArray([.. submodules.Select(commit => (JsonNode)new JsonObject { ["path"] = commit.Repository, ["sha"] = commit.Sha, ["branch"] = commit.Branch })]);
        }

        if (hooks is not null)
        {
            output["isolation"] = hooks.Record.ToOutput();
        }

        return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: MainTreeWriteLock.WaitedFor(waited, output));
    }

    /// <summary>What a step that ran git's commit and failed answers: the isolation the repository's hooks ran under.</summary>
    private static JsonObject Isolated(ExecutionIsolation hooks) => new() { ["isolation"] = hooks.Record.ToOutput() };
}
