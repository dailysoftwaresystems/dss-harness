using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// The variables git reads a repository from rather than from <c>-C &lt;directory&gt;</c>: every name
/// <c>git rev-parse --local-env-vars</c> prints. Every git child this tool starts, and the forge's command
/// line, which runs git itself, start without them; every other process started beneath a worktrees root starts without
/// those that name a repository (<see cref="OfARepositoryAsync"/>); a build or test a leg runs elsewhere is left its own environment.
/// </summary>
/// <remarks>
/// <para>
/// git owns the list, so git is asked, once, rather than the list being written down here. It was written
/// down, twice, as three names (GIT_DIR, GIT_WORK_TREE and GIT_INDEX_FILE), while git names fifteen, among
/// them GIT_COMMON_DIR, GIT_OBJECT_DIRECTORY and the variables that hold <c>-c</c> settings. Measured: with
/// GIT_COMMON_DIR exported naming another repository, deleting a worktree was refused and left the worktree
/// registered, because git answered for the repository the variable named.
/// </para>
/// <para>
/// The question needs no repository, and a caller's environment does not change its answer: measured with a
/// GIT_DIR naming nothing, a GIT_COMMON_DIR naming nothing, malformed GIT_CONFIG_PARAMETERS and
/// GIT_CONFIG_COUNT, and inside a repository whose configuration git cannot parse. An answer that does not
/// name GIT_DIR is not taken, and nothing is run: a list missing the variable every git hook exports would
/// let a child answer for a repository nobody named. Only an answer is kept; a question that failed is asked
/// again by the next command that needs it.
/// </para>
/// </remarks>
public sealed class GitLocalVariables
{
    /// <summary>What git is asked.</summary>
    internal static readonly IReadOnlyList<string> QueryArguments = ["rev-parse", "--local-env-vars"];

    /// <summary>The variable an answer must name to be taken: the one every git hook runs with.</summary>
    private const string RequiredName = "GIT_DIR";

    private readonly IProcessRunner? _processRunner;
    private readonly SemaphoreSlim _asking = new(1, 1);
    private IReadOnlyList<string>? _names;

    /// <summary>Asks git, through <paramref name="processRunner"/>, the first time the names are needed.</summary>
    /// <param name="processRunner">Runs git.</param>
    public GitLocalVariables(IProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    private GitLocalVariables(IReadOnlyList<string> names)
    {
        _names = names;
    }

    /// <summary>
    /// Names given rather than asked for: for a caller whose process runner answers every request the same
    /// way, where the question would be answered as if it were the command under test.
    /// </summary>
    /// <param name="names">The names to clear.</param>
    public static GitLocalVariables Fixed(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return new GitLocalVariables(names);
    }

    /// <summary>Every name git calls repository-local.</summary>
    /// <param name="say">
    /// Says, through the output of the caller that owns the git it is asked for, what a stop of the question could not
    /// reach or end (<see cref="UnreachedSaying"/>).
    /// </param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">
    /// git could not answer, or its answer did not name GIT_DIR (<see cref="GitFailure.Exit"/>).
    /// </exception>
    /// <exception cref="ProgramMissingException">Its start found no git, said in git's words for it missing (<see cref="GitClient.StartedAsync"/>).</exception>
    public async Task<IReadOnlyList<string>> NamesAsync(Action<string> say, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(say);

        if (_names is { } known)
        {
            return known;
        }

        await _asking.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return _names ??= await AskAsync(say, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _asking.Release();
        }
    }

    /// <summary>
    /// Those of the names that say which repository git works on - its directory, its index, its objects, its work tree, what git reads its history by - and not how it works: the
    /// settings a person or a CI machine hands git by its environment (<c>GIT_CONFIG_COUNT</c> and its pairs, <c>GIT_CONFIG_PARAMETERS</c>, <c>GIT_CONFIG</c>), a
    /// directory git is told to trust, a proxy or a feed's credential among them, and whether it reads replaced objects. None of those steers git to another
    /// repository: <c>core.worktree</c> given so is read by no git. What a process started beneath a worktrees root is not handed (<see cref="GitCeilings"/>); the tool's own git goes
    /// without every name (<see cref="ClearAsync"/>). A name a later git adds is of these until it is known to be a setting.
    /// </summary>
    /// <param name="say">As <see cref="NamesAsync"/>.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">As <see cref="NamesAsync"/>.</exception>
    /// <exception cref="ProgramMissingException">As <see cref="NamesAsync"/>.</exception>
    public async Task<IReadOnlyList<string>> OfARepositoryAsync(Action<string> say, CancellationToken cancellationToken = default)
        => [.. (await NamesAsync(say, cancellationToken).ConfigureAwait(false)).Except(Settings, StringComparer.Ordinal)];

    /// <summary>The names that hand git settings, and name no repository (<see cref="OfARepositoryAsync"/>).</summary>
    private static readonly string[] Settings = ["GIT_CONFIG", "GIT_CONFIG_PARAMETERS", "GIT_CONFIG_COUNT", "GIT_NO_REPLACE_OBJECTS"];

    /// <summary>Marks every repository-local name in <paramref name="environment"/> as removed.</summary>
    /// <param name="environment">A child's environment overrides, where a null value removes the variable.</param>
    /// <param name="say">As <see cref="NamesAsync"/>.</param>
    /// <param name="cancellationToken">Stops the question, when it has not been answered yet.</param>
    /// <exception cref="HarnessException">As <see cref="NamesAsync"/>.</exception>
    /// <exception cref="ProgramMissingException">As <see cref="NamesAsync"/>.</exception>
    public async Task ClearAsync(IDictionary<string, string?> environment, Action<string> say, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(environment);

        foreach (var name in await NamesAsync(say, cancellationToken).ConfigureAwait(false))
        {
            environment[name] = null;
        }
    }

    private async Task<IReadOnlyList<string>> AskAsync(Action<string> say, CancellationToken cancellationToken)
    {
        var environment = new Dictionary<string, string?>(StringComparer.Ordinal);
        GitOwnSettings.Untranslated(environment, QueryArguments, hooksRun: false);

        // A start of git's like each the client makes, so git it finds none of is missing in git's words for it.
        var result = await GitClient.StartedAsync(
                _processRunner!,
                () => _processRunner!
                    .RunAsync(new ProcessRequest { FileName = GitClient.GitExecutable, Arguments = QueryArguments, Environment = environment, AskedBeforeAStart = true }, cancellationToken)
                    .SayingUnreached($"'git {string.Join(' ', QueryArguments)}'", say))
            .ConfigureAwait(false);

        var names = GitLines.Of(result.StandardOutput);

        if (!result.Succeeded || !names.Contains(RequiredName, StringComparer.Ordinal))
        {
            var said = result.Succeeded
                ? $"its answer did not name {RequiredName}"
                : result.TimedOut
                    ? "it did not answer in time"
                    : $"it exited {result.ExitCode}{(result.StandardError.Trim() is { Length: > 0 } error ? ": " + error : string.Empty)}";

            throw GitFailure.Of(
                $"git could not name the variables it reads a repository from ('git {string.Join(' ', QueryArguments)}': {said}), "
                + "so nothing was run: a git command started with one of them set could answer for a repository nobody named.");
        }

        return names;
    }
}
