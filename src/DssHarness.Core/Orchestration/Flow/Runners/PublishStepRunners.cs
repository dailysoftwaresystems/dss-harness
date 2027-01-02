using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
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
/// <param name="sshHosts">Says where ssh takes a submodule's push, which goes nowhere a person was not shown.</param>
public sealed class PushStepRunner(
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    OrchestrationStore store,
    IGitClient git,
    IGitPublisher publisher,
    IAgentIsolation isolation,
    SshHostNames sshHosts) : IFlowStepTypeRunner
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
        var folds = store.ReadFolds(OrchestratorLayout.Of(context.Layout, place.Run));

        if ((FoldLedger.NewestCommit(folds) ?? place.StartCommit) is not { } commit)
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

        // Each submodule's commits first, the innermost before the one around it: the main repository is never pushed with a
        // commit that names one its remote does not have.
        var submodules = new JsonArray();

        foreach (var made in folds?.NewestInSubmodules ?? [])
        {
            var (failed, gone) = await SubmoduleAsync(run, context, tree, place.Run, made, folds!, cancellationToken).ConfigureAwait(false);

            if (failed is not null)
            {
                return failed;
            }

            submodules.Add(gone);
        }

        // Only the main repository's own push is the step's write: a submodule's asked again is no second one, as it answers
        // what stands there already.
        var (ended, pushed, record) = await PushedAsync(run, context, tree, remote, commit, branch, string.Empty, run.Write.Begins, cancellationToken).ConfigureAwait(false);

        if (ended is not null)
        {
            return ended;
        }

        var output = new JsonObject { ["pushed"] = pushed, ["remote"] = remote, ["branch"] = branch, ["sha"] = commit };

        if (submodules.Count > 0)
        {
            output["submodules"] = submodules;
        }

        output["isolation"] = record;

        return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: output);
    }

    /// <summary>Pushes what the run committed in one submodule to a branch of its own on that submodule's remote; or how the step ends, nothing of the main repository pushed.</summary>
    private async Task<(FlowStepResult? Ended, JsonObject? Pushed)> SubmoduleAsync(FlowStepRun run, HarnessContext context, string main, string of, FlowCommitEntry made, FlowFoldLedgerFile folds, CancellationToken cancellationToken)
    {
        var path = made.Repository!;
        var directory = Path.Combine(main, path);
        var untouched = $" Nothing of the main repository was pushed, which records what the run committed in submodule '{path}'.";

        if (await SubmoduleBranches.NotApprovedAsync(run, git, main, path, platform, sshHosts, cancellationToken).ConfigureAwait(false) is { } unapproved)
        {
            return (Refused($"{unapproved}.{untouched}"), null);
        }

        var checkout = await SubmoduleBranches.CheckoutAsync(git, directory, platform, cancellationToken).ConfigureAwait(false);

        if (checkout.Remote is not { } remote)
        {
            return (Refused($"'{run.Spelling}' pushes what the run committed in submodule '{path}' first, and {(checkout.HasRemote ? "none of its remotes is origin, or the only one" : FlowCheckout.NoneShown)}: add it, then resume.{untouched}"), null);
        }

        try
        {
            var commits = folds.NewestCommits(repository: path).Select(commit => commit.Sha!).ToHashSet(StringComparer.Ordinal);

            if (await SubmoduleBranches.OnRemoteAsync(publisher, directory, remote, of, commits, cancellationToken).ConfigureAwait(false) is not (var branch, var target, var at))
            {
                return (Refused($"'{run.Spelling}' pushes nothing of submodule '{path}': {SubmoduleBranches.NoDefault(remote)}, then resume.{untouched}"), null);
            }

            if (await SubmoduleBranches.MergedAsync(git, directory, remote, made.Sha!, target, at, cancellationToken).ConfigureAwait(false))
            {
                return (null, new JsonObject { ["path"] = path, ["pushed"] = false, ["remote"] = remote, ["branch"] = target, ["sha"] = made.Sha });
            }

            var (ended, pushed, _) = await PushedAsync(run, context, directory, remote, made.Sha!, branch, untouched, started: null, cancellationToken).ConfigureAwait(false);

            return (ended, ended is null ? new JsonObject { ["path"] = path, ["pushed"] = pushed, ["remote"] = remote, ["branch"] = branch, ["sha"] = made.Sha } : null);
        }
        catch (HarnessException refusal) when (KnownCauses.Answerable(refusal))
        {
            return (FlowStepResult.Refused(refusal, $"'{run.Spelling}' in submodule '{path}': {ReportText.Sentence(refusal.Message)}{untouched}"), null);
        }
    }

    /// <summary>One push, with the repository's hooks inside the isolation: how the step ends where it did not go through, else whether the remote's branch moved, and the isolation it ran under.</summary>
    private async Task<(FlowStepResult? Ended, bool Pushed, JsonNode? Isolation)> PushedAsync(
        FlowStepRun run,
        HarnessContext context,
        string tree,
        string remote,
        string commit,
        string branch,
        string untouched,
        Action? started,
        CancellationToken cancellationToken)
    {
        // The push runs the repository's hooks, the agents' work among what they read: inside the isolation, decided before
        // anything is pushed - the user's SSH agent reached where the push goes over ssh.
        var overSsh = await GitSsh.PushesOverSshAsync(git, tree, remote, platform, cancellationToken).ConfigureAwait(false);
        using var hooks = await isolation.ForExecutionAsync(context.Config, ExecutionGrounds.OfHooks(context.Config, context.Layout.MainCheckoutRoot, tree, overSsh, pushesTo: remote), context.Layout.MainCheckoutRoot, cancellationToken)
            .ConfigureAwait(false);

        if (hooks.Refusal($"'{run.Spelling}'") is { } refused)
        {
            return (FlowStepResult.Ended(passed: false, HarnessExit.ToolMissing, $"{refused}. Nothing was pushed."), false, null);
        }

        bool pushed;
        var begun = false;

        try
        {
            pushed = await publisher.PushAsync(tree, remote, commit, branch, WorkflowStepTypes.CommandLimitOf(run.Step), hooks.ForProcess, cancellationToken, Begins, hooks.GitAlone).ConfigureAwait(false);
        }
        catch (HarnessException refusal) when (KnownCauses.Answerable(refusal) && hooks.BesideTheHooksWords.Length > 0 && (begun || refusal is { GitFailed: false, NotAnswered: false }))
        {
            // git's words for a hook that failed do not say what the tool knew kept it from running - no hook, where git did
            // not answer before the push ran.
            return (FlowStepResult.Refused(refusal, ReportText.Sentence(refusal.Message) + hooks.BesideTheHooksWords + untouched, new JsonObject { ["isolation"] = hooks.Record.ToOutput() }), false, null);
        }

        // What the hooks left in the tree's git directory that no git may go on over ends the step.
        if (await hooks.AfterwardAsync(CancellationToken.None).ConfigureAwait(false) is { } made)
        {
            var done = pushed ? $"pushed {commit} to" : $"found {commit} already on";

            return (FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, $"'{run.Spelling}' {done} {remote}'s '{branch}', and {made}.{untouched}", new JsonObject { ["isolation"] = hooks.Record.ToOutput() }), false, null);
        }

        return (null, pushed, hooks.Record.ToOutput());

        void Begins()
        {
            begun = true;
            started?.Invoke();
        }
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
/// <param name="store">Reads the run's ledger of its commits.</param>
/// <param name="git">Reads the main checkout: its branch, its remotes and the address of the one used.</param>
/// <param name="publisher">Finds and opens the pull request.</param>
/// <param name="fileSystem">Writes the body the forge's tool reads.</param>
/// <param name="sshHosts">Says which host an address over ssh reaches.</param>
public sealed class PullRequestStepRunner(
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    OrchestrationStore store,
    IGitClient git,
    IGitPublisher publisher,
    IFileSystem fileSystem,
    SshHostNames sshHosts) : IFlowStepTypeRunner
{
    /// <summary>The characters GitHub takes in a pull request's text: it refuses a longer one whole.</summary>
    internal const int BodyLimit = 65536;

    /// <summary>The characters GitHub takes in a pull request's title: it refuses a longer one.</summary>
    internal const int TitleLimit = 256;

    /// <summary>What stands where a step's text was cut for what a pull request takes.</summary>
    private const string Cut = "\n\nThe rest of this text was left out, for a pull request takes no longer one: the run's own records hold it.";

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

        // A title is one line, and no longer than a forge takes: one that is says itself whole in the text.
        var whole = string.Join(' ', title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        title = Within(whole, TitleLimit - 1) is var fits && fits.Length == whole.Length ? whole : $"{fits}…";

        if (title != whole)
        {
            body = $"{whole}\n\n{body}";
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

        var where = new GitPullRequestTarget(await RepositoryAsync(forge, tree, cancellationToken).ConfigureAwait(false), target, head);
        var limit = WorkflowStepTypes.CommandLimitOf(run.Step);

        // The forge's tool starts in the step's own directory, the tool's state, which no work writes: never the main checkout.
        var file = layout.InstancePullRequestBodyFile(fileSystem, run.Instance);
        var own = Path.GetDirectoryName(file)!;
        fileSystem.CreateDirectory(own);

        // Each submodule's first, the innermost before the one around it, so the main one names every one of them by its address;
        // one found open is taken as it is, so a call asked again opens no second.
        var (refused, parts) = await SubmodulesAsync(run, layout, tree, title, own, cancellationToken).ConfigureAwait(false);

        if (refused is not null)
        {
            return refused;
        }

        if (await publisher.FindPullRequestAsync(own, where, limit, cancellationToken).ConfigureAwait(false) is { } open)
        {
            return Answered(open, created: false, parts);
        }

        var told = parts.Count == 0 ? string.Empty : $"\n\n{Told(parts)}";

        // What the run did not run is said where the work is judged, whatever text the step was given: how many always, and which in the room that text leaves. The
        // step's own text is cut where it takes more than the rest leaves it.
        string? Unrun(int room) => store.ReadFlow(layout) is { } flow ? FlowReports.NotRunInPullRequest(flow, room) : null;

        var least = Unrun(0) is { } counted ? counted.Length + 2 : 0;
        body = Cropped(body, BodyLimit - told.Length - least);

        if (Unrun(BodyLimit - body.TrimEnd().Length - 2 - told.Length) is { } unrun)
        {
            body = $"{body.TrimEnd()}\n\n{unrun}";
        }

        fileSystem.WriteAllTextAtomic(file, parts.Count == 0 ? body : $"{body.TrimEnd()}{told}", cancellationToken);

        return Answered(await publisher.OpenPullRequestAsync(own, where, title, file, run.Step.Draft == true, limit, cancellationToken, run.Write.Begins).ConfigureAwait(false), created: true, parts);
    }

    /// <summary>
    /// <paramref name="text"/> in no more than <paramref name="room"/> characters: itself, or its lines up to there with what says that the rest was left out (<see cref="Cut"/>),
    /// a block of code it was cut in closed, so what follows it is read as text.
    /// </summary>
    internal static string Cropped(string text, int room)
    {
        if (text.Length <= room)
        {
            return text;
        }

        // A fence is closed by as many marks as opened it, on a line of its own.
        string? Open(string cut)
        {
            string? open = null;

            foreach (var line in cut.Split('\n').Select(line => line.Trim()))
            {
                var mark = line.Length > 0 && line[0] is '`' or '~' ? line[0] : '\0';
                var marks = mark == '\0' ? string.Empty : new string(mark, line.TakeWhile(each => each == mark).Count());

                open = marks.Length < 3 ? open
                    : open is null ? marks
                    : mark == open[0] && marks.Length >= open.Length && marks.Length == line.Length ? null
                    : open;
            }

            return open;
        }

        var kept = Within(text, Math.Max(room - Cut.Length, 0), '\n');

        while (Open(kept) is { } fence)
        {
            if (kept.Length + fence.Length + 1 + Cut.Length <= room)
            {
                return $"{kept}\n{fence}{Cut}";
            }

            kept = Within(kept, kept.Length - fence.Length - 1, '\n');
        }

        return $"{kept}{Cut}";
    }

    /// <summary><paramref name="text"/> up to the last <paramref name="between"/> that leaves it no longer than <paramref name="most"/>, or, where it holds none there, up to there, no character of two halves parted.</summary>
    private static string Within(string text, int most, char between = ' ')
    {
        if (text.Length <= most)
        {
            return text;
        }

        var at = most <= 0 ? -1 : text.LastIndexOf(between, most);

        return at > 0 ? text[..at].TrimEnd() : text[..(most > 0 && char.IsHighSurrogate(text[most - 1]) ? most - 1 : Math.Max(most, 0))];
    }

    /// <summary>What the run published of one submodule: its branch there, and its pull request where its remote is on a forge.</summary>
    private sealed record Part(string Path, string Branch, string? Repository, GitPullRequest? Request, bool Created);

    /// <summary>The repository on the forge, as its tool takes it (<see cref="SshHostNames.DialedAsync"/>).</summary>
    private async Task<string> RepositoryAsync(GitForgeAddress address, string checkout, CancellationToken cancellationToken)
        => (await sshHosts.DialedAsync(address, checkout, cancellationToken).ConfigureAwait(false)).Repository;

    /// <summary>
    /// The pull request of each submodule the run committed in, found open or opened, against the branch its remote names its default; one whose remote is on no
    /// forge has its branch alone. Or how the step ends, the main repository's not opened.
    /// </summary>
    private async Task<(FlowStepResult? Refused, IReadOnlyList<Part> Parts)> SubmodulesAsync(
        FlowStepRun run,
        OrchestratorLayout layout,
        string main,
        string title,
        string own,
        CancellationToken cancellationToken)
    {
        var folds = store.ReadFolds(layout);
        var parts = new List<Part>();

        foreach (var made in folds?.NewestInSubmodules ?? [])
        {
            var path = made.Repository!;
            var directory = Path.Combine(main, path);
            var checkout = await SubmoduleBranches.CheckoutAsync(git, directory, platform, cancellationToken).ConfigureAwait(false);
            var unopened = "The main repository's was not opened.";

            if (await SubmoduleBranches.NotApprovedAsync(run, git, main, path, platform, sshHosts, cancellationToken).ConfigureAwait(false) is { } unapproved)
            {
                return (Refused($"{unapproved}. {unopened}"), []);
            }

            if (checkout.Remote is not { } remote)
            {
                return (Refused($"'{run.Spelling}' opens a pull request of what the run committed in submodule '{path}', and it has no remote that is origin, or the only one. {unopened}"), []);
            }

            var commits = folds!.NewestCommits(repository: path).Select(commit => commit.Sha!).ToHashSet(StringComparer.Ordinal);

            if (await SubmoduleBranches.OnRemoteAsync(publisher, directory, remote, layout.Name, commits, cancellationToken).ConfigureAwait(false) is not (var branch, var target, var at))
            {
                return (Refused($"'{run.Spelling}' opens no pull request of submodule '{path}': {SubmoduleBranches.NoDefault(remote)}, then resume. {unopened}"), []);
            }

            // Merged already: nothing of it waits for a person.
            if (await SubmoduleBranches.MergedAsync(git, directory, remote, made.Sha!, target, at, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            if (checkout.Forge is not { } forge)
            {
                parts.Add(new(path, branch, null, null, Created: false));
                continue;
            }

            var where = new GitPullRequestTarget(await RepositoryAsync(forge, directory, cancellationToken).ConfigureAwait(false), target, branch);
            var limit = WorkflowStepTypes.CommandLimitOf(run.Step);
            var request = await publisher.FindPullRequestAsync(own, where, limit, cancellationToken).ConfigureAwait(false);
            var created = request is null;

            if (request is null)
            {
                var file = Path.Combine(own, $"submodule-{parts.Count + 1}-{Path.GetFileName(layout.InstancePullRequestBodyFile(fileSystem, run.Instance))}");
                fileSystem.WriteAllTextAtomic(
                    file,
                    "This is a part of a change in a repository that holds this one as a submodule.\n\n"
                        + "Merge it before the rest of that change, which records the commit this branch ends at.\n",
                    cancellationToken);
                request = await publisher.OpenPullRequestAsync(own, where, title, file, run.Step.Draft == true, limit, cancellationToken).ConfigureAwait(false);
            }

            parts.Add(new(path, branch, where.Repository, request, created));
        }

        return (null, parts);
    }

    /// <summary>What the main repository's pull request says of its submodules': which to merge first, and what to run where one was merged as another commit.</summary>
    private static string Told(IReadOnlyList<Part> parts)
        => "## Submodules\n\nThis change has a part in "
            + $"{(parts.Count == 1 ? "a submodule. Merge it" : $"{parts.Count} submodules. Merge them")} before this pull request{(parts.Count == 1 ? string.Empty : ", in this order")}:\n\n"
            + string.Concat(parts.Select((part, at) => $"{at + 1}. {ReportText.AsCode(part.Path)}: {(part.Request is { } request ? request.Url : $"the branch {ReportText.AsCode(part.Branch)} on its remote, which has no pull requests")}\n"))
            + "\nThis branch records the commit each of those branches ends at. A merge commit keeps it; a squash or a rebase puts another in its place, so after one run "
            + $"`{ToolPackage.Command} {SubmoduleBranches.FollowCommand}` in a checkout of this branch before you merge this pull request: it records the commit that was merged, and pushes this branch.\n";

    private static FlowStepResult Refused(string why) => FlowStepResult.Ended(passed: false, HarnessExit.Refused, why);

    private static FlowStepResult Answered(GitPullRequest request, bool created, IReadOnlyList<Part> parts)
    {
        var output = new JsonObject { ["number"] = request.Number, ["url"] = request.Url, ["created"] = created };

        if (parts.Count > 0)
        {
            output["submodules"] = new JsonArray([.. parts.Select(part => (JsonNode)new JsonObject
            {
                ["path"] = part.Path,
                ["branch"] = part.Branch,
                ["repository"] = part.Repository,
                ["number"] = part.Request?.Number,
                ["url"] = part.Request?.Url,
                ["created"] = part.Created,
            })]);
        }

        return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: output);
    }
}
