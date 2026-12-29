using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.Ci;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Git;

/// <summary>
/// What a run's steps publish with, each over one command of a closed list
/// (<see cref="PublisherCommands"/>): a commit's staging, by explicit path in chunks and never <c>git add -A</c>; its one
/// <c>git commit</c>; the unstaging of what it staged and did not commit; a push of one commit to one branch, never
/// forced; and the pull request of a branch, found where it is open and opened where it is not. Each path is read
/// literally, each command is ended where it has not finished in time - its step's limit where the step says one, else
/// its own - and nothing here merges, rewrites history or runs a workflow. Nor does any git of it go into a submodule, where git
/// would run what the submodule's own configuration names, which work over that submodule writes:
/// one is staged, and taken out, by its entry in the index alone, and no commit is asked with nothing staged, which git looks there for before it says so.
/// </summary>
public interface IGitPublisher
{
    /// <summary>
    /// Stages each of <paramref name="present"/> as the work tree at <paramref name="tree"/> holds it, and the removal of
    /// each of <paramref name="deleted"/> - one the index does not hold is left as it is - and nothing else.
    /// </summary>
    /// <param name="tree">The work tree's root.</param>
    /// <param name="present">Paths whose files the work tree holds, relative to its root with forward separators.</param>
    /// <param name="deleted">Paths whose files it no longer holds.</param>
    /// <param name="limit">How long each command may take: the step's limit; null for each command's own.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">git would not stage them (<see cref="HarnessExit.CommandFailed"/>), or did not finish in time (<see cref="HarnessExit.Incomplete"/>).</exception>
    Task StageAsync(string tree, IReadOnlyList<string> present, IReadOnlyList<string> deleted, TimeSpan? limit, CancellationToken cancellationToken);

    /// <summary>
    /// Commits what the index at <paramref name="tree"/> holds, with the message <paramref name="messageFile"/> holds -
    /// blank lines at its ends and trailing blanks dropped and a run of blank lines made one, nothing else - and a sign-off
    /// where <paramref name="signOff"/> says; the repository's commit hooks run inside it, and it runs inside
    /// <paramref name="isolation"/> where one is given.
    /// </summary>
    /// <param name="tree">The work tree's root.</param>
    /// <param name="messageFile">The file that holds the message.</param>
    /// <param name="signOff">Whether to add a sign-off (<c>-s</c>).</param>
    /// <param name="limit">How long the commit may take: the step's limit; null for its own.</param>
    /// <param name="isolation">The operating system's isolation the commit and its hooks run inside; null for none.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <param name="hooksOff">Whether git runs none of the repository's hooks, as every other command of the list: where none stands for it, and none made since may run.</param>
    /// <returns>The id of the commit made.</returns>
    /// <exception cref="HarnessException">
    /// git would not commit - a hook among the reasons - (<see cref="HarnessExit.CommandFailed"/>), or did not finish in
    /// time (<see cref="HarnessExit.Incomplete"/>), its index as it left it.
    /// </exception>
    Task<string> CommitAsync(string tree, string messageFile, bool signOff, TimeSpan? limit, ProcessIsolation? isolation, CancellationToken cancellationToken, bool hooksOff = false);

    /// <summary>
    /// Puts the index at <paramref name="tree"/> back at each of <paramref name="paths"/> as HEAD holds it - where the
    /// branch has no commit yet, takes it out of the index, as <c>git reset</c> does there too - and leaves the work tree
    /// as it is.
    /// </summary>
    /// <param name="tree">The work tree's root.</param>
    /// <param name="paths">The paths, relative to its root with forward separators.</param>
    /// <param name="limit">How long each command may take: the step's limit; null for each command's own.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">git would not unstage them (<see cref="HarnessExit.CommandFailed"/>), or did not finish in time (<see cref="HarnessExit.Incomplete"/>).</exception>
    Task UnstageAsync(string tree, IReadOnlyList<string> paths, TimeSpan? limit, CancellationToken cancellationToken);

    /// <summary>
    /// Puts HEAD at <paramref name="tree"/> on <paramref name="branch"/>, made at the commit HEAD names where <paramref name="made"/> says there is none yet: the
    /// index and the work tree are left as they are, and so is every other branch, the one HEAD was on among them. Its caller asked that the branch names HEAD's commit.
    /// </summary>
    /// <param name="tree">The work tree's root.</param>
    /// <param name="branch">The branch, by its short name.</param>
    /// <param name="made">Whether the branch is made.</param>
    /// <param name="limit">How long each command may take: the step's limit; null for each command's own.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">git would not (<see cref="HarnessExit.CommandFailed"/>), or did not finish in time (<see cref="HarnessExit.Incomplete"/>).</exception>
    Task OnBranchAsync(string tree, string branch, bool made, TimeSpan? limit, CancellationToken cancellationToken);

