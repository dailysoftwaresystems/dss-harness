using DssHarness.Core.Git;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Commands;

/// <summary>
/// Answers whether this machine and this directory can be worked with at all:
/// git installed, and a repository present.
/// </summary>
public sealed class VerifyGitService(IGitClient gitClient) : DssHarness.Core.Application.IUseCase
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
                async () => await _gitClient.IsRepositoryAsync(directory, cancellationToken).ConfigureAwait(false) ? GitVerification.Verified : GitVerification.NotARepository,
                why => new GitVerification.NotInstalled(why))
            .ConfigureAwait(false);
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
