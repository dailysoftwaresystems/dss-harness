using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A <c>push</c> step: pushes the newest commit the run made, by its ledger
/// (<see cref="FlowCommitEntry.Committed"/>), else the one the run started on (<see cref="FlowRunPlace.StartCommit"/>) -
/// never whatever the branch names now, which a hook or a build working in the main checkout could have moved - to the
/// branch the main checkout is on, on the remote - the one the step names, else the one the run's branch goes to
/// (<see cref="FlowCheckout.Remote"/>) - as a fast-forward and never forced, through <see cref="IGitPublisher.PushAsync"/>
/// under the step's time limit, else the push's own (<see cref="PublisherCommands.Push"/>). It
/// answers whether the remote's branch moved, the remote, the branch and the commit it pushed, which a <c>ci-wait</c> that
/// names no commit waits on. HEAD detached, the main checkout on another branch than the run started on
/// (<see cref="FlowRunPlace.OffItsBranch"/>), no commit to push or no remote fails it 13 with nothing pushed; a push the
/// remote refused fails it 20, one that did not finish in time 21. A checkpoint push the switch keeps off never reaches it:
/// the engine skips it (<c>pushCheckpoints</c>). It begins to write as its <c>git push</c> runs
/// (<see cref="IFlowStepTypeRunner.TellsItsWrite"/>): whatever git did not answer before, a push the system had no room to
/// start among it, runs it again. Run again, it pushes what is pushed already, and answers <c>pushed</c> false.
/// The push runs the repository's push hooks inside the operating system's isolation of the agents' work
/// (<see cref="ExecutionGrounds.OfHooks"/>), as <c>isolation</c> in its output says; where this machine has none,
/// <c>agentPolicy.isolation: required</c> fails it 14 with nothing pushed, and <c>preferred</c> runs them outside.
/// </summary>
/// <param name="contextLoader">Finds the repository.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the run's ledger of its commits.</param>
/// <param name="git">Reads the main checkout: its branch and its remotes.</param>
/// <param name="publisher">Pushes.</param>
/// <param name="isolation">Decides the isolation the push's hooks run inside.</param>
public sealed class PushStepRunner(
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    OrchestrationStore store,
    IGitClient git,
    IGitPublisher publisher,
    IAgentIsolation isolation) : IFlowStepTypeRunner
{
    /// <inheritdoc/>
    public string Type => "push";

    /// <inheritdoc/>
    public bool TellsItsWrite => true;

    /// <inheritdoc/>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var (place, context) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);
        var tree = place.Repository;
        var checkout = await FlowCheckout.ReadAsync(git, tree, place.Definition, platform, cancellationToken).ConfigureAwait(false);

        if (checkout.Branch is not { } branch)
        {
            return Refused($"'{run.Spelling}' pushes the branch the main checkout is on, and its HEAD is detached: check out the run's branch, then resume. Nothing was pushed.");
        }

        if (place.OffItsBranch(run.Spelling, branch, "pushed") is { } off)
        {
            return Refused(off);
        }

        // What the run committed last - a commit step's, held to the folds it took, or one of config.json alone - else what it started on: never what
        // HEAD names now, which anything that wrote the main checkout's git directory since could have moved.
        if ((FoldLedger.NewestCommit(store.ReadFolds(OrchestratorLayout.Of(context.Layout, place.Run))) ?? place.StartCommit) is not { } commit)
        {
            return Refused($"'{run.Spelling}' pushes the commit the run made on '{branch}', and it has made none there and started on none. Nothing was pushed.");
        }

        if ((run.Step.Remote ?? checkout.Remote) is not { } remote)
        {
            return Refused($"'{run.Spelling}' pushes to the remote the run's branch goes to, and {checkout.NoRemote}: name one on the step. Nothing was pushed.");
        }

        if (checkout.NotARemote(remote) is { } unknown)
        {
            return Refused($"'{run.Spelling}' pushes to {unknown}: name one of them, or add it. Nothing was pushed.");
        }

        // The push runs the repository's hooks, the agents' work among what they read: inside the isolation, decided before
        // anything is pushed - the user's SSH agent reached where the push goes over ssh.
        var overSsh = await GitSsh.PushesOverSshAsync(git, tree, remote, platform, cancellationToken).ConfigureAwait(false);
        using var hooks = await isolation.ForExecutionAsync(context.Config, ExecutionGrounds.OfHooks(context.Config, context.Layout.MainCheckoutRoot, tree, overSsh), context.Layout.MainCheckoutRoot, cancellationToken)
            .ConfigureAwait(false);

        if (hooks.Refusal($"'{run.Spelling}'") is { } refused)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.ToolMissing, $"{refused}. Nothing was pushed.");
        }

        bool pushed;

        try
        {
            pushed = await publisher.PushAsync(tree, remote, commit, branch, WorkflowStepTypes.CommandLimitOf(run.Step), hooks.ForProcess, cancellationToken, run.Write.Begins).ConfigureAwait(false);
        }
        catch (HarnessException refusal) when (KnownCauses.Answerable(refusal) && hooks.BesideTheHooksWords.Length > 0 && (run.Write.Begun || refusal is { GitFailed: false, NotAnswered: false }))
        {
            // git's words for a hook that failed do not say what the tool knew kept it from running - no hook, where git did
            // not answer before the push ran.
            return FlowStepResult.Refused(refusal, ReportText.Sentence(refusal.Message) + hooks.BesideTheHooksWords, new JsonObject { ["isolation"] = hooks.Record.ToOutput() });
        }

        // What the hooks left in the tree's git directory that no git may go on over ends the step.
        if (await hooks.AfterwardAsync(CancellationToken.None).ConfigureAwait(false) is { } made)
        {
            var done = pushed ? $"pushed {commit} to" : $"found {commit} already on";

            return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, $"'{run.Spelling}' {done} {remote}'s '{branch}', and {made}.", new JsonObject { ["isolation"] = hooks.Record.ToOutput() });
        }

        return FlowStepResult.Ended(
            passed: true,
            HarnessExit.Success,
            output: new JsonObject { ["pushed"] = pushed, ["remote"] = remote, ["branch"] = branch, ["sha"] = commit, ["isolation"] = hooks.Record.ToOutput() });
    }

    private static FlowStepResult Refused(string why) => FlowStepResult.Ended(passed: false, HarnessExit.Refused, why);
}