    /// <summary>
    /// Pushes <paramref name="commit"/> to <paramref name="remote"/>'s <paramref name="branch"/>, as a fast-forward and
    /// never forced: a branch the remote moved since is refused there, and the push with it. The repository's push hooks
    /// run inside it, and it runs inside <paramref name="isolation"/> where one is given - handed, for a remote reached over
    /// http or https, the credential git's helpers give for its address, asked outside it (<see cref="GitCredentialValues"/>).
    /// </summary>
    /// <param name="tree">The work tree's root.</param>
    /// <param name="remote">The remote, by name.</param>
    /// <param name="commit">The commit pushed.</param>
    /// <param name="branch">The branch it is pushed to, on the remote, by its short name.</param>
    /// <param name="limit">How long the push may take: the step's limit; null for its own.</param>
    /// <param name="isolation">The operating system's isolation the push and its hooks run inside; null for none.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <param name="started">Called once the push itself runs - from then on whether it reached the remote is the push's to say; null for none.</param>
    /// <param name="hooksOff">Whether git runs none of the repository's hooks, as every other command of the list: where none stands for it, and none made since may run.</param>
    /// <returns>Whether the remote's branch moved; false where it named the commit already.</returns>
    /// <exception cref="HarnessException">
    /// The remote refused it, or git could not reach it (<see cref="HarnessExit.CommandFailed"/>), or it did not finish in
    /// time (<see cref="HarnessExit.Incomplete"/>).
    /// </exception>
    Task<bool> PushAsync(string tree, string remote, string commit, string branch, TimeSpan? limit, ProcessIsolation? isolation, CancellationToken cancellationToken, Action? started = null, bool hooksOff = false);

    /// <summary>Every branch <paramref name="remote"/> has, by its short name, with the commit it names, and which of them it says is its default, as the remote answers now.</summary>
    /// <param name="tree">The work tree's root.</param>
    /// <param name="remote">The remote, by name.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">git could not ask it (<see cref="HarnessExit.CommandFailed"/>), or did not finish in time (<see cref="HarnessExit.Incomplete"/>).</exception>
    Task<GitRemoteHeads> HeadsAsync(string tree, string remote, CancellationToken cancellationToken);

    /// <summary>
    /// Asks <paramref name="remote"/> whether this user may push <paramref name="commit"/> to <paramref name="branch"/> there, pushing nothing and running
    /// no hook: the connection, the sign-in and the right to write are what it answers, never a rule the remote has for a branch, which only a push meets.
    /// </summary>
    /// <param name="tree">The work tree's root.</param>
    /// <param name="remote">The remote, by name.</param>
    /// <param name="commit">The commit that would be pushed.</param>
    /// <param name="branch">The branch it would be pushed to, by its short name.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <returns>Why it would not be taken, as git says it; null where it would.</returns>
    /// <exception cref="HarnessException">It did not finish in time (<see cref="HarnessExit.Incomplete"/>).</exception>
    Task<string?> PushRefusedAsync(string tree, string remote, string commit, string branch, CancellationToken cancellationToken);

    /// <summary>
    /// The pull request open from <paramref name="target"/>'s head to its base, of the target's own repository; null where
    /// none is - one open from a fork's branch of the same name is none.
    /// </summary>
    /// <param name="directory">
    /// A directory of the tool's own the forge's tool is started in, which no work writes: never the work tree, so no git
    /// of its reads a repository there (<see cref="GhProcess.RunApartAsync"/>).
    /// </param>
    /// <param name="target">Where the pull request is.</param>
    /// <param name="limit">How long the read may take: the step's limit; null for its own.</param>
    /// <param name="cancellationToken">Stops the call.</param>
    /// <exception cref="HarnessException">The forge could not be read (<see cref="GhProcess.RunAsync"/>'s codes).</exception>
    Task<GitPullRequest?> FindPullRequestAsync(string directory, GitPullRequestTarget target, TimeSpan? limit, CancellationToken cancellationToken);

    /// <summary>
    /// The pull request of <paramref name="repository"/>'s own that <paramref name="commit"/> is in, whatever became of it - the one whose branch ends at it before
    /// any other; null where the forge finds none. One that only speaks of the commit, in its text or a comment, is none: the forge's search answers those too.
    /// </summary>
    /// <param name="directory">A directory of the tool's own the forge's tool is started in, as <see cref="FindPullRequestAsync"/>'s.</param>
    /// <param name="repository">The repository on the forge, as <c>host/owner/name</c>.</param>
    /// <param name="commit">The commit, by its whole id.</param>
    /// <param name="cancellationToken">Stops the call.</param>
    /// <exception cref="HarnessException">The forge could not be read (<see cref="GhProcess.RunAsync"/>'s codes).</exception>
    Task<GitCommitsPullRequest?> PullRequestOfAsync(string directory, string repository, string commit, CancellationToken cancellationToken);

    /// <summary>Opens a pull request from <paramref name="target"/>'s head to its base.</summary>
    /// <param name="directory">
    /// A directory of the tool's own the forge's tool is started in, which no work writes: never the work tree, so no git
    /// of its reads a repository there (<see cref="GhProcess.RunApartAsync"/>).
    /// </param>
    /// <param name="target">Where the pull request is.</param>
    /// <param name="title">Its title.</param>
    /// <param name="bodyFile">The file that holds its body.</param>
    /// <param name="draft">Whether it is opened as a draft.</param>
    /// <param name="limit">How long the call may take: the step's limit; null for its own.</param>
    /// <param name="cancellationToken">Stops the call.</param>
    /// <param name="started">Called once the call that opens it runs; null for none.</param>
    /// <returns>The pull request opened.</returns>
    /// <exception cref="HarnessException">The forge would not open it (<see cref="GhProcess.RunAsync"/>'s codes), or named no address of it (<see cref="HarnessExit.CommandFailed"/>).</exception>
    Task<GitPullRequest> OpenPullRequestAsync(string directory, GitPullRequestTarget target, string title, string bodyFile, bool draft, TimeSpan? limit, CancellationToken cancellationToken, Action? started = null);
}

