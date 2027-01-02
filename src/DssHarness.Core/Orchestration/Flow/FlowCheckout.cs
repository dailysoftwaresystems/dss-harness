using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What the main checkout is as a run looks at it - the one probe a run's start and its <c>orient</c> step read alike: the
/// branch it is on and the commit, a merge under way, what is staged and what is changed, and the remote the run's
/// branch goes to with the branch that remote names its default.
/// </summary>
/// <param name="Branch">The branch HEAD is on; null where HEAD is detached.</param>
/// <param name="Head">The commit HEAD names; null where it names none yet.</param>
/// <param name="MergeInProgress">Whether a merge is under way in the checkout.</param>
/// <param name="Staged">The paths whose changes are staged, as git names them.</param>
/// <param name="Dirty">Every path the checkout changes - staged, not staged or untracked - as git names them, each once, in order.</param>
/// <param name="Remotes">The repository's remotes, as git lists them.</param>
/// <param name="Remote">
/// The remote the run's branch goes to: the one the flow's <c>push</c> steps name - one, which the definition's check holds
/// every push step that names a remote to - else the remote the branch tracks, else <c>origin</c>
/// (<see cref="GitRemotes.ConventionalRemote"/>), else the only one there is; null where none is found.
/// </param>
/// <param name="RemoteDefault">The branch <paramref name="Remote"/> names its default, without the remote's name; null where it names none here.</param>
/// <param name="Forge">
/// The repository on a forge the address of <paramref name="Remote"/> names (<see cref="GitRemotes.ForgeAddress"/>); null
/// where no remote is that one, or its address names none - a path on this machine, a <c>file://</c> address, a path on
/// an ssh server - which no pull request is opened on and no CI is read from.
/// </param>
public sealed record FlowCheckout(
    string? Branch,
    string? Head,
    bool MergeInProgress,
    IReadOnlyList<string> Staged,
    IReadOnlyList<string> Dirty,
    IReadOnlyList<string> Remotes,
    string? Remote,
    string? RemoteDefault,
    GitForgeAddress? Forge = null)
{
    /// <summary>Whether the repository has a remote at all.</summary>
    public bool HasRemote => Remotes.Count > 0;

    /// <summary>
    /// Whether the remote the run's branch goes to names a repository on a forge (<see cref="Forge"/>): where a pull
    /// request is opened and CI is read, through the forge's tool. A remote that is a repository on this machine or a
    /// path on an ssh server is pushed to, and has neither.
    /// </summary>
    public bool OnForge => Forge is not null;

    /// <summary>
    /// Why the remote the run's branch goes to has no pull requests, ending a sentence: no remote is that one
    /// (<see cref="NoRemote"/>), or its address names no repository on a forge; null where it names one.
    /// </summary>
    public string? NotOnForge
        => OnForge
            ? null
            : Remote is null || NotARemote(Remote) is not null
                ? NoRemote
                : $"remote '{Remote}' names no repository on a forge - its address is a path on this machine, a file:// address or a path on an ssh server, which takes a push and has no pull requests";

    /// <summary>
    /// Why no remote is the one the run's branch goes to, ending a sentence: the repository has none, or none is that
    /// one - what was looked for said.
    /// </summary>
    public string NoRemote => HasRemote ? $"none is that one {Sought}" : "the repository has no remote";

    /// <summary>
    /// What is said of a submodule's checkout git shows a run no remote of (<see cref="HasRemote"/>), after <c>and</c> or a colon: it may have one whose address is a path on this
    /// machine, which a run's git leaves out where work writes that repository (<see cref="GitTransport.Refused"/>), and a person who sees it listed is told why.
    /// </summary>
    internal const string NoneShown = "it has no remote a run uses: one whose address is a path on this machine is left out, for git would run there with that repository's configuration and hooks - give it an https or ssh address";

    /// <summary>What was looked for where no remote is the one the run's branch goes to, as a parenthesis.</summary>
    private static string Sought => $"(the push step names none, the branch tracks none, and none is {GitRemotes.ConventionalRemote})";

    /// <summary>
    /// Why <paramref name="remote"/> cannot be pushed to or opened on, ending a sentence - it is not a remote of this
    /// repository, those it has named; null where it is one. A push step may name one the repository does not have.
    /// </summary>
    /// <param name="remote">The remote, by name.</param>
    public string? NotARemote(string remote)
        => Remotes.Contains(remote, StringComparer.Ordinal)
            ? null
            : $"'{remote}', which is not a remote of this repository ({(HasRemote ? Names.Line(Remotes, "git remote") : "it has none")})";

    /// <summary>
    /// The branch the run's pull request is opened against (<c>orient.baseBranch</c>): the flow's <c>pull-request</c>
    /// step's base where it names one, else the remote's default branch, and null where there is neither.
    /// </summary>
    /// <param name="pullRequestBase">The pull-request step's base, filled (<see cref="FlowTemplate.PullRequestBase"/>); null where none is named.</param>
    public string? BaseBranch(string? pullRequestBase) => pullRequestBase ?? RemoteDefault;

    /// <summary>The list of <c>named</c>, in a run's command's <c>--json</c> document, that holds every path a start is refused over as staged.</summary>
    public const string StagedList = "staged";

    /// <summary>
    /// Why a run cannot start from this checkout, worded once for the run's start: HEAD detached, the branch its pull
    /// request is opened against (<see cref="BaseBranch"/>) checked out, a merge under way, changes staged - the staged
    /// paths named as the line has room for them, and the whole list in <see cref="StartNamed"/>. Null where it can.
    /// </summary>
    /// <param name="pullRequestBase">The pull-request step's base, filled (<see cref="FlowTemplate.PullRequestBase"/>); null where none is named.</param>
    public string? StartRefusal(string? pullRequestBase) => Start(pullRequestBase)?.Said;

    /// <summary>
    /// The lists <see cref="StartRefusal"/> names part of, each whole by its name in the document's <c>named</c>: every
    /// staged path (<see cref="StagedList"/>) where the start is refused over them, and none where it is refused over
    /// anything else or not refused.
    /// </summary>
    /// <param name="pullRequestBase">The pull-request step's base, filled (<see cref="FlowTemplate.PullRequestBase"/>); null where none is named.</param>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> StartNamed(string? pullRequestBase)
        => Start(pullRequestBase) is { OverStaged: true }
            ? new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { [StagedList] = Staged }
            : new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>
    /// The one reading of why a run cannot start from this checkout, in the order its refusals are weighed, with whether
    /// it is the staged paths' - which <see cref="StartRefusal"/> and <see cref="StartNamed"/> both read, so the line and
    /// the lists it names cannot part. Null where it can start.
    /// </summary>
    /// <param name="pullRequestBase">The pull-request step's base, filled; null where none is named.</param>
    private (string Said, bool OverStaged)? Start(string? pullRequestBase)
        => Starts(pullRequestBase).Select(why => ((string Said, bool OverStaged)?)why).FirstOrDefault();

    /// <summary>
    /// Everything that keeps a run from starting from this checkout, each as <see cref="StartRefusal"/> would say it alone, in
    /// the order its refusals are weighed: what a look before the start names all at once (<see cref="RunReadiness"/>).
    /// </summary>
    /// <param name="pullRequestBase">The pull-request step's base, filled; null where none is named.</param>
    public IReadOnlyList<string> StartRefusals(string? pullRequestBase) => [.. Starts(pullRequestBase).Select(why => why.Said)];

    /// <summary>Each reason a run cannot start from this checkout, in the order they are weighed.</summary>
    private IEnumerable<(string Said, bool OverStaged)> Starts(string? pullRequestBase)
    {
        if (Branch is null)
        {
            yield return ("the main checkout's HEAD is detached, and a run commits its work on a branch: check out a branch of its own for it", false);
        }
        else if (BaseBranch(pullRequestBase) is { } baseBranch && string.Equals(Branch, baseBranch, StringComparison.Ordinal))
        {
            yield return ($"the main checkout is on '{Branch}', the branch the run's pull request is opened against, and a run commits its work on a branch of its own: create one for it and check it out", false);
        }

        if (MergeInProgress)
        {
            yield return ("a merge is under way in the main checkout, and a run folds its work into the tree the merge is writing: finish the merge, or abort it", false);
        }

        if (Staged.Count > 0)
        {
            yield return ($"the main checkout has staged changes ({ReportText.Counted(Staged.Count, "path")}: {Names.Line(Staged, FlowRunResult.WholeIn(StagedList))}), and a run's commit stages what it folded alone: commit them, or unstage them", true);
        }
    }

    /// <summary>
    /// What a run's start says where the branch its pull request is opened against (<see cref="BaseBranch"/>) cannot be
    /// told although the repository has a remote - no pull-request step names a base, and the remote the run's branch
    /// goes to names no default branch here, or no remote is that one: the checkout's branch was held to none of it, and
    /// a run never starts so unsaid. Null where the base is told, where HEAD is detached, which refuses the start, and
    /// where the repository has no remote, which no pull request is opened on.
    /// </summary>
    /// <param name="pullRequestBase">The pull-request step's base, filled (<see cref="FlowTemplate.PullRequestBase"/>); null where none is named.</param>
    public string? BaseUnknown(string? pullRequestBase)
        => BaseBranch(pullRequestBase) is not null || Branch is null || !HasRemote
            ? null
            : "the branch the run's pull request is opened against cannot be told here - no pull-request step names a base, and "
                + (Remote is null
                    ? $"no remote is the one the run's branch goes to {Sought}"
                    : NotARemote(Remote) is { } unknown
                        ? $"the push step names remote {unknown}"
                        : $"remote '{Remote}' names no default branch here")
                + $" - so the main checkout's branch '{Branch}' was held to none: name the base on the pull-request step"
                + (Remote is null ? ", or the remote on the push step"
                    : NotARemote(Remote) is not null ? ", or one of the repository's remotes on the push step"
                    : $", or read the remote's own with git remote set-head {Remote} --auto");

    /// <summary>Reads the checkout at <paramref name="root"/>, its remote chosen as <paramref name="definition"/>'s push step names it.</summary>
    /// <param name="gitClient">Git.</param>
    /// <param name="root">The main checkout's root.</param>
    /// <param name="definition">The workflow the run runs, whose <c>push</c> step may name the remote.</param>
    /// <param name="platform">The system git runs on, which says how it reads the remote's address (<see cref="GitRemotes.ForgeAddress"/>).</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">Git could not answer (<see cref="GitFailure.Exit"/>).</exception>
    public static Task<FlowCheckout> ReadAsync(IGitClient gitClient, string root, WorkflowDefinition definition, IHostPlatform platform, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);

        return ReadAsync(gitClient, root, PushRemoteOf(definition), platform, cancellationToken);
    }

    /// <summary>Reads the checkout at <paramref name="root"/>, its remote <paramref name="named"/> where one is named.</summary>
    internal static async Task<FlowCheckout> ReadAsync(IGitClient gitClient, string root, string? named, IHostPlatform platform, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gitClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        var (branch, merging) = await gitClient.GetBranchAndMergeHeadsAsync(root, cancellationToken).ConfigureAwait(false);
        var (status, head) = await gitClient.ReadStatusAtHeadAsync(root, cancellationToken).ConfigureAwait(false);
        var (remotes, tracks) = await gitClient.RemotesAsync(root, cancellationToken).ConfigureAwait(false);

        var tracked = branch is null ? null : tracks.GetValueOrDefault(branch);
        // A branch may track a branch of this repository itself ('.'), which is no remote a pull request is opened on.
        var remote = named
            ?? (tracked is not null && remotes.Contains(tracked, StringComparer.Ordinal) ? tracked : null)
            ?? (remotes.Contains(GitRemotes.ConventionalRemote, StringComparer.Ordinal) ? GitRemotes.ConventionalRemote : remotes.Count == 1 ? remotes[0] : null);

        string? remoteDefault = null;
        GitForgeAddress? forge = null;

        if (remote is not null && remotes.Contains(remote, StringComparer.Ordinal))
        {
            if ((await gitClient.DefaultBranchAsync(root, remote, cancellationToken).ConfigureAwait(false)).Reference is { } reference)
            {
                remoteDefault = reference.StartsWith(remote + "/", StringComparison.Ordinal) ? reference[(remote.Length + 1)..] : reference;
            }

            forge = GitRemotes.ForgeAddress(await gitClient.UrlAsync(root, remote, cancellationToken).ConfigureAwait(false), platform);
        }

        return new FlowCheckout(
            branch,
            head,
            merging.Count > 0,
            [.. status.Where(entry => entry.IsStaged).Select(entry => entry.Path.Text).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            [.. status.SelectMany(entry => entry.Paths).Select(path => path.Text).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            remotes,
            remote,
            remoteDefault,
            forge);
    }

    /// <summary>
    /// The remote the first <c>push</c> step of <paramref name="definition"/> that names one names, in walk order; null where
    /// none does: found among the steps of that type (<see cref="FlowScope.Tree.OfType"/>), so a step's start reads it from
    /// the push steps alone, never by a walk of the definition.
    /// </summary>
    /// <param name="definition">The workflow the run runs.</param>
    internal static string? PushRemoteOf(WorkflowDefinition definition)
        => FlowScope.Of(definition).OfType("push").Select(placed => placed.Step.Remote).FirstOrDefault(remote => remote is not null);
}