/// <summary>
/// A <c>pull-request</c> step: opens the pull request of the branch the main checkout is on, against the base
/// its step names - filled from the run's inputs - else the branch the remote names its default
/// (<see cref="FlowCheckout.BaseBranch"/>), on the repository the address of the remote the run's branch goes to names
/// (<see cref="FlowCheckout.Forge"/>) - on the host ssh's configuration gives an address over ssh, an alias for one
/// account among several (<see cref="SshHostNames"/>), and where ssh's configuration names none, the host as the address
/// names it, as the forge's tool takes it then - with its title filled and its body - the file it names, filled as the
/// step started - written to its directory for the forge's tool to read. The forge's tool is always given the repository
/// by name and started in the step's own directory, which no work writes, never the main checkout: no git it runs reads a
/// repository, nor waits on what a work left in one (<see cref="Ci.GhProcess.RunApartAsync"/>). One already open from that branch to that base is
/// answered as it is, <c>created</c> false, so a step run again opens no second - one the machine did not answer
/// before the call that opens it ran is (<see cref="IFlowStepTypeRunner.TellsItsWrite"/>); its title and body are a person's then.
/// It answers the pull request's number and address - one open from a fork's branch of the same name is none of the run's
/// (<see cref="IGitPublisher.FindPullRequestAsync"/>). A title blank once filled fails it 12; HEAD detached, the main
/// checkout on another branch than the run started on (<see cref="FlowRunPlace.OffItsBranch"/>), no remote, a remote that
/// names no repository on a forge (<see cref="FlowCheckout.NotOnForge"/>) or no base it can tell fails it 13, nothing
/// opened; the forge's tool not there 14, saying no 20, not answering in time 21
/// (<see cref="Ci.GhProcess"/>). The run never merges what it opened.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="git">Reads the main checkout: its branch, its remotes and the address of the one used.</param>
/// <param name="publisher">Finds and opens the pull request.</param>
/// <param name="fileSystem">Writes the body the forge's tool reads.</param>
/// <param name="sshHosts">Says which host an address over ssh reaches.</param>
public sealed class PullRequestStepRunner(
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    IGitClient git,
    IGitPublisher publisher,
    IFileSystem fileSystem,
    SshHostNames sshHosts) : IFlowStepTypeRunner
{
    /// <inheritdoc/>
    public string Type => "pull-request";

    /// <inheritdoc/>
    public bool TellsItsWrite => true;

    /// <inheritdoc/>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var (place, context) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);
        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        var tree = place.Repository;
        var body = FlowStepKeys.TextAtStart(run, "body");

        if (run.Step.Title?.Trim() is not { Length: > 0 } title)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, $"'{run.Spelling}' has a title that is blank once filled, and a pull request takes one: give the step a title, or values that fill it. Nothing was opened.");
        }

        var checkout = await FlowCheckout.ReadAsync(git, tree, place.Definition, platform, cancellationToken).ConfigureAwait(false);

        if (checkout.Branch is not { } head)
        {
            return Refused($"'{run.Spelling}' opens the pull request of the branch the main checkout is on, and its HEAD is detached: check out the run's branch, then resume. Nothing was opened.");
        }

        if (place.OffItsBranch(run.Spelling, head, "opened") is { } off)
        {
            return Refused(off);
        }

        if (checkout.Remote is not { } remote)
        {
            return Refused($"'{run.Spelling}' opens its pull request on the remote the run's branch goes to, and {checkout.NoRemote}: name one on the push step. Nothing was opened.");
        }

        if (checkout.NotARemote(remote) is { } unknown)
        {
            return Refused($"'{run.Spelling}' opens its pull request on the remote the push step names, {unknown}: name one of them on the push step, or add it. Nothing was opened.");
        }

        if (checkout.BaseBranch(run.Step.Base is { Length: > 0 } named ? named : null) is not { } target)
        {
            return Refused($"'{run.Spelling}' cannot tell the branch its pull request goes to: it names no base, and remote '{remote}' names no default branch here. Name the base on the step, or read the remote's own with git remote set-head {remote} --auto. Nothing was opened.");
        }

        if (string.Equals(target, head, StringComparison.Ordinal))
        {
            return Refused($"'{run.Spelling}' would open a pull request from '{head}' to itself: the run's work is on a branch of its own, and its base is another. Nothing was opened.");
        }

        if (checkout.Forge is not { } forge)
        {
            return Refused($"'{run.Spelling}' opens its pull request on a forge, and {checkout.NotOnForge}: push to a remote on a forge, or leave the step out of a run whose remote has no pull requests (the shipped flow runs it only where orient.onForge). Nothing was opened.");
        }

        var address = forge;

        // Over ssh, the host ssh's configuration dials - ssh asked where git's push starts it, the checkout; where it names
        // none, the host as the address names it, as the forge's tool takes it then.
        if (address is { OverSsh: true } && await sshHosts.HostNameAsync(address.Host, tree, cancellationToken).ConfigureAwait(false) is { } dialed)
        {
            address = address with { Host = dialed };
        }

        var where = new GitPullRequestTarget(address.Repository, target, head);
        var limit = WorkflowStepTypes.CommandLimitOf(run.Step);

        // The forge's tool starts in the step's own directory, the tool's state, which no work writes: never the main checkout.
        var file = layout.InstancePullRequestBodyFile(fileSystem, run.Instance);
        var own = Path.GetDirectoryName(file)!;
        fileSystem.CreateDirectory(own);

        if (await publisher.FindPullRequestAsync(own, where, limit, cancellationToken).ConfigureAwait(false) is { } open)
        {
            return Answered(open, created: false);
        }

        fileSystem.WriteAllTextAtomic(file, body, cancellationToken);

        return Answered(await publisher.OpenPullRequestAsync(own, where, title, file, run.Step.Draft == true, limit, cancellationToken, run.Write.Begins).ConfigureAwait(false), created: true);
    }

    private static FlowStepResult Refused(string why) => FlowStepResult.Ended(passed: false, HarnessExit.Refused, why);

    private static FlowStepResult Answered(GitPullRequest request, bool created)
        => FlowStepResult.Ended(
            passed: true,
            HarnessExit.Success,
            output: new JsonObject { ["number"] = request.Number, ["url"] = request.Url, ["created"] = created });
}