/// <summary>Where a pull request is: the repository on the forge, and the branches it goes from and to.</summary>
/// <param name="Repository">
/// The repository on the forge, as <c>host/owner/name</c> (<see cref="GitForgeAddress.Repository"/>): the forge's tool is
/// always given it by name, and reads no work tree's remotes.
/// </param>
/// <param name="Base">The branch it goes to.</param>
/// <param name="Head">The branch it comes from.</param>
public sealed record GitPullRequestTarget(string Repository, string Base, string Head);

/// <summary>A pull request: its number on the forge, and its address.</summary>
/// <param name="Number">Its number.</param>
/// <param name="Url">Its address.</param>
public sealed record GitPullRequest(long Number, string Url);

/// <summary>What a remote has, as it answers.</summary>
/// <param name="Branches">Each branch, by its short name, with the commit it names.</param>
/// <param name="Default">The branch it says is its default, whether there is one of that name yet or not; null where it says none.</param>
public sealed record GitRemoteHeads(IReadOnlyDictionary<string, string> Branches, string? Default);

/// <summary>A pull request a commit is in, and what became of it.</summary>
/// <param name="Url">Its address.</param>
/// <param name="Branch">The branch it comes from.</param>
/// <param name="Open">Whether it is open.</param>
/// <param name="Merged">The commit it was merged as - a merge, a squash, or the last of a rebase; null where it was not merged.</param>
public sealed record GitCommitsPullRequest(string Url, string Branch, bool Open, string? Merged);

/// <summary>
/// One command of the closed list a run's steps publish with: the program, the arguments it always begins with, and how
/// long it may take where its step says no <c>timeoutMinutes</c>.
/// </summary>
/// <param name="Program">git, or the forge's tool.</param>
/// <param name="Leading">The arguments every run of it begins with.</param>
/// <param name="Limit">How long it may take where its step says none.</param>
public sealed record PublisherCommand(string Program, IReadOnlyList<string> Leading, TimeSpan Limit)
{
    /// <summary>The command as a person reads it: the program and its leading arguments.</summary>
    public string Shown => string.Join(' ', [Program, .. Leading]);
}

/// <summary>
/// The closed list of commands a run's steps publish with (<see cref="GitPublisher"/>): nothing else is run, and each is
/// ended where it has not finished in time - its step's <c>timeoutMinutes</c> where the step says one, else its own: five
/// minutes for a push and a call of the forge's tool, fifteen for a commit's, since the repository's commit hooks run
/// inside it.
/// </summary>
public static class PublisherCommands
{
    /// <summary>How long a commit's commands may take where the step says no limit: fifteen minutes, its hooks among it.</summary>
    public static readonly TimeSpan CommitLimit = TimeSpan.FromMinutes(15);

    /// <summary>How long a push may take where the step says no limit: five minutes, as a call of the forge's tool.</summary>
    public static readonly TimeSpan PushLimit = GhProcess.Limit;

    /// <summary>Stages paths as the work tree holds them.</summary>
    public static PublisherCommand Stage { get; } = new("git", ["--literal-pathspecs", "add", "--"], CommitLimit);

    /// <summary>Stages the removal of paths the work tree no longer holds: the index's entries alone, for a <c>git rm --cached</c> of a submodule still there starts a status in it.</summary>
    public static PublisherCommand StageRemoval { get; } = new("git", ["--literal-pathspecs", "update-index", "--force-remove", "--"], CommitLimit);

    /// <summary>
    /// Stages one submodule at the commit it has checked out, which the tool read there: the index's entry alone, for a
    /// <c>git add</c> of one that has not moved starts a status in it.
    /// </summary>
    public static PublisherCommand StageSubmodule { get; } = new("git", ["--literal-pathspecs", "update-index", "--cacheinfo"], CommitLimit);

    /// <summary>Puts paths of the index back as HEAD holds them.</summary>
    public static PublisherCommand Unstage { get; } = new("git", ["--literal-pathspecs", "reset", "-q", "--"], CommitLimit);

    /// <summary>Makes a branch at the commit HEAD names, tracking none.</summary>
    public static PublisherCommand MakeBranch { get; } = new("git", ["branch", "--no-track", "--"], CommitLimit);

    /// <summary>Puts HEAD on a branch, the index and the work tree as they are.</summary>
    public static PublisherCommand TakeBranch { get; } = new("git", ["symbolic-ref", "HEAD"], CommitLimit);

    /// <summary>Commits the index, its message from a file and kept as written but for blanks.</summary>
    public static PublisherCommand Commit { get; } = new("git", ["commit", "--cleanup=whitespace", "-F"], CommitLimit);

