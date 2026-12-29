using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Commands;

/// <summary>
/// Answers whether this machine and this directory can be worked with at all:
/// git installed, and a repository present.
/// </summary>
/// <param name="gitClient">Asks git.</param>
/// <param name="locator">Finds the main checkout, whose configuration names the worktrees root.</param>
/// <param name="configs">Reads it.</param>
/// <param name="fileSystem">Looks for it, and at the orchestrators' records.</param>
/// <param name="output">Where the store of those says what it must.</param>
public sealed class VerifyGitService(IGitClient gitClient, IRepositoryLocator locator, IConfigStore configs, IFileSystem fileSystem, IHarnessOutput output) : DssHarness.Core.Application.IUseCase
{
    private readonly IGitClient _gitClient = gitClient;

    /// <summary>
    /// Checks <paramref name="directory"/>. The two failure values are distinct
    /// because their remedies are: install git, versus go somewhere else. git a look could not place is left to its
    /// start, and one that start finds none of is not installed as one known missing is - this command's own 1, never
    /// a code outside its contract - in the words its client said it in, whether it was there could not be established
    /// said beside where no look could establish its place (<see cref="UnplacedStarts.OrSaidMissingAsync"/>).
    /// </summary>
    public async Task<GitVerification> VerifyAsync(
        string directory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        if (!_gitClient.IsInstalled())
        {
            return new GitVerification.NotInstalled(null);
        }

        return await UnplacedStarts.OrSaidMissingAsync(
                GitClient.GitExecutable,
                async () => await _gitClient.IsRepositoryAsync(directory, cancellationToken).ConfigureAwait(false) ? await OfItsOwnAsync(directory, cancellationToken).ConfigureAwait(false) : GitCeilings.Holds(directory) ? new GitVerification.NoTreeOfItsOwn(WorktreeStart.Said(directory, mainCheckoutRoot: null)) : GitVerification.NotARepository,
                why => new GitVerification.NotInstalled(why))
            .ConfigureAwait(false);
    }

    /// <summary>
    /// A directory git finds a repository from, or one that stands where a worktree should and is answered for by the main checkout around it (<see cref="WorktreeStart"/>), which
    /// is none of its own. A repository with no configuration yet is held to the root init gives it. Where
    /// the configuration or a record does not read, or what is asked is refused for another reason, which of the two it is stays undecided (<see cref="GitVerification.Undecided"/>): the command
    /// keeps git's own answer, for it answers of git alone, and init, which would write, stops on why.
    /// </summary>
    private async Task<GitVerification> OfItsOwnAsync(string directory, CancellationToken cancellationToken)
    {
        try
        {
            if (await locator.LocateAsync(directory, cancellationToken).ConfigureAwait(false) is not { } layout)
            {
                return GitVerification.Verified;
            }

            var root = fileSystem.IsFileOrUnlooked(layout.ConfigFile) ? configs.Load(layout.ConfigFile).Worktrees.Root : WorktreeSettings.SeededRoot;

            WorktreeStart.RequireItsOwnTree(fileSystem, output, layout, directory, root);
        }
        catch (HarnessException refused) when (KnownCauses.Answerable(refused))
        {
            return refused.NoTreeOfItsOwn ? new GitVerification.NoTreeOfItsOwn(refused.Message) : new GitVerification.Undecided(refused);
        }
        catch (ConfigException unread)
        {
            return new GitVerification.Undecided(unread);
        }
        catch (Exception unread) when (KnownCauses.FileFailureOrUntoldPlace(unread))
        {
            return new GitVerification.Undecided(unread);
        }

        return GitVerification.Verified;
    }

    /// <summary>
    /// The status as the command answers it. The enum value is the exit code: this command's whole
    /// contract is its status, so it is reported rather than translated.
    /// </summary>
    public CommandOutcome Outcome(string directory, GitVerification verification)
    {
        ArgumentNullException.ThrowIfNull(verification);

        return verification switch
        {
            GitVerification.NotInstalled missing => CommandOutcome.Failed((int)missing.Status, missing.Said),
            { Status: VerifyGitStatus.Success } => CommandOutcome.Ok($"git is available and '{directory}' is a repository."),
            GitVerification.NoTreeOfItsOwn broken => CommandOutcome.Failed((int)broken.Status, broken.Said),
            { Status: VerifyGitStatus.NotAGitRepository } => CommandOutcome.Failed(
                (int)verification.Status, $"'{directory}' is not inside a git repository."),
            _ => CommandOutcome.Failed(HarnessExit.CommandFailed, $"Unexpected status '{verification.Status}'."),
        };
    }
}

/// <summary>
/// What verify-git found of git and a directory: its status, which is the command's exit code, and - git missing alone
/// (<see cref="NotInstalled"/>) - how that is said; every other status carries nothing beside it.
/// </summary>
public abstract class GitVerification
{
    private GitVerification(VerifyGitStatus status) => Status = status;

    /// <summary>The status, which is the command's exit code.</summary>
    public VerifyGitStatus Status { get; }

    /// <summary>git there, and the directory inside a repository.</summary>
    public static GitVerification Verified { get; } = new Found(VerifyGitStatus.Success);

    /// <summary>git there, and the directory inside no repository.</summary>
    public static GitVerification NotARepository { get; } = new Found(VerifyGitStatus.NotAGitRepository);

    /// <summary>A status git was found for, which carries nothing beside it.</summary>
    private sealed class Found(VerifyGitStatus status) : GitVerification(status);

    /// <summary>git there, and the directory where a worktree should be, in none git can read (<see cref="WorktreeStart"/>).</summary>
    /// <param name="said">How that is said.</param>
    public sealed class NoTreeOfItsOwn(string said) : GitVerification(VerifyGitStatus.NotAGitRepository)
    {
        /// <summary>What it is, and what to do.</summary>
        public string Said { get; } = said;
    }

    /// <summary>
    /// git there, and a repository by git's own word, but whether it is the directory's own, or the main checkout around a worktree that lost its <c>.git</c>, could not be told
    /// (<see cref="WorktreeStart"/>). The command says git's word; whoever would write there stops on the cause.
    /// </summary>
    /// <param name="cause">What kept it from being told, as it was raised.</param>
    public sealed class Undecided(Exception cause) : GitVerification(VerifyGitStatus.Success)
    {
        /// <summary>What kept it from being told, as it was raised.</summary>
        public Exception Cause { get; } = cause;
    }

    /// <summary>git missing, and how that is said.</summary>
    /// <param name="why">
    /// What git's start said, where no look could establish its place; null where a look found it nowhere, or found it
    /// as the start failed.
    /// </param>
    public sealed class NotInstalled(string? why) : GitVerification(VerifyGitStatus.GitNotInstalled)
    {
        /// <summary>That git is missing, as <see cref="GitClient.Missing"/> says it.</summary>
        public string Said { get; } = GitClient.Missing(why);
    }
}