    /// <summary>Pushes one commit to one branch of a remote, never forced.</summary>
    public static PublisherCommand Push { get; } = new("git", ["push", "--porcelain"], PushLimit);

    /// <summary>Lists a remote's branches, and which it says is its default.</summary>
    public static PublisherCommand ListHeads { get; } = new("git", ["ls-remote", "--symref"], PushLimit);

    /// <summary>Asks a remote whether it would take a push, which pushes nothing and runs no hook: a plan's check asks it, so it is none of <see cref="All"/>, which a run's steps publish with.</summary>
    public static PublisherCommand AskPush { get; } = new("git", ["push", "--dry-run", "--no-verify"], PushLimit);

    /// <summary>
    /// Reads the pull requests open from a branch to another, each with whether it comes from another repository: the forge's
    /// tool matches a head by its branch's name alone, a fork's among them.
    /// </summary>
    public static PublisherCommand FindPullRequest { get; } = new(GhProcess.Executable, ["pr", "list", "--state", "open", "--json", "number,url,isCrossRepository"], GhProcess.Limit);

    /// <summary>Finds the pull requests a commit is in, whatever became of each: the forge searches them by the commit's id. The command that follows a merged one asks it, so it is none of <see cref="All"/>.</summary>
    public static PublisherCommand FindByCommit { get; } = new(GhProcess.Executable, ["pr", "list", "--state", "all", "--json", "url,state,headRefName,headRefOid,commits,mergeCommit,isCrossRepository"], GhProcess.Limit);

    /// <summary>Opens a pull request.</summary>
    public static PublisherCommand OpenPullRequest { get; } = new(GhProcess.Executable, ["pr", "create"], GhProcess.Limit);

    /// <summary>Every command of the list, in the order a run uses them.</summary>
    public static IReadOnlyList<PublisherCommand> All { get; } = [MakeBranch, TakeBranch, Stage, StageRemoval, StageSubmodule, Unstage, Commit, ListHeads, Push, FindPullRequest, OpenPullRequest];
}

/// <summary>What a run's steps publish with, over <see cref="IGitClient.RunWithinAsync"/> and the one bounded <see cref="GhProcess"/>.</summary>
/// <param name="git">Runs git, and reads the commit made.</param>
/// <param name="gh">Runs the forge's tool.</param>
/// <param name="fileSystem">Tells what stands in a submodule's place; the machine's where none is given.</param>
public sealed partial class GitPublisher(IGitClient git, GhProcess gh, IFileSystem? fileSystem = null) : IGitPublisher
{
    private readonly IFileSystem _fileSystem = fileSystem ?? new PhysicalFileSystem(FilePermissionsFactory.Create());

    /// <inheritdoc/>
    public async Task StageAsync(string tree, IReadOnlyList<string> present, IReadOnlyList<string> deleted, TimeSpan? limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(present);
        ArgumentNullException.ThrowIfNull(deleted);

        var submodules = present.Count == 0
            ? new HashSet<string>(StringComparer.Ordinal)
            : (await git.ListIndexAsync(tree, present, cancellationToken).ConfigureAwait(false)).Where(entry => entry.IsSubmodule && StandsAsDirectory(tree, entry.Path)).Select(entry => entry.Path).ToHashSet(StringComparer.Ordinal);

        await EachBatchAsync(tree, [.. present.Where(path => !submodules.Contains(path))], PublisherCommands.Stage, "stage", limit, cancellationToken).ConfigureAwait(false);
        await EachBatchAsync(tree, deleted, PublisherCommands.StageRemoval, "stage the removal of", limit, cancellationToken).ConfigureAwait(false);

        foreach (var submodule in present.Where(submodules.Contains))
        {
            await StageSubmoduleAsync(tree, submodule, limit, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Whether what stands at <paramref name="path"/> of <paramref name="tree"/>, which the index holds as a submodule, is a directory to git - one, or a junction, which git
    /// goes into as into one. A file or a symbolic link put in its place is staged as what it is, by <c>git add</c>, which goes into neither.
    /// </summary>
    /// <exception cref="HarnessException">What stands there could not be looked at.</exception>
    private bool StandsAsDirectory(string tree, string path)
    {
        var stands = Path.Combine(tree, path);

        try
        {
            return _fileSystem.KindOf(stands) switch
            {
                PathKind.Directory => true,
                PathKind.Link => _fileSystem.SymbolicLinkTarget(stands) is null,
                _ => false,
            };
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"What stands in the place of submodule '{ReportText.Printable(path)}' could not be looked at, so it was not staged: {why}");
        }
    }

    /// <summary>
    /// Stages the submodule <paramref name="path"/> at the commit it has checked out, asked of its own repository, which starts no
    /// program there; one with nothing checked out is left as the index holds it, as <c>git add</c> leaves it.
    /// </summary>
    private async Task StageSubmoduleAsync(string tree, string path, TimeSpan? limit, CancellationToken cancellationToken)
    {
        var (location, head) = await git.GetLocationAtHeadAsync(Path.Combine(tree, path), cancellationToken).ConfigureAwait(false);

        // Below its repository's root, that repository is the tree's own: none is checked out here.
        if (location is not { Prefix: "" })
        {
            return;
        }

        if (head is null)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"git could not stage 1 path(s): submodule '{ReportText.Printable(path)}' has no commit checked out");
        }

        var result = await RunAsync(tree, PublisherCommands.StageSubmodule, [$"{GitEntry.SubmoduleMode},{head},{path}"], limit, "so whether git got to stage it is not known", cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"git could not stage submodule '{ReportText.Printable(path)}': {result.FailureSentence}");
        }
    }

    /// <summary>
    /// Refuses a commit where the index at <paramref name="tree"/> holds what HEAD does and no merge is being ended: git would make
    /// none, and to say so would start a status in every submodule.
    /// </summary>
    /// <exception cref="HarnessException">Nothing is staged, or git could not say (<see cref="HarnessExit.CommandFailed"/>).</exception>
    private async Task HoldsSomethingAsync(string tree, CancellationToken cancellationToken)
    {
        var staged = await git.RunAsync(tree, ["diff", "--cached", "--quiet"], cancellationToken: cancellationToken).ConfigureAwait(false);

        // 1 is git's answer that something is.
        if (staged.ExitCode == 1 || (staged.Succeeded && (await git.ListMergeHeadsAsync(tree, cancellationToken).ConfigureAwait(false)).Count > 0))
        {
            return;
        }

        throw new HarnessException(HarnessExit.CommandFailed, staged.Succeeded ? "git did not commit: nothing is staged" : $"git could not say what is staged: {staged.FailureSentence}");
    }

    /// <inheritdoc/>
    public async Task<string> CommitAsync(string tree, string messageFile, bool signOff, TimeSpan? limit, ProcessIsolation? isolation, CancellationToken cancellationToken, bool hooksOff = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageFile);

        await HoldsSomethingAsync(tree, cancellationToken).ConfigureAwait(false);

        // git alone runs no filter either: what is committed was staged already, and a filter's program may read the agents' code.
        IReadOnlyList<string> before = hooksOff ? await NoFiltersAsync(tree, cancellationToken).ConfigureAwait(false) : [];

        var result = await RunAsync(tree, PublisherCommands.Commit, [messageFile, .. signOff ? ["-s"] : Array.Empty<string>()], limit, "so whether it committed is not known", cancellationToken, hooksOff ? null : new Hooked(isolation, null), before)
            .ConfigureAwait(false);

        if (!result.Succeeded)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"git did not commit: {result.FailureSentence}");
        }

        try
        {
            return await git.ResolveCommitAsync(tree, "HEAD", cancellationToken).ConfigureAwait(false)
                ?? throw new HarnessException(HarnessExit.CommandFailed, "git said it committed, and HEAD names no commit");
        }
        catch (Exception unread) when ((KnownCauses.Answerable(unread) || unread is ProgramStartException) && Unanswered.Ending(unread) is not null)
        {
            // The commit is made whatever is known of it: never read as git not having made it, whose paths are unstaged.
            throw new HarnessException(
                HarnessExit.Incomplete,
                $"git made the commit, which stands, and its id could not be read: {ReportText.Sentence(HarnessException.CauseOf(unread))}",
                unread);
        }
    }

    /// <inheritdoc/>
    public Task UnstageAsync(string tree, IReadOnlyList<string> paths, TimeSpan? limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);

        return EachBatchAsync(tree, paths, PublisherCommands.Unstage, "unstage", limit, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task OnBranchAsync(string tree, string branch, bool made, TimeSpan? limit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(branch);

        foreach (var (command, name) in made ? [(PublisherCommands.MakeBranch, branch), (PublisherCommands.TakeBranch, $"refs/heads/{branch}")] : new[] { (PublisherCommands.TakeBranch, $"refs/heads/{branch}") })
        {
            var result = await RunAsync(tree, command, [name], limit, $"so whether '{tree}' is on '{branch}' is not known", cancellationToken).ConfigureAwait(false);

            if (!result.Succeeded)
            {
                throw new HarnessException(HarnessExit.CommandFailed, $"git could not put '{tree}' on the branch '{branch}': {result.FailureSentence}");
            }
        }
    }

    /// <inheritdoc/>
    public async Task<bool> PushAsync(string tree, string remote, string commit, string branch, TimeSpan? limit, ProcessIsolation? isolation, CancellationToken cancellationToken, Action? started = null, bool hooksOff = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(remote);
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);
        ArgumentException.ThrowIfNullOrWhiteSpace(branch);

        // Inside an isolation the push reaches no helper that keeps its credential where the isolation hides it - a keyring
        // behind the user's message bus - so the credential is asked here, outside, and handed in as values.
        var credential = isolation is not null ? await CredentialAsync(tree, remote, cancellationToken).ConfigureAwait(false) : null;
        var destination = $"refs/heads/{branch}";

        // No start of git's alone is told here: it is taken to run from before it does, so nothing it does goes unsaid.
        if (hooksOff)
        {
            started?.Invoke();
        }

        var result = await RunAsync(
                tree,
                PublisherCommands.Push,
                [remote, $"{commit}:{destination}"],
                limit,
                $"so whether {commit} reached {remote}'s '{branch}' is not known",
                cancellationToken,
                hooksOff ? null : new Hooked(isolation, credential, started))
            .ConfigureAwait(false);

        // One line of the porcelain for the branch: its flag, where from and to, and git's summary; '=' is a branch that
        // named the commit already, '!' one the remote refused.
        var line = result.OutputLines
            .Select(said => said.Split('\t'))
            .FirstOrDefault(fields => fields.Length >= 2 && fields[0].Length == 1 && fields[1].EndsWith($":{destination}", StringComparison.Ordinal));

        if (!result.Succeeded)
        {
            var refused = line is [_, _, var summary, ..] ? $"{summary.Trim()} - " : string.Empty;

            throw new HarnessException(HarnessExit.CommandFailed, $"git did not push {commit} to {remote}'s '{branch}': {refused}{result.FailureSentence}");
        }

        return line is null
            ? throw new HarnessException(HarnessExit.CommandFailed, $"git said it pushed {commit} to {remote}, and named no line of '{branch}' in what it pushed: {result.StandardOutput.Trim()}")
            : line[0] != "=";
    }

    /// <inheritdoc/>
    public async Task<GitRemoteHeads> HeadsAsync(string tree, string remote, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(remote);

        var result = await RunAsync(tree, PublisherCommands.ListHeads, [remote, "HEAD", "refs/heads/*"], limit: null, $"so which branches {remote} has is not known", cancellationToken).ConfigureAwait(false);
        const string Heads = "refs/heads/";
        const string Names = "ref: " + Heads;
        var lines = result.OutputLines.Select(line => line.Split('\t')).Where(fields => fields.Length == 2).ToList();

        return result.Succeeded
            ? new(
                // A branch that only names another is listed twice, once by that name and once by its commit.
                lines.Where(fields => fields[1].StartsWith(Heads, StringComparison.Ordinal) && !fields[0].StartsWith("ref: ", StringComparison.Ordinal)).ToDictionary(fields => fields[1][Heads.Length..], fields => fields[0], StringComparer.Ordinal),
                lines.FirstOrDefault(fields => fields[1] == "HEAD" && fields[0].StartsWith(Names, StringComparison.Ordinal)) is [var main, _] ? main[Names.Length..] : null)
            : throw new HarnessException(HarnessExit.CommandFailed, $"git could not list the branches of {remote}: {result.FailureSentence}");
    }

    /// <inheritdoc/>
    public async Task<string?> PushRefusedAsync(string tree, string remote, string commit, string branch, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(remote);
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);
        ArgumentException.ThrowIfNullOrWhiteSpace(branch);

        var result = await RunAsync(tree, PublisherCommands.AskPush, [remote, $"{commit}:refs/heads/{branch}"], limit: null, $"so whether {remote} would take a push is not known", cancellationToken).ConfigureAwait(false);

        return result.Succeeded ? null : result.FailureSentence;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The forge's tool matches a head by the branch's name in any repository, a fork's among them, and lists only as many
    /// as it is asked for: so the list is asked for <see cref="PullRequestsAsked"/> long first, and again twice as long
    /// each time it comes back full without the repository's own among it, until it holds that one or is shorter than
    /// asked - every pull request open from the branch's name then read. Two thousand forks' pull requests from a branch of
    /// the same name never hide the run's own.
    /// </remarks>
    public async Task<GitPullRequest?> FindPullRequestAsync(string directory, GitPullRequestTarget target, TimeSpan? limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);

        for (var asked = PullRequestsAsked; ; asked = asked > int.MaxValue / 2 ? int.MaxValue : asked * 2)
        {
            var listed = await gh.RunApartAsync(
                directory,
                [.. PublisherCommands.FindPullRequest.Leading, .. Where(target), "--limit", asked.ToString(CultureInfo.InvariantCulture)],
                $"so whether a pull request is open from '{target.Head}' to '{target.Base}' was NOT read",
                limit,
                cancellationToken).ConfigureAwait(false);

            var (own, count) = Listed(listed, target);

            // A list shorter than asked is every one the forge holds; one of int's whole range is the most gh is asked for.
            if (own is not null || count < asked || asked == int.MaxValue)
            {
                return own;
            }
        }
    }

    /// <inheritdoc/>
    public async Task<GitCommitsPullRequest?> PullRequestOfAsync(string directory, string repository, string commit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);

        var said = await gh.RunApartAsync(
            directory,
            [.. PublisherCommands.FindByCommit.Leading, "--repo", repository, "--search", commit],
            $"so which pull request of {repository} holds {commit} was NOT read",
            limit: null,
            cancellationToken).ConfigureAwait(false);

        try
        {
            return JsonDepth.ParseDocument(said).RootElement.EnumerateArray()
                .Where(entry => !entry.GetProperty("isCrossRepository").GetBoolean())
                .Select(entry => (Entry: entry, Ends: entry.GetProperty("headRefOid").GetString() == commit))
                .Where(found => found.Ends || found.Entry.GetProperty("commits").EnumerateArray().Any(held => held.GetProperty("oid").GetString() == commit))
                .OrderByDescending(found => found.Ends)
                .Select(found => found.Entry)
                .Select(entry => new GitCommitsPullRequest(
                    entry.GetProperty("url").GetString() ?? throw new FormatException("a pull request without its address"),
                    entry.GetProperty("headRefName").GetString() ?? throw new FormatException("a pull request without its branch"),
                    entry.GetProperty("state").GetString() == "OPEN",
                    entry.GetProperty("mergeCommit") is { ValueKind: JsonValueKind.Object } merged && entry.GetProperty("state").GetString() == "MERGED" ? merged.GetProperty("oid").GetString() : null))
                .FirstOrDefault();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"{GhProcess.Executable} answered something that is no list of pull requests holding {commit}: {ReportText.Sentence(exception.Message)}");
        }
    }

    /// <summary>
    /// The first pull request of the repository's own in what the forge's tool listed - one from a fork's branch of the same
    /// name is none of it, as the tool says of each - and how many it listed.
    /// </summary>
    /// <exception cref="HarnessException">What it answered is no list of pull requests (<see cref="HarnessExit.CommandFailed"/>).</exception>
    private static (GitPullRequest? Own, int Count) Listed(string listed, GitPullRequestTarget target)
    {
        try
        {
            var document = JsonDepth.ParseDocument(listed);

            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new HarnessException(HarnessExit.CommandFailed, $"{GhProcess.Executable} answered no list of pull requests open from '{target.Head}': {listed.Trim()}");
            }

            var entries = document.RootElement.EnumerateArray().ToList();

            return (entries.Where(entry => !entry.GetProperty("isCrossRepository").GetBoolean()).Select(Read).FirstOrDefault(), entries.Count);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"{GhProcess.Executable} answered something that is no list of pull requests open from '{target.Head}': {ReportText.Sentence(exception.Message)}");
        }

        static GitPullRequest Read(JsonPart entry) => new(entry.GetProperty("number").GetInt64(), entry.GetProperty("url").GetString() ?? throw new FormatException("a pull request without its address"));
    }

    /// <summary>
    /// How many pull requests the first list asks for: the forge's page, the most one request of it answers. A first size,
    /// never a bound - a list that comes back full is asked for again, longer.
    /// </summary>
    internal const int PullRequestsAsked = 100;

    /// <inheritdoc/>
    public async Task<GitPullRequest> OpenPullRequestAsync(string directory, GitPullRequestTarget target, string title, string bodyFile, bool draft, TimeSpan? limit, CancellationToken cancellationToken, Action? started = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(bodyFile);

        var said = await gh.RunApartAsync(
            directory,
            [.. PublisherCommands.OpenPullRequest.Leading, .. Where(target), "--title", title, "--body-file", bodyFile, .. draft ? ["--draft"] : Array.Empty<string>()],
            $"so no pull request was opened from '{target.Head}' to '{target.Base}'",
            limit,
            cancellationToken,
            late: $"so whether a pull request was opened from '{target.Head}' to '{target.Base}' is not known",
            started: started).ConfigureAwait(false);

        // The tool says the address of what it opened, on its last line.
        var address = LineSplitter.LinesOf(said).Select(line => line.Trim()).LastOrDefault(line => line.Length > 0) ?? string.Empty;

        return PullRequestAddress.Match(address) is { Success: true } match
            ? new GitPullRequest(long.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture), address)
            : throw new HarnessException(HarnessExit.CommandFailed, $"{GhProcess.Executable} said it opened a pull request from '{target.Head}', and named no address of one: {said.Trim()}");
    }

    /// <summary>
    /// The credential git's helpers give for <paramref name="remote"/>'s push address, where it is reached over http or
    /// https; null where it is reached otherwise - ssh reads the user's keys and agent as it does for the user - or no
    /// helper gives one.
    /// </summary>
    private async Task<GitCredential?> CredentialAsync(string tree, string remote, CancellationToken cancellationToken)
    {
        var address = await git.RunAsync(tree, ["remote", "get-url", "--push", remote], cancellationToken: cancellationToken).ConfigureAwait(false);

        return address.Succeeded
            && address.OutputLines is [var url, ..]
            && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var parsed)
            && parsed.Scheme is "http" or "https"
                ? await git.CredentialAsync(tree, url.Trim(), cancellationToken).ConfigureAwait(false)
                : null;
    }

    /// <summary>The arguments that say which pull request: the repository, by name, the base and the head.</summary>
    private static IReadOnlyList<string> Where(GitPullRequestTarget target)
        => ["--repo", target.Repository, "--base", target.Base, "--head", target.Head];

    /// <summary>
    /// Runs <paramref name="command"/> with <paramref name="rest"/> after its leading arguments, ended where it has not
    /// finished within <paramref name="limit"/>, else its own: one that did not finish is not done, which a caller may ask
    /// again (<see cref="HarnessExit.Incomplete"/>), saying what it may have done (<paramref name="late"/>).
    /// </summary>
    /// <remarks>
    /// A commit and a push run the repository's hooks (<paramref name="hooked"/>), inside its isolation where it has one;
    /// every other command of the list runs none of them.
    /// </remarks>
    private async Task<GitCommandResult> RunAsync(string tree, PublisherCommand command, IReadOnlyList<string> rest, TimeSpan? limit, string late, CancellationToken cancellationToken, Hooked? hooked = null, IReadOnlyList<string>? before = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        var budget = limit ?? command.Limit;
        var result = hooked is null
            ? await git.RunWithinAsync(tree, [.. before ?? [], .. command.Leading, .. rest], budget, cancellationToken).ConfigureAwait(false)
            : await git.RunWithHooksAsync(
                tree,
                [.. GitCredentialValues.Arguments(hooked.Credential), .. command.Leading, .. rest],
                budget,
                hooked.Isolation,
                GitCredentialValues.Values(hooked.Credential),
                cancellationToken,
                hooked.Started).ConfigureAwait(false);

        return result.TimedOut
            ? throw new HarnessException(
                HarnessExit.Incomplete,
                $"{command.Shown} did not finish within {ReportText.Limit(budget)}, {late}: asked again, it may finish.")
            : result;
    }

    /// <summary>git's own options that turn off every filter the configuration of <paramref name="tree"/> names (<see cref="GitOwnSettings.NoFilters"/>).</summary>
    private async Task<IReadOnlyList<string>> NoFiltersAsync(string tree, CancellationToken cancellationToken)
    {
        var configured = await git.RunAsync(tree, GitOwnSettings.ConfiguredFilters, cancellationToken: cancellationToken).ConfigureAwait(false);

        // 1 is git's answer that there is none.
        if (!configured.Succeeded && configured.ExitCode != 1)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"git could not say which filters '{tree}' has: {configured.FailureSentence}");
        }

        var drivers = configured.Succeeded ? GitOwnSettings.FilterDrivers(configured.StandardOutput) : [];

        // An option's setting ends at its first '='.
        return drivers.FirstOrDefault(driver => driver.Contains('=', StringComparison.Ordinal)) is { } unnameable
            ? throw new HarnessException(HarnessExit.CommandFailed, $"git cannot be told to leave out the filter '{unnameable}', whose name holds '=': name it without one")
            : [.. GitOwnSettings.NoFilters(drivers).SelectMany(setting => new[] { "-c", $"{setting.Name}={setting.Value}" })];
    }

    /// <summary>Runs <paramref name="command"/> over <paramref name="paths"/>, each read literally, in as many runs as one command line holds.</summary>
    private async Task EachBatchAsync(string tree, IReadOnlyList<string> paths, PublisherCommand command, string what, TimeSpan? limit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        foreach (var batch in GitClient.CommandLineBatches(paths))
        {
            var result = await RunAsync(tree, command, batch, limit, $"so which of {ReportText.Counted(batch.Count, "path")} git got to {what} is not known", cancellationToken).ConfigureAwait(false);

            if (!result.Succeeded)
            {
                throw new HarnessException(HarnessExit.CommandFailed, $"git could not {what} {ReportText.Counted(batch.Count, "path")}: {result.FailureSentence}");
            }
        }
    }

    /// <summary>The address the forge's tool says a pull request it opened is at, its number last.</summary>
    private static readonly Regex PullRequestAddress = LinearRegex.Compile(@"^https?://\S+/pull/(?<number>\d+)/?$");

    /// <summary>A command of the list that runs the repository's hooks: the isolation it runs inside, and the credential it is handed.</summary>
    /// <param name="Isolation">The operating system's isolation it runs inside; null for none.</param>
    /// <param name="Credential">The credential handed to it as values; null for none.</param>
    /// <param name="Started">Called once it runs; null for none.</param>
    private sealed record Hooked(ProcessIsolation? Isolation, GitCredential? Credential, Action? Started = null);
}

/// <summary>
/// How a credential asked outside the isolation is handed to the git inside it: as values in its environment, read by the
/// one helper its command line names in place of every helper the configuration names - never a file of the tool's slots,
/// which the isolation hides. Whatever runs inside the push - its pre-push hook among it - can read them, as it can read
/// the credential of any push it runs in.
/// </summary>
public static class GitCredentialValues
{
    /// <summary>The variable the user's name is handed in.</summary>
    public const string UsernameVariable = "DSSHARNESS_GIT_USERNAME";

    /// <summary>The variable the password or token is handed in.</summary>
    public const string PasswordVariable = "DSSHARNESS_GIT_PASSWORD";

    /// <summary>
    /// The helper that answers git's question for a credential with the two values, and nothing to its others: a shell
    /// function, as git runs a helper that begins with an exclamation mark.
    /// </summary>
    public const string Helper = "!f() { if test \"$1\" = get; then printf 'username=%s\\npassword=%s\\n' \"$" + UsernameVariable + "\" \"$" + PasswordVariable + "\"; fi; }; f";

    /// <summary>
    /// The arguments that put <see cref="Helper"/> in place of every helper the configuration names - an empty helper first
    /// clears them - where there is a credential; none where there is none.
    /// </summary>
    /// <param name="credential">The credential; null for none.</param>
    public static IReadOnlyList<string> Arguments(GitCredential? credential)
        => credential is null ? [] : ["-c", "credential.helper=", "-c", $"credential.helper={Helper}"];

    /// <summary>The values the helper reads, by name; none where there is no credential.</summary>
    /// <param name="credential">The credential; null for none.</param>
    public static IReadOnlyDictionary<string, string>? Values(GitCredential? credential)
        => credential is null
            ? null
            : new Dictionary<string, string>(StringComparer.Ordinal) { [UsernameVariable] = credential.Username, [PasswordVariable] = credential.Password };
}
