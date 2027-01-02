using System.Globalization;
using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Git;

/// <inheritdoc cref="IGitClient"/>
/// <param name="processRunner">Runs git.</param>
/// <param name="output">Where git's own output is echoed, for the commands that echo it.</param>
/// <param name="windows">What Windows says of where a place is: which machine a path names, and what a place of this machine really opens.</param>
/// <param name="filePermissions">
/// Says whether a file has an execute bit, for the mode an index entry records; this platform's own
/// where none is given.
/// </param>
/// <param name="localVariables">
/// The variables every git command starts without; asked of git through <paramref name="processRunner"/>
/// where none is given.
/// </param>
/// <param name="fileSystem">
/// Says whether a tree's file system finds a name in any case, which git status is told; this platform's own where none is
/// given.
/// </param>
/// <param name="platform">Says which system git runs on, for the place that holds no hook (<see cref="GitHooks"/>); this machine where none is given.</param>
/// <param name="pins">
/// The git directories of each tree an isolated agent works over, as git named them before its launch, which every git of
/// this tool's in that tree's root is given; none where left out.
/// </param>
/// <param name="mirrors">
/// The mirrors of the pinned trees, over which a question is asked instead of the tree (<see cref="GitMirrors"/>); the
/// tool's own where left out.
/// </param>
/// <param name="filtersRun">
/// Whether the filters the configuration names run where the repository's attributes name them: so for every git of the
/// tool's, but those an agent's tools ask and those of a process an agent's tool started, which run none
/// (<see cref="GitOwnSettings.NoFilters"/>).
/// </param>
/// <param name="fetchesLacked">Whether a git may fetch an object it lacks as it reads one, where its command does not say otherwise (<see cref="FetchingNothing"/>).</param>
public sealed partial class GitClient(
    IProcessRunner processRunner,
    IHarnessOutput output,
    IWindowsPlaces windows,
    IFilePermissions? filePermissions = null,
    GitLocalVariables? localVariables = null,
    IFileSystem? fileSystem = null,
    IHostPlatform? platform = null,
    GitDirectoryPins? pins = null,
    GitMirrors? mirrors = null,
    bool filtersRun = true,
    bool fetchesLacked = true) : IGitClient
{
    internal const string GitExecutable = "git";

    /// <summary>
    /// What a git of the tool's refused over a pinned tree answers (<see cref="GitMirrors.MeetAsync"/>): git's own code for a
    /// command it would not run, which no caller reads as an answer - a difference's 1 among them.
    /// </summary>
    private const int Refused = 128;

    /// <summary>
    /// What the copy of the index a command split in two over a mirror (<c>commit -a</c>) stages into and commits from is
    /// called after the index, beside it in the mirror of the git directory: put in the index's place once the commit is
    /// made, and removed before what the writer did is carried back, so it is never carried.
    /// </summary>
    private const string StagedIndex = ".dssharness-all";

    /// <summary>
    /// How git says a directory is in no repository it can open: in none at all, or below a .git file naming one that is
    /// not there - in its own words since git 2.56, where older git said "not a git repository" for that too.
    /// </summary>
    private static readonly string[] NotARepositoryAnswers = ["not a git repository", "gitfile does not point to a valid repository"];

    /// <summary>
    /// What git says, untranslated, asked for the top of a work tree where it tells of none: a bare repository, or a git
    /// directory itself - and, where it found a bare repository it was not named (<see cref="GitOwnSettings.NoBareDiscovery"/>),
    /// that it takes none such (<see cref="UnnamedBareAnswer"/>).
    /// </summary>
    private const string NoWorkTreeAnswer = "this operation must be run in a work tree";

    /// <summary>What git says, untranslated, where its look for a repository met a bare one no command named, which it does not take.</summary>
    private const string UnnamedBareAnswer = "cannot use bare repository";

    /// <summary>The git setting that names the excludes file git reads beside a tree's <c>.gitignore</c> files and its <c>info/exclude</c>.</summary>
    public const string ExcludesFileSetting = "core.excludesFile";

    private readonly IProcessRunner _processRunner = processRunner;
    private readonly IHarnessOutput _output = output;
    private readonly IFilePermissions _filePermissions = filePermissions ?? FilePermissionsFactory.Create();
    private readonly GitLocalVariables _localVariables = localVariables ?? new GitLocalVariables(processRunner);
    private readonly IFileSystem _fileSystem = fileSystem ?? new PhysicalFileSystem(filePermissions ?? FilePermissionsFactory.Create());
    private readonly PlatformId _system = (platform ?? new HostPlatform()).Current;
    private readonly GitMirrors _mirrors = mirrors ?? new GitMirrors(fileSystem ?? new PhysicalFileSystem(filePermissions ?? FilePermissionsFactory.Create()), windows, platform: platform);

    /// <summary>The version the git this client runs names itself by, once read (<see cref="InstalledVersionAsync"/>).</summary>
    private string? _installed;

    /// <summary>Whether the filters the configuration names run where the repository's attributes name them.</summary>
    internal bool FiltersRun => filtersRun;

    /// <inheritdoc/>
    public IGitClient FetchingNothing
        => fetchesLacked ? new GitClient(_processRunner, _output, windows, _filePermissions, _localVariables, _fileSystem, platform, pins, _mirrors, filtersRun, fetchesLacked: false) : this;

    public bool IsInstalled() => _processRunner.Locate(GitExecutable).Found != ProgramFound.Nowhere;

    /// <summary>
    /// That git is missing, as every reader of it says it - verify-git, init, every command's context, every git this
    /// client starts and gh's runs, which ask git first: where only its start found it so and no look could establish its
    /// place, given what that start said (<paramref name="why"/>), that whether it was there could not be established before
    /// it started, said beside (<see cref="UnplacedStarts.Said"/>); what a caller's call left undone said after it, where
    /// the caller names it (<paramref name="notDone"/>).
    /// </summary>
    /// <param name="why">
    /// What git's start said, where no look could establish its place; null where a look found it nowhere, or found it
    /// as the start failed.
    /// </param>
    /// <param name="notDone">What the caller's call leaves undone, as "so CI was NOT read"; null where it says none.</param>
    public static string Missing(string? why, string? notDone = null)
        => $"{UnplacedStarts.Said(notDone is null ? "git is not installed or not on PATH" : $"git is not installed or not on PATH, {notDone}", why)}.";

    /// <summary>
    /// A start of git's by this tool - each the client makes, and the question of git's local variables asked before them
    /// (<see cref="GitLocalVariables"/>) - read through the one reading of a start that finds no program
    /// (<see cref="UnplacedStarts.OrMissingAsync"/>): git it finds none of raised in git's words for it missing
    /// (<see cref="Missing"/>), what it kept beside (<see cref="ProgramMissingException"/>), so a reader over any git start
    /// says it as over the start itself.
    /// </summary>
    /// <typeparam name="T">What the start answers.</typeparam>
    /// <param name="processRunner">Starts git, and looks for it once its start found none.</param>
    /// <param name="start">Starts git, and answers what it gave.</param>
    /// <exception cref="ProgramMissingException">The start found no git.</exception>
    internal static Task<T> StartedAsync<T>(IProcessRunner processRunner, Func<Task<T>> start)
        => UnplacedStarts.OrMissingAsync(
            processRunner,
            GitExecutable,
            start,
            why => throw new ProgramMissingException(GitExecutable, why, Missing(why)));

    public async Task<bool> IsRepositoryAsync(string directory, CancellationToken cancellationToken = default)
    {
        var result = await RunQueryAsync(
            directory,
            ["rev-parse", "--is-inside-work-tree"],
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            // A repository git refuses to open is not "not a repository". Answering that
            // sends the user to `git init` inside a repository that already exists, when
            // git's own message (dubious ownership, most often) names the exact remedy.
            EnsureNotAnError(result, directory);
            return false;
        }

        return string.Equals(result.StandardOutput.Trim(), "true", StringComparison.Ordinal);
    }

    public async Task<string?> GetRepositoryRootAsync(
        string directory,
        CancellationToken cancellationToken = default)
    {
        var (top, _, noWorkTree) = await TopOfWorkTreeAsync(directory, prefixed: false, cancellationToken).ConfigureAwait(false);

        return noWorkTree is null ? top : throw GitFailure.Of(noWorkTree);
    }

    public async Task<(string Root, string Prefix)?> GetRepositoryRootAndPrefixAsync(string directory, CancellationToken cancellationToken = default)
    {
        var (top, prefix, noWorkTree) = await TopOfWorkTreeAsync(directory, prefixed: true, cancellationToken).ConfigureAwait(false);

        return noWorkTree is not null ? throw GitFailure.Of(noWorkTree) : top is null ? null : (top, prefix);
    }

    public async Task<string?> GetWorkTreeTopAsync(string directory, CancellationToken cancellationToken = default)
        => (await TopOfWorkTreeAsync(directory, prefixed: false, cancellationToken).ConfigureAwait(false)).Top;

    /// <summary>
    /// The top of the work tree git tells of at <paramref name="directory"/> - null where it is inside no repository - or,
    /// where git tells of no work tree there, what says so: git refusing to run outside a work tree, or to take a bare
    /// repository no command named, or git answering with success and no line. Every other failure is refused (<see cref="EnsureNotAnError"/>),
    /// and so is a place no reader can tell (<see cref="Placed"/>).
    /// </summary>
    /// <param name="directory">The directory git is asked in.</param>
    /// <param name="prefixed">Whether git is asked, by the same question, how far below that top the directory is too; else the prefix is empty.</param>
    /// <param name="cancellationToken">Stops git.</param>
    private async Task<(string? Top, string Prefix, string? NoWorkTree)> TopOfWorkTreeAsync(string directory, bool prefixed, CancellationToken cancellationToken)
    {
        var result = await RunQueryAsync(
            directory,
            prefixed ? ["rev-parse", "--show-toplevel", "--show-prefix"] : ["rev-parse", "--show-toplevel"],
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            if (!result.TimedOut
                && (result.StandardError.Contains(NoWorkTreeAnswer, StringComparison.OrdinalIgnoreCase)
                    || result.StandardError.Contains(UnnamedBareAnswer, StringComparison.OrdinalIgnoreCase)))
            {
                return (null, string.Empty, CouldNotInspect(directory, result));
            }

            EnsureNotAnError(result, directory);
            return (null, string.Empty, null);
        }

        // Read as git spells it, never trimmed: a name may end in a space. By position, for the prefix is an empty line at the top.
        var lines = prefixed ? GitLines.Of(result.StandardOutput) : result.OutputLines;

        if (lines is not [{ Length: > 0 } root, ..] || prefixed && lines.Count < 2)
        {
            return (null, string.Empty, $"git found a repository at '{directory}' but reported no working tree for it.");
        }

        return (Placed(root, $"for the top of the work tree of '{directory}'", GitPlaceRemedy.Moving("that work tree")), prefixed ? lines[1] : string.Empty, null);
    }

    public async Task<GitWorktree?> GetMainWorktreeAsync(string directory, CancellationToken cancellationToken = default)
        => (await MainWorktreeAsync(directory, top: null, cancellationToken).ConfigureAwait(false))?.Main;

    public Task<(GitWorktree Main, GitWorktreeList Listed)?> GetMainWorktreeAsync(string directory, string top, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(top);

        return MainWorktreeAsync(directory, top, cancellationToken);
    }

    /// <summary>The main worktree of the repository at <paramref name="directory"/>, the top of whose work tree is <paramref name="top"/> where the caller asked git for it already.</summary>
    private async Task<(GitWorktree Main, GitWorktreeList Listed)?> MainWorktreeAsync(string directory, string? top, CancellationToken cancellationToken)
    {
        // Over a git directory an isolated agent's work writes no git lists the worktrees: the pins hold which checkout git named
        // for it before the work began, and what its records name since is read as places alone (LinkedWorktrees).
        if (pins?.MainOfWritten(top ?? directory) is var (mainCheckout, common))
        {
            var spelt = top is not null && FileSystem.PathContainment.AreSame(top, mainCheckout, FileSystem.PathCase.Compared) ? top : mainCheckout;
            var mainTree = new GitWorktree(spelt, Commit: null, Branch: null, IsMain: true, IsBare: false);
            var onWindows = OperatingSystem.IsWindows();
            LinkedWorktrees records;

            try
            {
                records = LinkedWorktrees.In(_fileSystem, Path.Combine(common, "worktrees"), onWindows);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw GitFailure.Of($"The records of the linked worktrees of '{spelt}' could not be read: {ex.Message}", ex);
            }

            if (records.Fault is { } fault)
            {
                throw GitFailure.Of($"The linked worktrees of '{spelt}' could not be told: {fault}.");
            }

            var (linked, elsewhere) = records.Listed(onWindows);

            return (mainTree, new GitWorktreeList(spelt, [mainTree, .. linked], elsewhere) { FromRecords = true });
        }

        // Taken from git's worktree list rather than derived from --git-common-dir. Asked
        // from the main checkout, that answer is the relative ".git", so the root would be
        // spelled the way the caller typed the directory, while GetRepositoryRootAsync
        // answers with symbolic links resolved. On macOS, where /var links to /private/var,
        // one checkout would carry two spellings and compare unequal to itself. git lists
        // worktrees in the same resolved form as --show-toplevel.
        var result = await RunQueryAsync(
            directory,
            ["worktree", "list", "--porcelain"],
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            EnsureNotAnError(result, directory);
            return null;
        }

        // git always names the main worktree first, so an answer that names none is no answer: a git that
        // printed nothing and left with success, as one was once seen to on a shared runner. Read as an
        // empty listing it reaches the caller as "names no checkout", which says a repository answered a
        // question it was never asked; refused here, the answer that named nothing names itself.
        var worktrees = ParseWorktrees(result.StandardOutput, directory);

        if (worktrees.Placed.Count == 0 && worktrees.Unplaced.Count == 0 && worktrees.UnplacedMain is null)
        {
            throw GitFailure.Of(
                $"git listed no worktrees of '{directory}' (exit code {result.ExitCode}, no answer at all)");
        }

        // A main worktree no reader can tell is no main checkout of any: refused, never trimmed into another place.
        if (worktrees.UnplacedMain is { } unplaced)
        {
            throw GitFailure.Of(
                $"{PlatformPaths.Untold($"git lists '{unplaced.Spelled}' as the main worktree of '{directory}'", unplaced.Why)}; {GitPlaceRemedy.Moving("that checkout").For(unplaced.Spelled)}.");
        }

        // git always lists the main worktree first - named for the git directory its worktrees share:
        // that directory's parent, where it is called .git, and the directory itself otherwise, which is
        // no checkout. A submodule's is named so, kept under its superproject's .git/modules, and so is
        // one made apart from its checkout with --separate-git-dir. One that is the top of the work tree asked from is that
        // checkout, whatever else it is: a git directory whose own configuration records itself as its work tree is answered
        // with that same place below, so git need not be asked which it is.
        // A pinned tree's git directory, which no git is told to open by name, is told by the pins: git named it for that tree.
        if (worktrees.Placed.FirstOrDefault() is { IsBare: false } named && pins?.CheckoutOf(named.Path) is { } checkout)
        {
            // Spelt as git spells the top of the tree asked from, where it is that one.
            var spelled = top is not null && FileSystem.PathContainment.AreSame(top, checkout, FileSystem.PathCase.Compared) ? top : checkout;

            return (named with { Path = spelled, Spelled = spelled }, worktrees);
        }

        var told = worktrees.Placed.FirstOrDefault() is { IsBare: false } main
            && !string.Equals(main.Path, top, StringComparison.Ordinal)
            && await IsGitDirectoryAsync(main.Path, cancellationToken).ConfigureAwait(false)
            ? await CheckoutOfAsync(directory, main, worktrees, cancellationToken).ConfigureAwait(false)
            : worktrees.Placed.FirstOrDefault();

        return told is null ? null : (told, worktrees);
    }

    /// <summary>
    /// Whether <paramref name="path"/>, as git spells a worktree it lists, is a git directory itself: git
    /// asked there names it as its own git directory, where a checkout's is the <c>.git</c> in it.
    /// <see langword="false"/> where git cannot say; refused where it answers a place no reader can tell
    /// (<see cref="Placed"/>).
    /// </summary>
    /// <remarks>
    /// Asked where the git directory is, never with <c>--is-inside-git-dir</c>: in a submodule's git
    /// directory, whose <c>core.worktree</c> names its checkout, git 2.43 answers that false and git 2.55
    /// true. <c>--absolute-git-dir</c> resolves the path as the list does, so the two compare as written.
    /// The path is named as the git directory (<see cref="NamingGitDirectory"/>): every git of the tool's takes a
    /// bare-looking one only where it is named (<see cref="GitOwnSettings.NoBareDiscovery"/>), and one made apart with
    /// <c>--separate-git-dir</c> is found by looking as no repository at all; a checkout named so is none, and refused.
    /// </remarks>
    private async Task<bool> IsGitDirectoryAsync(string path, CancellationToken cancellationToken)
    {
        var result = await RunQueryAsync(path, NamingGitDirectory(path, ["rev-parse", "--absolute-git-dir"]), cancellationToken).ConfigureAwait(false);

        // Refused, git said nothing of it: a checkout holds a .git, and of anything else no answer is made up.
        if (result.NotAsked && !_fileSystem.StandsAtNameOrUnlooked(Path.Combine(path, GitFile.Name)))
        {
            throw GitFailure.Of($"git could not tell whether '{path}' is a git directory: {result.FailureSentence}", met: result);
        }

        return result.Succeeded
            && result.OutputLines is [var gitDirectory, ..]
            && string.Equals(Placed(gitDirectory, $"for the git directory of '{path}'", GitPlaceRemedy.Moving("that git directory")), path, StringComparison.Ordinal);
    }

    /// <summary>
    /// The main worktree git named <paramref name="listed"/>, its git directory: the checkout that
    /// directory's configuration records, as a submodule's <c>core.worktree</c> does - or, where it
    /// records none, as <c>--separate-git-dir</c> leaves it, the tree at <paramref name="directory"/>
    /// where <paramref name="worktrees"/> lists it as no linked worktree. <see langword="null"/> where
    /// neither says which checkout it is.
    /// </summary>
    /// <remarks>
    /// The git directory is named (<see cref="NamingGitDirectory"/>), as <see cref="IsGitDirectoryAsync"/> names it; git
    /// asked so in it takes that directory itself for the work tree where its configuration records none, which is no
    /// checkout: an answer of the git directory is read as none recorded.
    /// </remarks>
    private async Task<GitWorktree?> CheckoutOfAsync(
        string directory,
        GitWorktree listed,
        GitWorktreeList worktrees,
        CancellationToken cancellationToken)
    {
        var recorded = await RunQueryAsync(listed.Path, NamingGitDirectory(listed.Path, ["rev-parse", "--show-toplevel"]), cancellationToken).ConfigureAwait(false);

        if (recorded.Succeeded
            && recorded.OutputLines is [var checkout, ..]
            && Placed(checkout, $"for the work tree of '{listed.Path}'", GitPlaceRemedy.Moving("that work tree")) is var placed
            && !string.Equals(placed, listed.Path, StringComparison.Ordinal))
        {
            return listed with { Path = placed, Spelled = checkout };
        }

        // git spells a worktree it lists as it spells the top of one it is asked from - each a place, for one no reader can
        // tell may be the tree asked from.
        var here = await GetRepositoryRootAsync(directory, cancellationToken).ConfigureAwait(false);

        return here is not null && !worktrees.EachPlaced().Any(worktree => !worktree.IsMain && string.Equals(worktree.Path, here, StringComparison.Ordinal))
            ? listed with { Path = here, Spelled = here }
            : null;
    }

    /// <summary>
    /// <paramref name="arguments"/> asked of <paramref name="gitDirectory"/> named as the git directory - one git listed as
    /// the main worktree of the repository it was asked in, so its own - which git takes, bare-looking or apart from its
    /// checkout, where a look for it would not (<see cref="GitOwnSettings.NoBareDiscovery"/>).
    /// </summary>
    private static IReadOnlyList<string> NamingGitDirectory(string gitDirectory, IReadOnlyList<string> arguments)
        => [$"--git-dir={gitDirectory}", .. arguments];

    public async Task<bool> IsDirtyAsync(string directory, CancellationToken cancellationToken = default)
    {
        var entries = await GetStatusAsync(directory, cancellationToken).ConfigureAwait(false);
        return entries.Count > 0;
    }

    public Task<IReadOnlyList<GitStatusEntry>> GetStatusAsync(string directory, CancellationToken cancellationToken = default)
        => StatusAsync(directory, "normal", cancellationToken);

    public Task<IReadOnlyList<GitStatusEntry>> GetStatusAsync(string directory, IReadOnlyList<string> leftOut, CancellationToken cancellationToken = default)
        => StatusAsync(directory, "normal", cancellationToken, LeftOut(directory, leftOut));

    /// <summary>
    /// The pathspecs a status question leaves each of <paramref name="leftOut"/> out by - the one spelling of that exclusion,
    /// for every status asked with what it leaves out: the whole tree, from its top, less each, which is spelt from the top of
    /// the tree with '/' between its names and taken literally, so a name is never read as magic. None where none is left out.
    /// </summary>
    /// <param name="directory">The work tree's top.</param>
    /// <param name="leftOut">Directories in it, each as this machine spells it.</param>
    private static IReadOnlyList<string> LeftOut(string directory, IReadOnlyList<string> leftOut)
    {
        ArgumentNullException.ThrowIfNull(leftOut);

        return leftOut.Count == 0
            ? []
            : [":(top)", .. leftOut.Select(each => ":(top,exclude,literal)" + PathContainment.Forward(Path.GetRelativePath(directory, each)))];
    }

    public Task<bool> IgnoresCaseAsync(string directory, CancellationToken cancellationToken = default)
        => SessionTrees.IgnoresCaseAsync(directory, _fileSystem, () => AskIgnoresCaseAsync(directory, cancellationToken));

    private async Task<bool> AskIgnoresCaseAsync(string directory, CancellationToken cancellationToken)
    {
        var result = await RunQueryAsync(directory, ["config", "--bool", "--get", "core.ignorecase"], cancellationToken).ConfigureAwait(false);

        // git answers 1 for a key that is not set: its own default, which heeds case.
        if (!result.TimedOut && result.ExitCode == 1)
        {
            return false;
        }

        Ensure(result, "read whether the repository ignores case");

        return string.Equals(result.StandardOutput.Trim(), "true", StringComparison.Ordinal);
    }

    public Task<IReadOnlyList<GitStatusEntry>> ReadStatusAsync(string directory, CancellationToken cancellationToken = default)
        => StatusAsync(directory, "all", cancellationToken);

    public Task<IReadOnlyList<GitStatusEntry>> ReadStatusAsync(string directory, IReadOnlyList<string> leftOut, CancellationToken cancellationToken = default)
        => StatusAsync(directory, "all", cancellationToken, LeftOut(directory, leftOut));

    public Task<GitStatusAtHead> GetStatusAtHeadAsync(string directory, IReadOnlyList<string> leftOut, CancellationToken cancellationToken = default)
        => StatusAtHeadAsync(directory, "normal", LeftOut(directory, leftOut), cancellationToken);

    public Task<GitStatusAtHead> ReadStatusAtHeadAsync(string directory, CancellationToken cancellationToken = default)
        => StatusAtHeadAsync(directory, "all", [], cancellationToken);

    public Task<GitStatusAtHead> ReadStatusAtHeadAsync(string directory, IReadOnlyList<string> leftOut, CancellationToken cancellationToken = default)
        => StatusAtHeadAsync(directory, "all", LeftOut(directory, leftOut), cancellationToken);

    public async Task<IReadOnlySet<string>> ListChangedSinceAsync(string directory, string commit, CancellationToken cancellationToken = default)
        => GitName.PathsOf(await ListNamesChangedSinceAsync(directory, commit, cancellationToken).ConfigureAwait(false));

    public async Task<IReadOnlyList<GitName>> ListNamesChangedSinceAsync(string directory, string commit, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);

        // git diff against the commit compares the way git status does: the index's record of a file whose stat is clean,
        // and otherwise the file through the clean filters and the line-ending rules that read the index, so a file only
        // checked out with other line endings is no change; and its mode, where core.filemode trusts one. Without git's
        // optional locks, the index it refreshes to answer is never written. Untracked files are not listed.
        return await ChangedNamesAsync(directory, [commit], $"read what the work tree changes since {commit}", cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<GitName>> ListNamesChangedBetweenAsync(string directory, string from, string to, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(from);
        ArgumentException.ThrowIfNullOrWhiteSpace(to);

        return await ChangedNamesAsync(directory, [from, to], $"read what changed between {from} and {to}", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The names <c>git diff --name-only</c> gives against <paramref name="commits"/> - the work tree against one, or two
    /// commits against each other - each as git holds it: a rename as its two names, as configuration may otherwise pair
    /// them, and a submodule whose commit moved whatever configuration hides, told by its commit alone
    /// (<see cref="GitOwnSettings.SubmoduleCommits"/>).
    /// </summary>
    private async Task<IReadOnlyList<GitName>> ChangedNamesAsync(string directory, IReadOnlyList<string> commits, string doing, CancellationToken cancellationToken)
    {
        var result = await RunForBytesAsync(
            directory,
            ["--no-optional-locks", "diff", "--name-only", "-z", "--no-renames", GitOwnSettings.SubmoduleCommits, .. commits, "--"],
            cancellationToken).ConfigureAwait(false);

        Ensure(result, doing);

        return [.. Records(result.StandardOutput).Select(GitName.FromBytes)];
    }

    /// <summary>
    /// The one status question, with the untracked files named as <paramref name="untracked"/> says: <c>normal</c> names an
    /// untracked directory as one entry, <c>all</c> names each file in one, git's ignore rules followed - which a walk of
    /// the directory would not follow.
    /// </summary>
    /// <remarks>
    /// Asked with <c>-z</c> and read as bytes, so no path is quoted or mangled and a name that is not UTF-8 is kept as git
    /// holds it. Untracked files and submodules are asked for explicitly, because configuration can hide both: under
    /// status.showUntrackedFiles=no a new file is not listed at all, and the tree reads as clean to a caller about to
    /// discard it. A submodule is told by its commit alone (<see cref="GitOwnSettings.SubmoduleCommits"/>): one added,
    /// removed or moved to another commit is listed, and its own work tree is never asked about, which would run its own
    /// configuration. <c>--no-optional-locks</c> keeps the question from writing anything: status otherwise refreshes the
    /// index and writes it back whenever it can take the lock.
    /// <para>
    /// An untracked file that is a tracked one the disk spells otherwise is not listed, save the names
    /// <see cref="IndexedInAnotherCaseAsync"/> keeps:
    /// where a directory finds a name in any case and core.ignorecase says the repository does not, git lists such a file
    /// twice, changed under the index's name and untracked under the disk's. Measured: a write put in place over such a
    /// file keeps the old spelling on macOS and takes the new one on Windows, so a fold of the one file wrote it, then
    /// stopped part way at its other name.
    /// </para>
    /// <para>
    /// Asked with <paramref name="pathspecs"/>, it lists what they take alone; none, the whole tree.
    /// </para>
    /// </remarks>
    private async Task<IReadOnlyList<GitStatusEntry>> StatusAsync(string directory, string untracked, CancellationToken cancellationToken, IReadOnlyList<string>? pathspecs = null)
    {
        var result = await RunForBytesAsync(
            directory,
            ["--no-optional-locks", "status", "--porcelain", "-z", $"--untracked-files={untracked}", GitOwnSettings.SubmoduleCommits, .. pathspecs is { Count: > 0 } ? ["--", .. pathspecs] : (IEnumerable<string>)[]],
            cancellationToken).ConfigureAwait(false);

        // An empty list must mean "nothing changed", never "the question failed": a caller reads it as a clean tree and
        // proceeds over uncommitted work.
        Ensure(result, "read the repository status");

        return await SpeltAsIndexedAsync(directory, WithoutTemporariesGone(directory, ParseStatus(result.StandardOutput), Untracked), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The status question of <see cref="StatusAsync"/>, asked in the form that names the commit HEAD names beside the
    /// changes (<c>--porcelain=v2 --branch</c>), and answered as the other form answers it: the same entries, in the same
    /// order. How far the branch is from the one it tracks is not counted, which would walk both histories.
    /// </summary>
    private async Task<GitStatusAtHead> StatusAtHeadAsync(string directory, string untracked, IReadOnlyList<string> pathspecs, CancellationToken cancellationToken)
    {
        var result = await RunForBytesAsync(
            directory,
            [NoOptionalLocks, .. StatusNamingHead, $"--untracked-files={untracked}", GitOwnSettings.SubmoduleCommits, .. pathspecs.Count > 0 ? ["--", .. pathspecs] : (IEnumerable<string>)[]],
            cancellationToken).ConfigureAwait(false);

        const string What = "read the repository status";
        Ensure(result, What);

        var records = RecordsAtHead(result.StandardOutput, What, out var head);

        return new GitStatusAtHead(await SpeltAsIndexedAsync(directory, WithoutTemporariesGone(directory, ParseStatusOfHead(records), Untracked), cancellationToken).ConfigureAwait(false), head);
    }

    /// <summary>The file <paramref name="entry"/> names where it is an untracked one; null for any other change.</summary>
    private static GitName? Untracked(GitStatusEntry entry) => entry is { Index: '?', WorkTree: '?' } ? entry.Path : null;

    /// <summary>
    /// <paramref name="listed"/>, as git listed them in <paramref name="directory"/>, less each untracked file that has the name
    /// of a whole write's temporary (<see cref="TemporaryBeside.Is"/>) and is gone since: git met it while the write was under
    /// way, and it is no work of anyone's - no change to tell, no file to hand on, and no fault that it cannot be read. init's
    /// managed block keeps every such name out of a listing (<see cref="TemporaryBeside.IgnoreRule"/>); this is for a tree whose
    /// block an earlier release wrote. One that still stands, or that cannot be looked at, is told as any other file is: a
    /// person's, or one a killed process left. git names each path from its tree's top, so one asked of a directory below
    /// it is told as git lists it.
    /// </summary>
    /// <param name="directory">The directory git was asked in.</param>
    /// <param name="listed">What it listed.</param>
    /// <param name="untracked">The file one of them names where it is untracked; null for any other.</param>
    private List<T> WithoutTemporariesGone<T>(string directory, List<T> listed, Func<T, GitName?> untracked)
    {
        var gone = new HashSet<int>();

        for (var index = 0; index < listed.Count; index++)
        {
            Work.Step();

            if (untracked(listed[index]) is { IsUtf8: true } path
                && TemporaryBeside.Is(path.Text)
                && !_fileSystem.StandsAtNameOrUnlooked(Path.Combine(directory, path.Text)))
            {
                gone.Add(index);
            }
        }

        return gone.Count == 0 || _fileSystem.KindAtNameOrUnlooked(Path.Combine(directory, ".git")) is null or PathKind.None
            ? listed
            : [.. listed.Where((_, index) => !gone.Contains(index))];
    }

    /// <summary><paramref name="entries"/>, as git listed them, less each untracked file that is a tracked one the disk spells otherwise (<see cref="IndexedInAnotherCaseAsync"/>).</summary>
    private async Task<IReadOnlyList<GitStatusEntry>> SpeltAsIndexedAsync(string directory, List<GitStatusEntry> entries, CancellationToken cancellationToken)
    {
        var indexed = await IndexedInAnotherCaseAsync(
                directory,
                [.. entries.Where(entry => entry is { Index: '?', WorkTree: '?', Path.IsUtf8: true }).Select(entry => entry.Path.Text)],
                cancellationToken)
            .ConfigureAwait(false);

        return indexed.Count == 0
            ? entries
            : [.. entries.Where(entry => entry is not { Index: '?', WorkTree: '?', Path.IsUtf8: true } || !indexed.Contains(entry.Path.Text))];
    }

    public async Task<IReadOnlySet<string>> IndexedInAnotherCaseAsync(
        string directory,
        IReadOnlyCollection<string> untracked,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(untracked);

        var indexed = new HashSet<string>(StringComparer.Ordinal);

        // A directory git names as one untracked entry may hold a new file beside the tracked one, so it stays listed.
        var files = untracked.Where(path => !path.EndsWith('/')).ToList();

        // Where the repository says it ignores case, git already finds an untracked name in the index in any case; and where no directory finds a name of
        // theirs in another case, as on most Linux disks, none is another's, and git is asked nothing.
        if (files.Count == 0 || !FoundInAnotherCase(directory, files) || await IgnoresCaseAsync(directory, cancellationToken).ConfigureAwait(false))
        {
            return indexed;
        }

        // The whole index, by the names git keeps from the top of the tree, as status names every path.
        var result = await RunForBytesAsync(directory, ["ls-files", "-z", "--cached", "--full-name", "--", ":/"], cancellationToken).ConfigureAwait(false);

        Ensure(result, "read the index");

        var held = Records(result.StandardOutput)
            .Select(GitName.FromBytes)
            .Where(name => name.IsUtf8)
            .Select(name => name.Text)
            .ToLookup(name => name, StringComparer.OrdinalIgnoreCase);

        if (!files.Any(file => held[file].Any(spelling => spelling != file)))
        {
            return indexed;
        }

        var top = await GetRepositoryRootAsync(directory, cancellationToken).ConfigureAwait(false) ?? directory;

        // Decided file by file, as each directory compares names: a tree may hold a directory that tells names apart
        // below one that does not, and the other way round.
        indexed.UnionWith(files.Where(file => held[file].Any(spelling => spelling != file && SameFileInAnotherCase(_fileSystem, top, file, spelling))));
        return indexed;
    }

    /// <summary>
    /// Whether anything stands, on the way to one of <paramref name="files"/> or at it, by its name in another case, without which none can be a file the index
    /// spells otherwise (<see cref="SameFileInAnotherCase"/>). True where that cannot be told, and where <paramref name="directory"/> is no top of a tree, from
    /// which git gives each path. Each name of each directory is looked at once.
    /// </summary>
    private bool FoundInAnotherCase(string directory, List<string> files)
    {
        var looked = new HashSet<string>(StringComparer.Ordinal);

        try
        {
            if (_fileSystem.KindAtName(Path.Combine(directory, ".git")) == PathKind.None)
            {
                return true;
            }

            foreach (var file in files)
            {
                // From the file up, until what was looked at already.
                for (var at = file; at.Length > 0 && looked.Add(at); at = at.LastIndexOf('/') is > 0 and var slash ? at[..slash] : string.Empty)
                {
                    Work.Step();

                    if (PathCase.OtherCase(at[(at.LastIndexOf('/') + 1)..]) is { } other
                        && _fileSystem.KindOf(Path.Combine(directory, at[..(at.LastIndexOf('/') + 1)], other)) != PathKind.None)
                    {
                        return true;
                    }
                }
            }

            return false;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return true;
        }
    }

    /// <summary>
    /// Whether <paramref name="untracked"/> and <paramref name="indexed"/>, two paths from the top of the tree at
    /// <paramref name="top"/> that differ in case alone, name one entry on disk: at each part where they differ, the
    /// directory holding it lists the untracked spelling and not the index's, finds the untracked name in another case it
    /// does not list - so it does not tell names apart by case, and holds no other spelling of it - and reaches something
    /// by the index's spelling. False where a directory tells names apart, the tracked file and the untracked one two files
    /// of it, or reaches nothing by the index's spelling, a tracked file deleted beside a new one; where a directory
    /// cannot be listed; and where a part the two spell differently holds a character outside ASCII: macOS may keep such a
    /// name composed otherwise in Unicode than git gives it, finding it either way, and this build reads names as the
    /// invariant culture does, which composes nothing, so it cannot tell whether two such spellings are one entry. The
    /// untracked name is then kept, never taken for a file the index holds.
    /// </summary>
    /// <param name="fileSystem">The file system to ask.</param>
    /// <param name="top">The top of the tree.</param>
    /// <param name="untracked">The path git status called untracked, as the disk spells it, with forward separators.</param>
    /// <param name="indexed">The path the index holds, with forward separators.</param>
    internal static bool SameFileInAnotherCase(IFileSystem fileSystem, string top, string untracked, string indexed)
    {
        var onDisk = untracked.Split('/');
        var inIndex = indexed.Split('/');

        if (onDisk.Length != inIndex.Length)
        {
            return false;
        }

        try
        {
            var directory = top;

            for (var index = 0; index < onDisk.Length; index++)
            {
                if (onDisk[index] != inIndex[index])
                {
                    if (!Ascii.IsValid(onDisk[index]) || !Ascii.IsValid(inIndex[index]))
                    {
                        return false;
                    }

                    var listed = fileSystem.EnumerateDirectories(directory)
                        .Concat(fileSystem.EnumerateFiles(directory, recursive: false))
                        .Select(Path.GetFileName)
                        .ToHashSet(StringComparer.Ordinal);

                    if (!listed.Contains(onDisk[index])
                        || listed.Contains(inIndex[index])
                        || PathCase.OtherCase(onDisk[index]) is not { } probe
                        || listed.Contains(probe)
                        || fileSystem.KindOf(Path.Combine(directory, probe)) == PathKind.None
                        || fileSystem.KindOf(Path.Combine(directory, inIndex[index])) == PathKind.None)
                    {
                        return false;
                    }
                }

                directory = Path.Combine(directory, onDisk[index]);
            }

            return true;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }
    }

    public async Task<IReadOnlyDictionary<string, GitHeld>> HeldAtAsync(
        string directory,
        string commit,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);
        ArgumentNullException.ThrowIfNull(paths);

        var held = new Dictionary<string, GitHeld>(StringComparer.Ordinal);

        if (paths.Count == 0)
        {
            return held;
        }

        // A line break cannot travel as a line of git's batch input, so such a path is answered from the commit's
        // listing instead, as reading files at a commit does.
        var tree = paths.Any(HoldsLineBreak) ? await ListTreeAsync(directory, commit, cancellationToken).ConfigureAwait(false) : null;
        var asked = paths.Where(path => !HoldsLineBreak(path)).Distinct(StringComparer.Ordinal).ToList();

        var objects = await ObjectsAtAsync(directory, [.. asked.Select(path => (commit, path))], commit, $"which files {commit} holds", "which files it holds", cancellationToken)
            .ConfigureAwait(false);
        var unanswered = new List<string>();

        for (var index = 0; index < asked.Count; index++)
        {
            held[asked[index]] = objects[index] switch
            {
                ("blob", var id) => GitHeld.File(id),
                ("tree", _) => GitHeld.Directory,
                _ => Unanswered(asked[index]),
            };
        }

        // What git did not answer as a file or a directory is a submodule's entry, or a path the commit does not hold. An
        // entry is answered as the commit it names where this repository holds that commit; where it does not, as missing
        // by git 2.43, which Ubuntu 24.04 ships, as the path is, and as a submodule by later versions. The commit's listing
        // tells them apart on every version, and names the commit an entry does.
        if (unanswered.Count > 0)
        {
            tree ??= await ListTreeAsync(directory, commit, cancellationToken).ConfigureAwait(false);
            var unread = unanswered.ToHashSet(StringComparer.Ordinal);

            foreach (var entry in tree.Where(entry => entry.Type == "commit" && entry.Name.IsUtf8 && unread.Contains(entry.Name.Text)))
            {
                held[entry.Name.Text] = GitHeld.Submodule(entry.ObjectId);
            }

            await RefuseListedButUnreadAsync(directory, commit, unanswered, FilesIn(tree), cancellationToken).ConfigureAwait(false);
        }

        foreach (var path in paths.Where(HoldsLineBreak))
        {
            // The listing names files and submodules; a directory is what holds a name below it.
            held[path] = tree!.FirstOrDefault(entry => entry.Name.IsUtf8 && entry.Name.Text == path) is { } entry
                ? entry.IsFile ? GitHeld.File(entry.ObjectId) : GitHeld.Submodule(entry.ObjectId)
                : tree!.Any(entry => entry.Name.IsUtf8 && entry.Name.Text.StartsWith(path + "/", StringComparison.Ordinal)) ? GitHeld.Directory : GitHeld.Nothing;
        }

        return held;

        GitHeld Unanswered(string path)
        {
            unanswered.Add(path);
            return GitHeld.Nothing;
        }
    }

    /// <summary>
    /// The object each commit of <paramref name="pairs"/> holds at its path - its type and id - asked of one git process,
    /// or null where the commit holds none there. Each commit is asked about first, in the same process: git answers
    /// "missing" for a commit it cannot read exactly as it does for a path the commit does not hold, and an unreadable
    /// commit passed off as absent files would let a fold take every file for one the agent added.
    /// </summary>
    /// <param name="directory">Where git is asked.</param>
    /// <param name="pairs">Each commit and path asked about, neither holding a line break.</param>
    /// <param name="about">What was asked about, as a refusal names it: a commit, or how many.</param>
    /// <param name="unknown">What could not be read where git fails, to follow "read".</param>
    /// <param name="untold">What cannot be told where git answers other than it was asked, to end a sentence after <paramref name="about"/>.</param>
    /// <param name="cancellationToken">Cancels git.</param>
    /// <exception cref="HarnessException">git could not answer, answered other than it was asked, or cannot read one of the commits.</exception>
    private async Task<IReadOnlyList<(string Type, string Id)?>> ObjectsAtAsync(
        string directory,
        IReadOnlyList<(string Commit, string Path)> pairs,
        string about,
        string unknown,
        string untold,
        CancellationToken cancellationToken)
    {
        var commits = pairs.Select(pair => pair.Commit).Distinct(StringComparer.Ordinal).ToList();
        var input = new StringBuilder();

        foreach (var commit in commits)
        {
            input.Append(commit).Append("^{commit}\n");
        }

        foreach (var (commit, path) in pairs)
        {
            input.Append(commit).Append(':').Append(path).Append('\n');
        }

        var result = await RunCoreAsync(
                directory,
                ["cat-file", "--batch-check=%(objecttype) %(objectname)"],
                echoOutput: false,
                indexFile: null,
                input.ToString(),
                cancellationToken)
            .ConfigureAwait(false);

        Ensure(result, $"read {unknown}");

        var lines = result.OutputLines;

        if (lines.Count != commits.Count + pairs.Count)
        {
            throw GitFailure.Of(
                $"git answered {ReportText.Counted(lines.Count, "line")} for the {commits.Count + pairs.Count} it was asked about {about}, so {untold} cannot be told.");
        }

        for (var at = 0; at < commits.Count; at++)
        {
            if (!lines[at].StartsWith("commit ", StringComparison.Ordinal))
            {
                throw GitFailure.Of($"git cannot read commit {commits[at]}, so {untold} cannot be told: {lines[at]}");
            }
        }

        // An answer is the object's type and id; anything else is git's word that the commit holds nothing there.
        return [.. lines.Skip(commits.Count).Select(line => line.Split(' ') is [var type and ("blob" or "tree" or "commit" or "tag"), var id] ? (type, id) : ((string Type, string Id)?)null)];
    }

    public async Task<GitWorktreeList> ListWorktreesAsync(
        string directory,
        CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(
            directory,
            ["worktree", "list", "--porcelain"],
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (result.WorktreesUntold)
        {
            throw GitFailure.Of($"Could not list the worktrees: {result.FailureSentence}", worktreesUntold: true, met: result);
        }

        // Reporting an empty list would read as "this repository has no worktrees",
        // which is a different answer from "I could not find out".
        Ensure(result, "list the worktrees");

        return ParseWorktrees(result.StandardOutput, directory);
    }

    public async Task<GitLocation?> GetLocationAsync(
        string directory,
        CancellationToken cancellationToken = default)
    {
        var result = await RunQueryAsync(
            directory,
            LocationAsked,
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            EnsureNotAnError(result, directory);
            return null;
        }

        // Read by position: at the root of a work tree the prefix is an empty line, and
        // dropping empty lines would take the git directory for the prefix.
        if (GitLines.Of(result.StandardOutput) is not [var prefix, { Length: > 0 } gitDirectory, ..])
        {
            throw GitFailure.Of(
                $"git did not report where '{directory}' sits in its repository.");
        }

        return LocationOf(directory, prefix, gitDirectory);
    }

    public async Task<(GitLocation? Location, string? Head)> GetLocationAtHeadAsync(string directory, CancellationToken cancellationToken = default)
    {
        var result = await RunQueryAsync(directory, [.. LocationAsked, "HEAD^{commit}"], cancellationToken).ConfigureAwait(false);

        if (result.Succeeded && GitLines.Of(result.StandardOutput) is [var prefix, { Length: > 0 } gitDirectory, var head] && GitObjectId.IsWhole(head))
        {
            return (LocationOf(directory, prefix, gitDirectory), head);
        }

        // git ends the whole question where HEAD names no commit yet, or the directory is in no repository: each is asked
        // alone, and answers or fails in its own words.
        return (await GetLocationAsync(directory, cancellationToken).ConfigureAwait(false), await ResolveCommitAsync(directory, "HEAD", cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Where <paramref name="directory"/> sits in its repository, with where git keeps its index, of one git; each asked alone, and answered or failing in its
    /// own words, where git does not answer both - the index then not asked for, and null.
    /// </summary>
    private async Task<(GitLocation? Location, string? Index)> LocationAndIndexAsync(string directory, CancellationToken cancellationToken)
    {
        var result = await RunQueryAsync(directory, [.. LocationAsked, "--git-path", "index"], cancellationToken).ConfigureAwait(false);

        return result.Succeeded && GitLines.Of(result.StandardOutput) is [var prefix, { Length: > 0 } gitDirectory, { Length: > 0 } index]
            ? (LocationOf(directory, prefix, gitDirectory), Placed(index, $"for where it keeps index in '{directory}'", GitPlaceRemedy.Moving("that git directory"), directory: false, from: directory))
            : (await GetLocationAsync(directory, cancellationToken).ConfigureAwait(false), null);
    }

    /// <summary>The question of where a directory sits in its repository, and its git directory.</summary>
    private static readonly string[] LocationAsked = ["rev-parse", "--show-prefix", "--absolute-git-dir"];

    /// <summary>The location git printed of <paramref name="directory"/>, its git directory made whole.</summary>
    private static GitLocation LocationOf(string directory, string prefix, string gitDirectory)
        => new(prefix, Placed(gitDirectory, $"for the git directory of '{directory}'", GitPlaceRemedy.Moving("that git directory")));

    public async Task IndexExactlyAsync(
        string directory,
        IReadOnlyCollection<string> paths,
        IReadOnlySet<string> executable,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<string, string>? submodules = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(executable);

        // Its own index and no other. A directory inside another repository's work tree is part of that
        // repository: staging there puts these files into a history that is not theirs, and takes out
        // whatever that repository tracks below the directory.
        var (location, index) = await LocationAndIndexAsync(directory, cancellationToken).ConfigureAwait(false);

        if (location is not { Prefix.Length: 0 })
        {
            throw GitFailure.Of(
                $"'{directory}' is not the top of a git repository of its own, so nothing was staged there: git "
                + "finds it inside another repository's work tree, or in none, and staging would write that "
                + "repository's index.");
        }

        index ??= await GetIndexFileAsync(directory, cancellationToken).ConfigureAwait(false);
        var staging = index + GitLockFile.StagingSuffix;
        var name = Path.GetFileName(index);

        // A lock on the index a sync of this tool's own left between the two renames of git's lock protocol - provably its
        // own, by the record it wrote first - is let go before anything is built; every other lock is a git's that may still
        // run, met as the index is put in place (GitLockFile).
        try
        {
            using var held = IndexDirectory(directory, index);
            GitLockFile.LetGoOwnLeft(held, name);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"The lock on '{index}' a staging that stopped part way left could not be let go: {why}");
        }

        // What a stopped sync left of its own staging, removed through the index's directory held - never through a link
        // the work put on the way to it.
        foreach (var left in new[] { staging, staging + ".lock" })
        {
            try
            {
                using var held = IndexDirectory(directory, index);

                if (held.KindOf(Path.GetFileName(left)) is PathKind.File)
                {
                    held.DeleteFile(Path.GetFileName(left));
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw KnownCauses.UnplacedInOtherWords(ex, why => $"'{left}', left by a staging that stopped part way, could not be removed: {why}");
            }
        }

        List<string> named = [.. paths.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        var there = SideBySide.Each(named, path => _fileSystem.IsFileOrRaise(Path.Combine(directory, path)), cancellationToken);
        var wanted = named.Where((_, at) => there[at]).ToList();

        // Each file's bytes as they stand, through no filter and no line-ending conversion. Staging a file runs it
        // through the filters and conversions the repository's attributes name, under whatever git configuration the
        // machine has, and a filter that fails fails the whole staging: a host that set Git LFS up where a
        // non-interactive shell cannot find it, or one that refuses a line ending conversion it cannot undo, then
        // failed every sync. Nothing here needs what a filter makes of a file: the index names the files a tree holds,
        // and a build reads each one's bytes itself.
        // What the index lists already is told in this process, and git reads, and writes an object of, each other file alone.
        var listed = await ListedAsync(directory, index, cancellationToken).ConfigureAwait(false);
        var ids = await StandingIdsAsync(directory, wanted, listed, cancellationToken).ConfigureAwait(false);
        var trusts = await TrustsExecutableAsync(directory, cancellationToken).ConfigureAwait(false);

        var entries = new List<(string Mode, string Id, string Path)>(wanted.Count);

        for (var at = 0; at < wanted.Count; at++)
        {
            var runs = trusts ? _filePermissions.IsRecordedExecutable(Path.Combine(directory, wanted[at])) : executable.Contains(wanted[at]);

            entries.Add((runs ? GitEntry.ExecutableMode : GitEntry.FileMode, ids[at], wanted[at]));
        }

        // A submodule as git records one: the commit it is at, whatever its own repository holds.
        foreach (var (path, commit) in (submodules ?? new Dictionary<string, string>()).OrderBy(each => each.Key, StringComparer.Ordinal))
        {
            entries.Add((GitEntry.SubmoduleMode, GitObjectId.Require(commit, "recorded as a submodule's"), path));
        }

        // One that holds this already stays as it is, with what git has written in it of each file's standing since: built afresh, every git
        // after it reads each file of the tree again to see that it did not change.
        if (entries.Count > 0 && HoldsExactly(listed, entries))
        {
            return;
        }

        // Built afresh in an index of this tool's own, and put in place whole. Staging into the index git
        // reads took its lock, and a sync stopped part way - a dropped connection kills git where it
        // stands - left that lock behind for good: every sync after it that changed a file failed. What is
        // left of this one is removed above, and what git reads is only ever a finished index.
        var emptied = await RunWithIndexAsync(directory, staging, ["read-tree", "--empty"], null, cancellationToken)
            .ConfigureAwait(false);

        Ensure(emptied, "start the index afresh");

        if (entries.Count > 0)
        {
            // The paths travel on standard input, NUL-separated, so no list of them outgrows a command
            // line and no name is read as an option or a pathspec.
            var lines = new StringBuilder();

            foreach (var (mode, id, path) in entries)
            {
                lines.Append(mode).Append(' ').Append(id).Append(" 0\t").Append(path).Append('\0');
            }

            var written = await RunWithIndexAsync(
                    directory,
                    staging,
                    ["update-index", "-z", "--index-info"],
                    lines.ToString(),
                    cancellationToken)
                .ConfigureAwait(false);

            Ensure(written, "write the index");
        }

        // Put in place by git's own lock protocol, through the index's directory held, never by the path alone (GitLockFile).
        // Where the tree is one an isolated agent works over, git wrote the staging in the mirror, and the way back carried it
        // in.
        try
        {
            using var held = IndexDirectory(directory, index);
            GitLockFile.Put(held, index, remove: false, directory, $"The index built for '{directory}' could not replace '{index}'", "the index's");
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"The index built for '{directory}' could not replace '{index}': {why}");
        }
    }

    /// <summary>
    /// What <paramref name="index"/>, that of the repository at <paramref name="directory"/>, lists. Null where it cannot be read: one that is damaged, or no
    /// ordinary file, holds nothing, and is built afresh.
    /// </summary>
    /// <remarks>
    /// What works in a copy may write its git directory, and git waits for ever on a pipe put where it reads: git is given a copy of the index this tool
    /// read itself, which refuses what is no ordinary file before it opens it. A split index has git read a second file beside it, so one with such a file - by any case of its name, which
    /// a file system may take for the one git asks for - is no index of this tool's making, and is not read at all.
    /// </remarks>
    private async Task<List<GitIndexEntry>?> ListedAsync(string directory, string index, CancellationToken cancellationToken)
    {
        string? read = null;

        try
        {
            using (var held = IndexDirectory(directory, index))
            {
                if (held.Entries().Any(entry => entry.Told && entry.Name.StartsWith("sharedindex.", StringComparison.OrdinalIgnoreCase)))
                {
                    return null;
                }

                using var from = held.OpenRead(Path.GetFileName(index));
                read = _fileSystem.CopyToTemporaryFile(from);
            }

            var result = await RunCoreAsync(directory, Listing(IndexListed, paths: null), echoOutput: false, read, standardInput: null, cancellationToken, Encoding.Latin1).ConfigureAwait(false);

            return result.Succeeded ? IndexOf(result.StandardOutput) : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
        finally
        {
            if (read is not null)
            {
                _ = Discard(() => _fileSystem.DeleteFile(read));
            }
        }
    }

    /// <summary>
    /// The object each of <paramref name="files"/> holds as its bytes stand, in the same order: the one <paramref name="listed"/>
    /// names of it, where its bytes, read here, are those, and the one git reads and writes of it otherwise.
    /// </summary>
    /// <param name="directory">The repository's top.</param>
    /// <param name="files">The files, by their paths from it.</param>
    /// <param name="listed">What its index lists; null where that cannot be read.</param>
    /// <param name="cancellationToken">Stops the readings.</param>
    private async Task<string[]> StandingIdsAsync(string directory, List<string> files, List<GitIndexEntry>? listed, CancellationToken cancellationToken)
    {
        var known = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var entry in listed ?? [])
        {
            if (entry is { Stage: 0, Name.IsUtf8: true, Mode: GitEntry.FileMode or GitEntry.ExecutableMode })
            {
                known[entry.Path] = entry.ObjectId;
            }
        }

        var ids = SideBySide.Each(files, file => known.TryGetValue(file, out var id) && Holds(Path.Combine(directory, file), id) ? id : null, cancellationToken);
        var others = Enumerable.Range(0, files.Count).Where(at => ids[at] is null).ToList();

        if (others.Count > 0)
        {
            var read = await HashAsync(directory, [.. others.Select(at => files[at])], new Hashing(Written: true, Filtered: false), "read what the tree holds", cancellationToken).ConfigureAwait(false);

            for (var at = 0; at < others.Count; at++)
            {
                ids[others[at]] = read[at];
            }
        }

        return [.. ids.Select(id => id!)];

        // One that cannot be read here is git's to read, and to say why it cannot.
        bool Holds(string file, string id)
        {
            try
            {
                using var stream = _fileSystem.OpenRead(file);

                return GitBlobId.Of(stream, id, cancellationToken) == id;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="listed"/>, what an index lists, is <paramref name="entries"/> and nothing else: each by its name, its mode and its
    /// object, in no conflict and with no mark that hides an edit. Never where git could not read it.
    /// </summary>
    private static bool HoldsExactly(List<GitIndexEntry>? listed, List<(string Mode, string Id, string Path)> entries)
    {
        if (listed is null || listed.Count != entries.Count)
        {
            return false;
        }

        // As many, each of the index at a name of its own and among these: none of these is missing there.
        var wanted = entries.ToDictionary(entry => entry.Path, entry => (entry.Mode, entry.Id), StringComparer.Ordinal);

        return listed.TrueForAll(entry => entry is { Tag: 'H', Stage: 0, Name.IsUtf8: true }
            && wanted.TryGetValue(entry.Path, out var it)
            && it == (entry.Mode, entry.ObjectId));
    }

    /// <summary>
    /// The directory <paramref name="index"/> of the repository at <paramref name="directory"/> is in, held by its handle from
    /// the repository's top where it is below it - its <c>.git</c> a link refused where the work writes the tree, and followed
    /// where none does (<see cref="GitDirectoryFiles"/>) - and from itself where it is elsewhere, a linked worktree's: where
    /// the tool itself writes the files of an index.
    /// </summary>
    private HeldDirectory IndexDirectory(string directory, string index) => GitDirectoryFiles.Held(_fileSystem, directory, index, WorkWrites);

    /// <inheritdoc/>
    GitDirectoryPins? IGitClient.Pins => pins;

    /// <summary>
    /// Whether any live launch's work may write <paramref name="place"/>, as the pins answer it (<see cref="GitDirectoryPins.WorkWrites"/>):
    /// none this client knows of where it keeps no pins.
    /// </summary>
    private bool WorkWrites(string place) => GitDirectoryPins.WorkWritesOf(pins, place);

    public async Task CheckOutAtAsync(string directory, string commit, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);
        ArgumentNullException.ThrowIfNull(paths);

        if (paths.Count == 0)
        {
            return;
        }

        // The paths travel on standard input, NUL-separated, so no list of them outgrows a command line, and each is read
        // literally: a name holding a wildcard or a colon never matches another path than its own.
        var result = await RunCoreAsync(
                directory,
                ["--literal-pathspecs", "checkout", "--no-overlay", "--quiet", commit, "--pathspec-from-file=-", "--pathspec-file-nul"],
                echoOutput: false,
                indexFile: null,
                string.Join('\0', paths),
                cancellationToken)
            .ConfigureAwait(false);

        Ensure(result, $"write what {commit} holds into '{directory}'");
    }

    public async Task<IReadOnlySet<string>> ListHeldAsAtAsync(
        string directory,
        string commit,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);
        ArgumentNullException.ThrowIfNull(paths);

        var asked = paths.ToHashSet(StringComparer.Ordinal);
        var files = asked.Count == 0
            ? []
            : (await ListTreeAsync(directory, commit, cancellationToken).ConfigureAwait(false))
                .Where(entry => entry.IsFile && entry.Name.IsUtf8 && asked.Contains(entry.Name.Text))
                .ToList();

        if (files.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        // An index of this question's own, holding the commit's entry for each file asked about and nothing else: git then
        // compares each with the work tree as it would once the work tree's index held it, whatever that index holds now -
        // nothing, for a file never added. Its own name, so two questions at once never share one.
        var index = Path.Combine(_fileSystem.TemporaryDirectory, $"dssharness-index-{Guid.NewGuid():N}");

        try
        {
            var entries = new StringBuilder();

            foreach (var file in files)
            {
                entries.Append(file.Mode).Append(' ').Append(file.ObjectId).Append(" 0\t").Append(file.Name.Text).Append('\0');
            }

            // --no-split-index writes it whole: a split index would otherwise be written as a new shared index file in the
            // work tree's git directory.
            var written = await RunWithIndexAsync(
                    directory,
                    index,
                    ["update-index", "--no-split-index", "-z", "--index-info"],
                    entries.ToString(),
                    cancellationToken)
                .ConfigureAwait(false);

            Ensure(written, $"write an index to compare the work tree with {commit}");

            // The diff git status makes, not diff-files: an entry with no record of its file's stat is then read and
            // compared, through the clean filters and the line-ending rules, and never listed for its stat alone.
            var differing = await RunCoreAsync(
                    directory,
                    ["--no-optional-locks", "diff", "--name-only", "-z", "--no-renames", GitOwnSettings.SubmoduleCommits, "--"],
                    echoOutput: false,
                    index,
                    standardInput: null,
                    cancellationToken,
                    Encoding.Latin1)
                .ConfigureAwait(false);

            Ensure(differing, $"compare the work tree with {commit}");

            var changed = GitName.PathsOf([.. Records(differing.StandardOutput).Select(GitName.FromBytes)]);

            return files.Select(file => file.Name.Text).Where(path => !changed.Contains(path)).ToHashSet(StringComparer.Ordinal);
        }
        finally
        {
            // Never said: their names are this question's alone, nothing reads them again, and the system clears its own
            // temporary directory - said, a removal would read as the comparison failing.
            _ = Discard(() => _fileSystem.DeleteFile(index));
            _ = Discard(() => _fileSystem.DeleteFile(index + ".lock"));
        }
    }

    /// <summary>
    /// The one removal of a file of the git client's own that never raises - one of a question's own, a lock or a record a
    /// write of git's lock protocol took (<see cref="GitLockFile"/>), a copy of an index staged into: <paramref name="removal"/>
    /// done, and why it could not be answered, a file failure's words; a caller that does not say it says why it may not.
    /// </summary>
    /// <param name="removal">Removes the file: a removal of a file not there does nothing.</param>
    /// <returns>Why it could not be removed, or <see langword="null"/> where it was, or was not there.</returns>
    /// <remarks>
    /// Never a removal that raises: raised from a <see langword="finally"/> or a <see langword="catch"/>, it would take the
    /// place of whatever the work itself had failed with - git's own words for why a comparison could not be made, a stop -
    /// and fail work that had been done.
    /// </remarks>
    internal static string? Discard(Action removal)
    {
        ArgumentNullException.ThrowIfNull(removal);

        try
        {
            removal();
            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return ex.Message.TrimEnd('.');
        }
    }

    public async Task ResetToAsync(string directory, string commit, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);

        var result = await RunCoreAsync(directory, ["reset", "--mixed", "--quiet", commit, "--"], echoOutput: false, cancellationToken).ConfigureAwait(false);

        Ensure(result, $"move '{directory}' to {commit}");
    }

    /// <summary>How <c>git hash-object</c> is asked to read files: what differs between its callers.</summary>
    /// <param name="Written">Whether each object is written: into <paramref name="Store"/> where one is given, into the repository otherwise.</param>
    /// <param name="Filtered">
    /// Whether each file is read through the clean filters and the line-ending rules of a path, its own or
    /// <paramref name="AsPath"/>, rather than as its bytes stand.
    /// </param>
    /// <param name="AsPath">The path whose rules apply to every file, for files kept somewhere else; each file's own where null.</param>
    /// <param name="Store">An object directory of the question's own; the repository's where null.</param>
    /// <param name="Told">
    /// What git is told before the command, which changes how it reads a path's rules: a setting, or the tree its
    /// attributes are read from (<see cref="Storing"/>).
    /// </param>
    private sealed record Hashing(bool Written, bool Filtered, string? AsPath = null, ObjectStore? Store = null, IReadOnlyList<string>? Told = null);

    /// <summary>
    /// The object each of <paramref name="files"/> holds, in the same order, read as <paramref name="how"/> says: the one
    /// caller of <c>git hash-object</c>, so the rule for a name that cannot travel on its standard input
    /// (<see cref="NeedsAHashOfItsOwn"/>) is in one place. What git would record for a file is asked through
    /// <see cref="StoredIdsAsync"/>, which says how.
    /// </summary>
    /// <param name="directory">The directory git runs in, which the files are relative to.</param>
    /// <param name="files">The files to read.</param>
    /// <param name="how">Whether each is written, whether it is filtered and as which path, what git is told, and where its object goes.</param>
    /// <param name="what">What was being done, for the failure.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    private async Task<IReadOnlyList<string>> HashAsync(
        string directory,
        IReadOnlyList<string> files,
        Hashing how,
        string what,
        CancellationToken cancellationToken)
    {
        string[] command =
        [
            .. how.Told ?? [],
            "hash-object",
            .. how.Written ? ["-w"] : Array.Empty<string>(),
            .. !how.Filtered ? ["--no-filters"] : how.AsPath is { } asPath ? [$"--path={asPath}"] : Array.Empty<string>(),
        ];

        Task<GitCommandResult> RunAsync(IReadOnlyList<string> arguments, ChildInput? input)
            => RunCoreAsync(directory, [.. command, .. arguments], echoOutput: false, indexFile: null, input, cancellationToken, objects: how.Store);

        var ids = new Dictionary<string, string>(StringComparer.Ordinal);

        // A path given for them all names their rules, and git reads no list of files on its standard input beside it:
        // they are named as arguments, a handful of this client's own. So are files of this client's own read unfiltered,
        // each named whole - a handful too, outside every tree - so a git over a tree an isolated agent works over knows it
        // opens no name of the work tree, and meets the mirror of the git directories alone (GitMirrors.HashesNoTreeFile).
        // Otherwise every name that can travel on standard input does, and each that cannot is asked about on its own.
        var named = how.AsPath is not null || !how.Filtered && files.All(Path.IsPathFullyQualified);
        var alone = !named ? files.Where(NeedsAHashOfItsOwn).ToHashSet(StringComparer.Ordinal) : [];
        var together = files.Where(file => !alone.Contains(file)).ToList();

        if (together.Count > 0)
        {
            var hashed = !named
                ? await RunAsync(["--stdin-paths"], string.Join('\n', together) + '\n').ConfigureAwait(false)
                : await RunAsync(["--", .. together], null).ConfigureAwait(false);

            Ensure(hashed, what);

            var answers = hashed.OutputLines;

            if (answers.Count != together.Count)
            {
                throw GitFailure.Of(
                    $"git named {ReportText.Counted(answers.Count, "object")} for the {ReportText.Counted(together.Count, "file")} it was given to read.");
            }

            for (var at = 0; at < together.Count; at++)
            {
                ids[together[at]] = answers[at];
            }
        }

        foreach (var file in alone)
        {
            var hashed = await RunAsync(["--", file], null).ConfigureAwait(false);

            Ensure(hashed, what);
            ids[file] = hashed.StandardOutput.Trim();
        }

        return [.. files.Select(file => ids[file])];
    }

    /// <summary>
    /// Whether <paramref name="path"/> cannot travel as a line of <c>--stdin-paths</c>: one holding a
    /// line break, or starting with the quote that makes git unquote the line.
    /// </summary>
    private static bool NeedsAHashOfItsOwn(string path)
        => path.Contains('\n', StringComparison.Ordinal)
            || path.Contains('\r', StringComparison.Ordinal)
            || path.StartsWith('"');

    public async Task<bool> TrustsExecutableAsync(string directory, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        if (!_filePermissions.KeepsExecutable)
        {
            return false;
        }

        var trusted = await RunQueryAsync(
                directory,
                ["config", "--bool", "--get", "core.filemode"],
                cancellationToken)
            .ConfigureAwait(false);

        // Unset is git's own default, which trusts them.
        return !trusted.Succeeded || !string.Equals(trusted.StandardOutput.Trim(), "false", StringComparison.Ordinal);
    }

    public async Task<RecordedExecutable?> RecordedExecutableAsync(
        string directory,
        IReadOnlyList<GitIndexEntry> own,
        IReadOnlyCollection<string> nested,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(nested);

        if (await TrustsExecutableAsync(directory, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var recorded = new Dictionary<string, bool>(StringComparer.Ordinal);
        var unlisted = new HashSet<string>(StringComparer.Ordinal);

        Record(string.Empty, own);

        // Each by its own index, over a copy of it the tree's git is handed: never by a git of its own, which would run what
        // its configuration names. One before those nested in it, so a file is recorded by the repository it is in.
        var files = new NestedRepositoryFiles(this, _fileSystem, directory, _ => { });

        foreach (var below in nested.Order(StringComparer.Ordinal))
        {
            var listed = await IndexBelowAsync(files, Path.Combine(directory, below), cancellationToken).ConfigureAwait(false);

            if (listed.Count == 0)
            {
                unlisted.Add(below);
            }

            Record(below + "/", listed);
        }

        return new RecordedExecutable(recorded, unlisted);

        void Record(string below, IReadOnlyList<GitIndexEntry> entries)
        {
            var stages = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var entry in entries)
            {
                // The entry of no conflict, then this side's, then what both came from, then the other's.
                var rank = entry.Stage switch { 0 => 0, 2 => 1, 1 => 2, _ => 3 };

                if (!stages.TryGetValue(entry.Path, out var held) || rank < held)
                {
                    stages[entry.Path] = rank;
                    recorded[below + entry.Path] = entry.Mode == GitEntry.ExecutableMode;
                }
            }
        }
    }

    /// <summary>What the index of the repository whose work tree is <paramref name="workTree"/> lists; nothing where it could not be told or read.</summary>
    private async Task<IReadOnlyList<GitIndexEntry>> IndexBelowAsync(NestedRepositoryFiles files, string workTree, CancellationToken cancellationToken)
    {
        try
        {
            return await files
                .ListIndexAsync(await NestedRepository.AtAsync(_fileSystem, workTree, cancellationToken).ConfigureAwait(false), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return [];
        }
    }

    public Task<string> GetIndexFileAsync(string directory, CancellationToken cancellationToken = default)
        => GitPathAsync(directory, "index", names: false, "find the index", cancellationToken);

    public Task<string> GetGitFileAsync(string directory, string name, CancellationToken cancellationToken = default)
        => GitPathAsync(directory, name, names: false, $"say where '{directory}' keeps its {name}", cancellationToken);

    public async Task<IReadOnlyList<string>> FindEditedFilesAsync(
        string directory,
        string indexCopy,
        IReadOnlyList<string> assumedUnchanged,
        IReadOnlyList<string> skipWorktree,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(assumedUnchanged);
        ArgumentNullException.ThrowIfNull(skipWorktree);

        // Each mark is cleared by a call of its own: given both options, update-index clears only
        // the first. The paths travel on standard input, so no list of them outgrows a command line.
        foreach (var (option, paths) in new[] { ("--no-assume-unchanged", assumedUnchanged), ("--no-skip-worktree", skipWorktree) })
        {
            if (paths.Count == 0)
            {
                continue;
            }

            // --no-split-index writes the copy whole: a split index would otherwise be written as
            // a new shared index file beside the real one, in the worktree's git directory.
            var cleared = await RunWithIndexAsync(
                directory,
                indexCopy,
                ["update-index", "--no-split-index", option, "-z", "--stdin"],
                string.Join('\0', paths) + '\0',
                cancellationToken).ConfigureAwait(false);

            Ensure(cleared, "clear the marks in a copy of the index");
        }

        // Status compares the files the way it compares any other. Hashing one alone would skip
        // git's rule that leaves line endings already stored in the index as they are, and report
        // an untouched file as edited under core.autocrlf.
        var status = await RunCoreAsync(
            directory,
            ["--no-optional-locks", "status", "--porcelain", "-z", "--untracked-files=no", "--ignore-submodules=all"],
            echoOutput: false,
            indexCopy,
            standardInput: null,
            cancellationToken,
            Encoding.Latin1).ConfigureAwait(false);

        Ensure(status, "compare the files marked assume-unchanged or skip-worktree");

        var marked = new HashSet<string>([.. assumedUnchanged, .. skipWorktree], StringComparer.Ordinal);

        return [.. ParseStatus(status.StandardOutput).Select(entry => entry.Path.Text).Where(marked.Contains)];
    }

    public async Task<string?> ResolveGitDirectoryAsync(
        string directory,
        string path,
        CancellationToken cancellationToken = default)
    {
        // A submodule's of a repository whose git directory the work writes is named to no git (GitDirectoryPins.Mirrors): asked in
        // it, over its mirror, which is of a directory that holds a HEAD alone. One with none is no repository to git either.
        if (pins?.Mirrors(path, _fileSystem) == true)
        {
            if (!_fileSystem.IsFileOrUnlooked(Path.Combine(path, "HEAD")))
            {
                return null;
            }

            var inside = await AskRepositoryAsync(path, ["rev-parse", "--git-dir"], cancellationToken).ConfigureAwait(false);

            return inside.Succeeded ? path
                : !inside.TimedOut && inside.StandardError.Contains("not a git repository", StringComparison.OrdinalIgnoreCase) ? null
                : throw GitFailure.Of($"git could not tell whether '{path}' is a repository: {inside.FailureSentence}", met: inside);
        }

        // The .git of a tree an isolated agent works over is named to no git, which would open it as it stands: git is asked in
        // that tree, as every question there is, where the git directory it was given is.
        if (pins?.TreeOf(path, _fileSystem) is { } tree)
        {
            var asked = $"for the git directory of '{tree}'";
            var there = await RunQueryAsync(tree, ["rev-parse", "--absolute-git-dir"], cancellationToken).ConfigureAwait(false);

            return there.Succeeded ? Placed(PlaceAnswered(there, asked), asked, GitPlaceRemedy.Moving("that git directory"))
                : !there.TimedOut && there.StandardError.Contains("not a git repository", StringComparison.OrdinalIgnoreCase) ? null
                : throw GitFailure.Of($"git could not tell whether '{path}' is a repository: {there.FailureSentence}", met: there);
        }

        // Its separators '/' as git writes a path: a '.git' file's own path is read from what stands before the last of those
        // alone, so one spelt with some of each was read from a directory above the one it is in.
        var result = await RunQueryAsync(
            directory,
            ["rev-parse", "--resolve-git-dir", FileSystem.PathContainment.Forward(path)],
            cancellationToken).ConfigureAwait(false);

        if (result.Succeeded)
        {
            var asked = $"for the git directory '{path}' names";

            return Placed(PlaceAnswered(result, asked), asked, GitPlaceRemedy.Moving("that git directory"));
        }

        // "not a gitdir" is git's answer that the path is no repository; any other failure is git
        // unable to look, which must not read as a directory holding nothing.
        if (!result.TimedOut && result.StandardError.Contains("not a gitdir", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        throw GitFailure.Of(
            $"git could not tell whether '{path}' is a repository: {result.FailureSentence}", met: result);
    }

    public async Task<int> CountCommitsAsync(
        string directory,
        IReadOnlyList<string> revisions,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? kept = null)
    {
        var result = await RunCoreAsync(
            directory,
            ["rev-list", "--count", .. Reading(kept), .. revisions],
            echoOutput: false,
            indexFile: null,
            LeftOut(kept),
            cancellationToken).ConfigureAwait(false);

        return ReadCount(result);
    }

    public async Task<int> CountRepositoryCommitsAsync(
        string gitDirectory,
        IReadOnlyList<string> revisions,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? kept = null)
    {
        var result = await AskRepositoryAsync(
            gitDirectory,
            // The '--' ends the revisions: this command runs in the git directory, whose work tree it
            // also is, where a file named HEAD always sits - and a git that reads a name both ways
            // refuses it rather than guessing (measured on git 2.45.1: "fatal: ambiguous argument
            // 'HEAD': both revision and filename", where later releases take the revision). Every
            // revision is a revision; no path follows.
            ["rev-list", "--count", .. Reading(kept), .. revisions, "--"],
            cancellationToken,
            LeftOut(kept)).ConfigureAwait(false);

        return ReadCount(result);
    }

    public async Task<int> CountCommittedHereAsync(
        string gitDirectory,
        IReadOnlyList<string> revisions,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? kept = null)
    {
        // As a commit made there now would be stamped: "A Name <address> seconds zone". It fails where git has no one to commit as.
        var stamped = await AskRepositoryAsync(gitDirectory, ["var", "GIT_COMMITTER_IDENT"], cancellationToken).ConfigureAwait(false);
        var ident = stamped.StandardOutput;

        if (!stamped.Succeeded || ident.LastIndexOf('<') is not (>= 0 and var from) || ident.IndexOf('>', from) is not (>= 0 and var to) || ident[(from + 1)..to] is not { Length: > 0 } address)
        {
            return 0;
        }

        // The address is given to no command line, which others may read.
        var result = await AskRepositoryAsync(
            gitDirectory,
            ["log", "--no-show-signature", "--format=%ce", .. Reading(kept), .. revisions, "--"],
            cancellationToken,
            LeftOut(kept)).ConfigureAwait(false);
        Ensure(result, "read who committed");

        return result.StandardOutput.Split('\n').Count(committer => string.Equals(committer.TrimEnd('\r'), address, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>What has git read the commits to leave out, where there are any: read before the command line's own <c>--not</c>, which would turn each about. One the repository holds no object of, as it borrows none, reaches nothing it counts and is passed over.</summary>
    private static string[] Reading(IReadOnlyList<string>? kept) => kept is [_, ..] ? ["--ignore-missing", "--stdin"] : [];

    /// <summary>The commits <paramref name="kept"/> as git reads each to leave out with all it reaches; null where there is none.</summary>
    private static ChildInput? LeftOut(IReadOnlyList<string>? kept) => kept is [_, ..] ? Lines([.. kept.Select(commit => $"^{commit}")]) : null;

    public async Task<IReadOnlyList<GitTouch>> CountTouchesAsync(
        string directory,
        string? from,
        string to,
        IReadOnlyList<string> paths,
        StringComparison comparison,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(to);
        ArgumentNullException.ThrowIfNull(paths);

        if (paths.Count == 0)
        {
            return [];
        }

        // The whole range is walked once with no pathspec, for rename following is the point: with paths limiting the
        // walk, a rename into a watched path from outside it is not found. One run is one pull request, so the range a
        // run names is its own commits. Each commit begins with a record starting '@', which no status or path can
        // begin with, so the blocks are never ambiguous; renames are named by the path they moved to.
        var result = await RunForBytesAsync(
                directory,
                [
                    "--literal-pathspecs", "log", "--name-status", "--find-renames", "-z",
                    "--no-color", "--no-show-signature", "--no-relative", "--format=@%H", from is null ? to : $"{from}..{to}",
                ],
                cancellationToken)
            .ConfigureAwait(false);

        Ensure(result, $"count the commits {(from is null ? "up to" : $"between {from} and")} {to} that touched {ReportText.Counted(paths.Count, "path")}");

        var watched = paths.ToHashSet(StringComparer.FromComparison(comparison));
        var touches = new List<GitTouch>();
        var records = Records(result.StandardOutput);
        string? commit = null;

        for (var at = 0; at < records.Length;)
        {
            var record = records[at++];

            if (record.StartsWith('@'))
            {
                commit = record[1..];
                continue;
            }

            if (commit is null)
            {
                throw GitFailure.Of(
                    $"git answered the commits between {from} and {to} in a shape this build cannot read.");
            }

            // A status names one path, a rename or a copy two - the path it came from and the path it moved to, which
            // is the one the count follows. A path that is not UTF-8 cannot be one of the paths asked for by name.
            var status = record.Trim();
            var takes = status.StartsWith('R') || status.StartsWith('C') ? 2 : 1;
            var named = records[Math.Min(at, records.Length - 1)..Math.Min(at + takes, records.Length)];

            if (named.Length < takes)
            {
                throw GitFailure.Of(
                    $"git answered the commits between {from} and {to} in a shape this build cannot read.");
            }

            at += takes;

            var followed = GitName.FromBytes(named[^1]);

            if (followed.IsUtf8 && watched.Contains(followed.Text))
            {
                touches.Add(new GitTouch(commit, followed.Text));
            }
        }

        return touches;
    }

    public async Task<bool> HasStashAsync(string gitDirectory, CancellationToken cancellationToken = default)
    {
        var result = await AskRepositoryAsync(gitDirectory, ["rev-parse", "--verify", "--quiet", "refs/stash"], cancellationToken).ConfigureAwait(false);

        // With --verify --quiet, git answers "no stash" with exit code 1 and nothing else; any other
        // failure is git being unable to look.
        return result.ExitCode switch
        {
            0 when !result.TimedOut => true,
            1 when !result.TimedOut => false,
            _ => throw GitFailure.Of(
                $"Could not look for a stash in '{gitDirectory}': {result.FailureSentence}", met: result),
        };
    }

    public async Task<bool> IsIgnoredAsync(
        string directory,
        string path,
        CancellationToken cancellationToken = default,
        bool asTheIndexHolds = false)
    {
        // check-ignore's exit code is three valued: 0 matched, 1 did not match, and
        // anything else is a failure. Folding the third into "not ignored" would
        // report a secret as safe to copy because the question itself errored. Without
        // --no-index, a path the index tracks is never ignored, as git reads it.
        var result = await RunAsync(
            directory,
            ["check-ignore", "--quiet", .. asTheIndexHolds ? Array.Empty<string>() : ["--no-index"], "--", Literally(path)],
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return result.ExitCode switch
        {
            0 when !result.TimedOut => true,
            1 when !result.TimedOut => false,
            _ => throw GitFailure.Of(
                $"Could not determine whether '{path}' is ignored: {result.FailureSentence}", met: result),
        };
    }

    public async Task<IReadOnlyList<IgnoreDecision>> ExplainIgnoredAsync(
        string directory,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        if (paths.Count == 0)
        {
            return [];
        }

        return await DecideEachAsync(
                directory,
                paths,
                consultIndex: false,
                $"which rules decide {ReportText.Counted(paths.Count, "path")} in '{directory}'",
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlySet<string>> FindIgnoredAsync(
        string directory,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        if (paths.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        // A path git will not answer about is one git add refuses as well, and no rule ignores it.
        return (await DecideEachAsync(
                    directory,
                    paths,
                    consultIndex: true,
                    $"which of {ReportText.Counted(paths.Count, "path")} it ignores in '{directory}'",
                    cancellationToken)
                .ConfigureAwait(false))
            .Where(decision => decision.Source is not null)
            .Select(decision => decision.Path)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Asks git which rule decides each of <paramref name="paths"/>, every path answered that git answers about. One path
    /// git will not answer about - one beyond a symbolic link, which git never looks past, or one below a submodule where
    /// the index is consulted - ends the whole question. git is then asked about the work tree's root, which it answers
    /// about wherever it can answer at all, and where it cannot the question is refused at once; otherwise the question is
    /// halved, and each half that fails halved again, until each part is answered or is one path, which says why it was
    /// not - a few processes for each path git will not answer about, however many are asked.
    /// </summary>
    /// <param name="directory">The work tree's root.</param>
    /// <param name="paths">Paths relative to that root, with forward separators; at least one.</param>
    /// <param name="consultIndex">Whether a tracked file matches nothing, as <c>git add</c> judges it, rather than the rules alone.</param>
    /// <param name="asked">What was asked, as a refusal names it.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">git could not answer in <paramref name="directory"/> at all, or answered in another form.</exception>
    private async Task<IReadOnlyList<IgnoreDecision>> DecideEachAsync(
        string directory,
        IReadOnlyList<string> paths,
        bool consultIndex,
        string asked,
        CancellationToken cancellationToken)
    {
        var result = await CheckIgnoreAsync(directory, paths, cancellationToken, consultIndex).ConfigureAwait(false);

        if (Answered(result))
        {
            return ReadDecisions(result.StandardOutput, paths);
        }

        if (result.TimedOut || !Answered(await CheckIgnoreAsync(directory, ["."], cancellationToken, consultIndex).ConfigureAwait(false)))
        {
            throw GitFailure.Of($"Could not ask git {asked}: {result.FailureSentence}", met: result);
        }

        var decisions = new List<IgnoreDecision>(paths.Count);

        await HalveAsync(paths, result).ConfigureAwait(false);

        return decisions;

        // A part git refused, halved: each half answered is read, in order, and each refused halved again, down to the
        // one path git will not answer about.
        async Task HalveAsync(IReadOnlyList<string> refused, GitCommandResult failed)
        {
            if (refused.Count == 1)
            {
                decisions.Add(new IgnoreDecision(refused[0], null, 0, null) { Unanswered = failed.FailureMessage });
                return;
            }

            foreach (var half in new[] { refused.Take(refused.Count / 2).ToList(), refused.Skip(refused.Count / 2).ToList() })
            {
                var answer = await CheckIgnoreAsync(directory, half, cancellationToken, consultIndex).ConfigureAwait(false);

                if (Answered(answer))
                {
                    decisions.AddRange(ReadDecisions(answer.StandardOutput, half));
                }
                else if (answer.TimedOut)
                {
                    throw GitFailure.Of($"Could not ask git {asked}: {answer.FailureSentence}", met: answer);
                }
                else
                {
                    await HalveAsync(half, answer).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>Asks git which rule decides each of <paramref name="paths"/>, as <c>check-ignore</c> answers.</summary>
    /// <remarks>
    /// NUL-separated both ways, so a path or a rule may hold anything a line can; and every path
    /// answered, matched or not, so the answer lines up with the question. Without the index unless
    /// <paramref name="consultIndex"/>, so a tracked file is judged by the rules alone; with it, a tracked file
    /// matches nothing, as <c>git add</c> treats it. Each path is asked <see cref="Literally"/>.
    /// </remarks>
    private Task<GitCommandResult> CheckIgnoreAsync(string directory, IReadOnlyList<string> paths, CancellationToken cancellationToken, bool consultIndex = false)
        => RunForBytesAsync(
            directory,
            ["check-ignore", "--verbose", "--non-matching", .. consultIndex ? Array.Empty<string>() : ["--no-index"], "-z", "--stdin"],
            cancellationToken,
            string.Concat(paths.Select(path => Literally(path) + '\0')));

    /// <summary>
    /// <paramref name="path"/> as <c>check-ignore</c> reads it literally: after <c>./</c>, so a name beginning with a colon
    /// is never read as pathspec magic, which check-ignore refuses outright - with <c>--literal-pathspecs</c> too, for every
    /// path - and the rules still match it as they match the path itself.
    /// </summary>
    /// <param name="path">A path relative to the work tree's root, with forward separators.</param>
    internal static string Literally(string path) => "./" + path;

    /// <summary>
    /// Whether <c>check-ignore</c> answered: 0 when some path matched a rule and 1 when none did.
    /// Anything else is git unable to answer, and folded into "nothing matched" it would report every
    /// path asked about as unruled.
    /// </summary>
    private static bool Answered(GitCommandResult result) => !result.TimedOut && result.ExitCode is 0 or 1;

    /// <summary>
    /// What <c>check-ignore -v -n -z</c> printed, one decision per path of <paramref name="paths"/>, in order, each asked
    /// <see cref="Literally"/>.
    /// </summary>
    /// <exception cref="HarnessException">git answered in another form, or about other paths.</exception>
    internal static IReadOnlyList<IgnoreDecision> ReadDecisions(string output, IReadOnlyList<string> paths)
    {
        // Four fields to a path - source, line, pattern, path - and nothing after the last NUL.
        var fields = output.Split('\0');

        if (fields.Length != (paths.Count * 4) + 1)
        {
            throw GitFailure.Of(
                $"git answered which rules decide {ReportText.Counted(paths.Count, "path")} in a form this build cannot read.");
        }

        var decisions = new List<IgnoreDecision>(paths.Count);

        for (var index = 0; index < paths.Count; index++)
        {
            var source = GitName.FromBytes(fields[index * 4]).Quoted;
            var pattern = GitName.FromBytes(fields[(index * 4) + 2]).Quoted;
            var answered = GitName.FromBytes(fields[(index * 4) + 3]).Text;
            var path = paths[index];

            // git names each path as it was asked, literally.
            if (!string.Equals(answered, Literally(path), StringComparison.Ordinal))
            {
                throw GitFailure.Of(
                    $"git answered about '{answered}' where it was asked about '{Literally(path)}'.");
            }

            if (source.Length == 0)
            {
                decisions.Add(new IgnoreDecision(path, null, 0, null));
                continue;
            }

            if (!int.TryParse(fields[(index * 4) + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var line))
            {
                throw GitFailure.Of(
                    $"git answered which rule decides '{path}' in a form this build cannot read: "
                    + $"'{fields[(index * 4) + 1]}' is not a line number.");
            }

            decisions.Add(new IgnoreDecision(path, source, line, pattern));
        }

        return decisions;
    }

    public Task<string?> ResolveCommitAsync(
        string directory,
        string reference,
        CancellationToken cancellationToken = default)
        => ResolveCommitAsync(directory, reference, fetches: true, cancellationToken);

    /// <summary>
    /// <see cref="ResolveCommitAsync(string, string, CancellationToken)"/>, git fetching nothing it lacks where
    /// <paramref name="fetches"/> is false.
    /// </summary>
    private async Task<string?> ResolveCommitAsync(string directory, string reference, bool fetches, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);

        // --end-of-options keeps a reference that starts with a dash from being read as an option,
        // and ^{commit} refuses a tag or tree that is not a commit.
        var result = await RunCoreAsync(
            directory,
            ["rev-parse", "--verify", "--quiet", "--end-of-options", reference + "^{commit}"],
            echoOutput: false,
            indexFile: null,
            standardInput: null,
            cancellationToken,
            fetches: fetches).ConfigureAwait(false);

        if (result.Succeeded)
        {
            return result.StandardOutput.Trim();
        }

        // With --verify --quiet, git answers "no such commit" with exit code 1 and nothing else;
        // any other failure is git being unable to look.
        if (result.ExitCode == 1 && !result.TimedOut)
        {
            return null;
        }

        throw GitFailure.Of(
            $"Could not resolve '{reference}': {result.FailureSentence}", met: result);
    }

    public async Task<IReadOnlyList<string?>> ResolveCommitsAsync(string directory, IReadOnlyList<string> references, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(references);

        if (references.Count == 0)
        {
            return [];
        }

        var result = await RunCoreAsync(
                directory,
                ["cat-file", "--batch-check=%(objecttype) %(objectname)"],
                echoOutput: false,
                indexFile: null,
                string.Concat(references.Select(reference => reference + "^{commit}\n")),
                cancellationToken)
            .ConfigureAwait(false);

        Ensure(result, "read which commits the references name");

        // An answer is the commit's type and id; anything else is git's word that the reference names none.
        return result.OutputLines is { } lines && lines.Count == references.Count
            ? [.. lines.Select(line => line.Split(' ') is ["commit", var id] ? id : null)]
            : throw GitFailure.Of($"git answered {ReportText.Counted(result.OutputLines.Count, "line")} for the {references.Count} references it was asked about, so which commits they name cannot be told.");
    }

    public async Task<IReadOnlyList<(string Ref, string Why)>> DeleteRefsAsync(string directory, IReadOnlyList<string> references, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(references);

        if (references.Count > 1)
        {
            // Each ref ends with a NUL, and names no value it is held to, which a NUL ends too.
            var deleted = await RunCoreAsync(
                    directory,
                    ["update-ref", "-z", "--stdin"],
                    echoOutput: false,
                    indexFile: null,
                    string.Concat(references.Select(reference => $"delete {reference}\0\0")),
                    cancellationToken)
                .ConfigureAwait(false);

            if (deleted.Succeeded)
            {
                return [];
            }
        }

        var left = new List<(string Ref, string Why)>();

        foreach (var reference in references)
        {
            var deleted = await RunAsync(directory, ["update-ref", "-d", reference], cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!deleted.Succeeded)
            {
                left.Add((reference, deleted.FailureMessage));
            }
        }

        return left;
    }

    public async Task<IReadOnlyList<string>> ParentsOfAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);

        // The object itself, read raw: its header's parent lines, up to the blank line that ends it. rev-list and rev-parse
        // read a graft or a shallow boundary in its place, and both are files a git directory written whole could hold.
        var result = await RunAsync(directory, ["cat-file", "commit", "--end-of-options", commit], cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            throw GitFailure.Of($"git could not read the commit {commit}: {result.FailureSentence}", met: result);
        }

        return ParentsNamedBy(result.StandardOutput);
    }

    public async Task<string?> MergeBaseAsync(
        string directory,
        string first,
        IReadOnlyList<string> others,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(first);
        ArgumentNullException.ThrowIfNull(others);

        if (others.Count == 0 || others.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("At least one commit to measure against, and no empty name.", nameof(others));
        }

        // Each name read as ResolveCommitAsync reads it, a commit: a short id a tree or a blob shares is still the commit's.
        var result = await RunAsync(
            directory,
            ["merge-base", "--end-of-options", .. new[] { first }.Concat(others).Select(name => name + "^{commit}")],
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (result.Succeeded)
        {
            return result.StandardOutput.Trim();
        }

        var named = $"'{first}' and {Merged(others)}";

        // git answers "no common ancestor" with exit code 1 and nothing else; any other failure is git being unable
        // to look, or a name that names no commit. In a shallow clone the answer may mean only that the history here
        // stops first, so it is never read as histories that share nothing - nor is a clone whose history could not be
        // told whole.
        if (result.ExitCode == 1 && !result.TimedOut)
        {
            var (shallow, answer) = await ShallowAnswerAsync(directory, cancellationToken).ConfigureAwait(false);

            switch (shallow)
            {
                case false:
                    return null;

                case true:
                    return await ParentNamedByAnotherAsync(directory, first, others, cancellationToken).ConfigureAwait(false)
                        ?? throw new HarnessException(
                            HarnessExit.CommandFailed,
                            $"Could not find where {named} part: this clone's history is shallow, and may stop before they part "
                            + "- or they share none. Fetch the rest of it (git fetch --unshallow), or clone with the whole history, "
                            + "and run again.");

                default:
                    throw GitFailure.Of(
                        $"git found nothing {named} share, and could not say whether this clone holds their whole history: {answer}");
            }
        }

        throw GitFailure.Of(
            $"Could not find where {named} part: {result.FailureSentence}", met: result);
    }

    public async Task<IReadOnlyList<string>> ListMergeHeadsAsync(string directory, CancellationToken cancellationToken = default)
    {
        var path = await GitPathAsync(directory, MergeHead, names: false, "find where git records a merge in progress", cancellationToken).ConfigureAwait(false);

        return ReadMergeHeads(directory, path);
    }

    public async Task<(string? Branch, IReadOnlyList<string> MergeHeads)> GetBranchAndMergeHeadsAsync(string directory, CancellationToken cancellationToken = default)
    {
        // HEAD twice: whole, 'HEAD' itself where it is on no branch and 'refs/heads/...' on any, one of that very name among them; then as 'symbolic-ref --short' spells it.
        var result = await RunQueryAsync(directory, ["rev-parse", "--git-path", MergeHead, "--symbolic-full-name", "HEAD", "--abbrev-ref=loose", "HEAD"], cancellationToken).ConfigureAwait(false);

        return result.Succeeded && GitLines.Of(result.StandardOutput) is [{ Length: > 0 } path, { Length: > 0 } whole, { Length: > 0 } branch]
            ? (whole == "HEAD" ? null : branch, ReadMergeHeads(directory, GitPathAt(directory, MergeHead, path, names: false)))
            : (await GetBranchAsync(directory, cancellationToken).ConfigureAwait(false), await ListMergeHeadsAsync(directory, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>The file git records the commits an unfinished merge brings in, by its name in the git directory.</summary>
    private const string MergeHead = "MERGE_HEAD";

    /// <summary>The commits <paramref name="path"/> records, one line for each coming in: an octopus merge brings several.</summary>
    private IReadOnlyList<string> ReadMergeHeads(string directory, string path)
    {
        // Read through its directory held, a pipe the work put there refused (GitDirectoryFiles), never waited on; none
        // there - the merge finished, or given up, between the look and the read - is no merge.
        try
        {
            return GitDirectoryFiles.Read(_fileSystem, directory, path, WorkWrites) is { } read
                ? [.. Encoding.UTF8.GetString(read).Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)]
                : [];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"Could not read '{path}', where git records the merge in progress: {why}");
        }
    }

    public async Task<bool?> IsShallowAsync(string directory, CancellationToken cancellationToken = default)
        => (await ShallowAnswerAsync(directory, cancellationToken).ConfigureAwait(false)).Shallow;

    /// <summary>
    /// Whether the clone at <paramref name="directory"/> is shallow, or <see langword="null"/> where git could not say,
    /// with git's answer in words ending a message's sentence: its failure, or output that is neither answer
    /// (<see cref="Echoed"/>).
    /// </summary>
    private async Task<(bool? Shallow, string Answer)> ShallowAnswerAsync(string directory, CancellationToken cancellationToken)
    {
        var result = await RunAsync(
            directory,
            ["rev-parse", "--is-shallow-repository"],
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            return (null, GitFailure.Said(result.FailureSentence, result));
        }

        return result.StandardOutput.Trim() switch
        {
            "true" => (true, "true"),
            "false" => (false, "false"),
            var other => (null, $"'{other}'{Echoed(other)}."),
        };
    }

    /// <summary>The least git this tool is read with, whose answers alone are read.</summary>
    internal const string Oldest = "2.31";

    /// <summary>
    /// What says that <paramref name="answer"/> is the question's own option given back, as a git that does not know it does:
    /// one older than <see cref="Oldest"/>. Nothing of any other answer.
    /// </summary>
    /// <param name="answer">What git answered a question of <c>rev-parse</c>.</param>
    private static string Echoed(string answer)
        => answer.StartsWith("--", StringComparison.Ordinal) ? $", the question given back, as a git older than {Oldest} does: install {Oldest} or a later one" : string.Empty;

    /// <summary>The commits a merge base is measured against, as a message names them: one, or the merge of several.</summary>
    private static string Merged(IReadOnlyList<string> commits)
        => string.Join(" merged with ", commits.Select(commit => $"'{commit}'"));

    /// <summary>
    /// A commit another's own object names as a parent, where that answers where they part, or <see langword="null"/>:
    /// <paramref name="first"/> where any of <paramref name="others"/> names it, an ancestor of each then and so of their
    /// merge; or, measured against one commit alone, that one where <paramref name="first"/> names it. However little of
    /// the history a shallow clone holds, the commit naming a parent holds it, whatever was cut away behind. A pull
    /// request's merge commit checked out alone names, as its first parent, the tip of the branch it merges into.
    /// </summary>
    private async Task<string?> ParentNamedByAnotherAsync(
        string directory,
        string first,
        IReadOnlyList<string> others,
        CancellationToken cancellationToken)
    {
        if (await ResolveCommitAsync(directory, first, cancellationToken).ConfigureAwait(false) is not { } firstCommit)
        {
            return null;
        }

        var otherCommits = new List<string>();

        foreach (var other in others)
        {
            if (await ResolveCommitAsync(directory, other, cancellationToken).ConfigureAwait(false) is not { } otherCommit)
            {
                return null;
            }

            if ((await ParentsOfAsync(directory, otherCommit, cancellationToken).ConfigureAwait(false)).Contains(firstCommit, StringComparer.Ordinal))
            {
                return firstCommit;
            }

            otherCommits.Add(otherCommit);
        }

        // The other way round against one commit alone: measured against a merge, first may share more with a commit
        // merged in than with the parent it names.
        return otherCommits is [var only]
            && (await ParentsOfAsync(directory, firstCommit, cancellationToken).ConfigureAwait(false)).Contains(only, StringComparer.Ordinal)
            ? only
            : null;
    }

    public async Task<string?> ReadFileAtCommitAsync(
        string directory,
        string commit,
        string relativePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        // Spelled by this machine, so its own separator is turned into git's; nothing else is, as a
        // backslash is an ordinary character in a name on Linux.
        var path = PathContainment.Forward(relativePath);
        var read = await ReadFilesAtCommitAsync(directory, commit, [path], cancellationToken).ConfigureAwait(false);

        return read[path];
    }

    public async Task<IReadOnlyDictionary<string, string?>> ReadFilesAtCommitAsync(
        string directory,
        string commit,
        IReadOnlyList<string> relativePaths,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);
        ArgumentNullException.ThrowIfNull(relativePaths);

        // As git spells them, and keyed as given: rewritten, a name holding a backslash - an ordinary
        // character on Linux - named another file, and its answer was filed under a key the caller
        // never asked for.
        var paths = relativePaths.Distinct(StringComparer.Ordinal).ToList();
        var read = paths.ToDictionary(path => path, _ => (string?)null, StringComparer.Ordinal);

        // Each named to git one to a line, as '<commit>:<path>'; a path holding a line break - which
        // git allows and no line can carry - by the object the commit's listing gives it instead.
        var files = paths.Any(HoldsLineBreak)
            ? await FilesAtCommitAsync(directory, commit, cancellationToken).ConfigureAwait(false)
            : null;

        var asked = paths.Where(path => !HoldsLineBreak(path) || files!.ContainsKey(path)).ToList();

        if (asked.Count > 0)
        {
            var objects = asked.Select(path => HoldsLineBreak(path) ? files![path] : $"{commit}:{path}").ToList();
            var answers = await ReadObjectsAsync(directory, commit, objects, cancellationToken).ConfigureAwait(false);

            foreach (var (path, content) in asked.Zip(answers))
            {
                read[path] = content;
            }
        }

        await RefuseListedButUnreadAsync(directory, commit, asked.Where(path => read[path] is null), files, cancellationToken).ConfigureAwait(false);
        return read;
    }

    /// <summary>
    /// Refuses where git answered "missing" for a path <paramref name="commit"/>'s listing holds: git answers that for a file
    /// whose object it cannot read exactly as it does for a path that names no file, and only the listing tells the two
    /// apart. Passed off as absent, a file nobody could read would pass every check that read nothing in it.
    /// </summary>
    /// <param name="directory">The work tree asked in.</param>
    /// <param name="commit">The commit asked about.</param>
    /// <param name="unanswered">The paths git answered "missing" for.</param>
    /// <param name="files">The commit's listing, where it was read already.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">One of them is listed, and could not be read (<see cref="GitFailure.Exit"/>).</exception>
    private async Task RefuseListedButUnreadAsync(
        string directory,
        string commit,
        IEnumerable<string> unanswered,
        Dictionary<string, string>? files,
        CancellationToken cancellationToken)
    {
        var missing = unanswered.ToList();

        if (missing.Count == 0)
        {
            return;
        }

        files ??= await FilesAtCommitAsync(directory, commit, cancellationToken).ConfigureAwait(false);

        if (missing.FirstOrDefault(files.ContainsKey) is { } unread)
        {
            throw Unread(unread, commit);
        }
    }

    public async Task<IReadOnlyList<GitName>> ListFilesAtCommitAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken = default)
        => [.. (await ListTreeAsync(directory, commit, cancellationToken).ConfigureAwait(false))
            .Where(entry => entry.IsFile)
            .Select(entry => entry.Name)];

    public async Task<IReadOnlyList<GitTreeFile>> ListFilesUnderAtCommitAsync(
        string directory,
        string commit,
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var result = await RunForBytesAsync(directory, ["ls-tree", "-r", "-z", "--full-tree", commit, "--", .. Included([path])], cancellationToken)
            .ConfigureAwait(false);

        Ensure(result, $"list the files under '{path}' at {commit}");

        return [.. TreeEntries(result.StandardOutput)
            .Where(entry => entry.IsFile)
            .Select(entry => new GitTreeFile(entry.Name, new GitEntry(entry.Mode, entry.Type, entry.ObjectId)))];
    }

    public async Task<IReadOnlyList<GitName>> ListDirectoriesAtCommitAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);

        // With -t every tree on the way is listed beside what it holds, an empty one among them, so each directory is its
        // own entry, never only a parent read off a file's path.
        var result = await RunForBytesAsync(directory, ["ls-tree", "-r", "-t", "-z", "--full-tree", commit], cancellationToken)
            .ConfigureAwait(false);

        Ensure(result, $"list the directories at {commit}");

        return [.. TreeEntries(result.StandardOutput).Where(entry => !entry.IsFile).Select(entry => entry.Name)];
    }

    public async Task<IReadOnlyList<GitName>> ListNamesAsync(
        string directory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default,
        NestedRepository? nested = null)
    {
        var result = await RunForBytesAsync(directory, arguments, cancellationToken, nested: nested).ConfigureAwait(false);

        Ensure(result, $"run git {string.Join(' ', arguments)}");

        return [.. Records(result.StandardOutput).Select(GitName.FromBytes)];
    }

    /// <summary>
    /// Every entry of <paramref name="commit"/>'s tree, from the repository's root, as
    /// <c>git ls-tree -r</c> lists it.
    /// </summary>
    private async Task<IReadOnlyList<TreeEntry>> ListTreeAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken,
        bool fetches = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);

        var result = await RunForBytesAsync(directory, ["ls-tree", "-r", "-z", "--full-tree", commit], cancellationToken, fetches: fetches)
            .ConfigureAwait(false);

        Ensure(result, $"list the files at {commit}");

        return TreeEntries(result.StandardOutput);
    }

    /// <summary>The entries <c>git ls-tree -z</c> listed, read as bytes: one reading of them, whichever listing asked.</summary>
    /// <exception cref="HarnessException">git listed an entry in a form this build cannot read.</exception>
    private static List<TreeEntry> TreeEntries(string output)
    {
        // '<mode> <type> <object>TAB<name>': the name is everything after the first tab, so one
        // holding a tab keeps it.
        return [.. Records(output).Select(entry =>
            entry.IndexOf('\t', StringComparison.Ordinal) is var tab and > 0
                && entry[..tab].Split(' ') is [var mode, var type, var objectId]
                ? new TreeEntry(mode, type, objectId, GitName.FromBytes(entry[(tab + 1)..]))
                : throw GitFailure.Of(
                    $"git listed a tree entry in a form this build cannot read: '{GitName.FromBytes(entry).Quoted}'"))];
    }

    /// <summary>
    /// Each file at <paramref name="commit"/> whose name is UTF-8 - so one a caller can ask for - with
    /// the object git holds its bytes in.
    /// </summary>
    private async Task<Dictionary<string, string>> FilesAtCommitAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken)
        => FilesIn(await ListTreeAsync(directory, commit, cancellationToken).ConfigureAwait(false));

    /// <summary>Each file <paramref name="tree"/> lists whose name is UTF-8, with the object git holds its bytes in.</summary>
    private static Dictionary<string, string> FilesIn(IReadOnlyList<TreeEntry> tree)
        => tree
            .Where(entry => entry.IsFile && entry.Name.IsUtf8)
            .ToDictionary(entry => entry.Name.Text, entry => entry.ObjectId, StringComparer.Ordinal);

    private static bool HoldsLineBreak(string path) => path.IndexOfAny(['\n', '\r']) >= 0;

    /// <summary>What git separated with NUL - its <c>-z</c> form - one record to an element.</summary>
    private static string[] Records(string output) => output.Split('\0', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Runs git with its output read as Latin-1, which carries each byte as one character: for an
    /// answer that is not all text, or whose names are not all UTF-8.
    /// </summary>
    private Task<GitCommandResult> RunForBytesAsync(
        string directory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        ChildInput? standardInput = null,
        ObjectStore? objects = null,
        NestedRepository? nested = null,
        bool fetches = true)
        => RunCoreAsync(
            directory,
            arguments,
            echoOutput: false,
            indexFile: null,
            standardInput,
            cancellationToken,
            Encoding.Latin1,
            objects,
            nested: nested,
            fetches: fetches);

    /// <summary>
    /// The objects <paramref name="objects"/> names, in order, read by one <c>git cat-file --batch</c>:
    /// each file's text - its bytes, decoded - or <see langword="null"/> for a name that is not a file git could read.
    /// </summary>
    /// <remarks>
    /// The commit is asked about first, in the same process: git answers "missing" for a commit it
    /// cannot read exactly as it does for a file that was not there, and an unreadable commit passed
    /// off as absent files would pass a check that read nothing. Read as bytes, so the answer is cut
    /// by the byte counts git gives, and each file is then decoded as its own text.
    /// </remarks>
    private async Task<IReadOnlyList<string?>> ReadObjectsAsync(
        string directory,
        string commit,
        IReadOnlyList<string> objects,
        CancellationToken cancellationToken)
    {
        var what = $"read {ReportText.Counted(objects.Count, "file")} at {commit}";
        var answers = await ReadBatchAsync(directory, [$"{commit}^{{commit}}", .. objects], what, store: null, cancellationToken)
            .ConfigureAwait(false);

        CommitRead(answers[0]?.Type, what);

        return [.. answers.Skip(1).Select(answer => answer is { Type: "blob" } blob ? Decoded(blob.Content) : null)];
    }

    /// <summary>
    /// What one <c>git cat-file --batch</c> answers for <paramref name="names"/>, in order: each object's type and its
    /// bytes, carried one to a character, or <see langword="null"/> for a name that names nothing git can read.
    /// </summary>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="names">Names git reads as objects, none holding a line break.</param>
    /// <param name="what">What was being read, for the failure.</param>
    /// <param name="store">An object directory of the question's own to read from besides; the repository's alone where null.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <param name="fetches">Whether a partial clone may fetch one it lacks.</param>
    private async Task<IReadOnlyList<(string Type, string Content)?>> ReadBatchAsync(
        string directory,
        IReadOnlyList<string> names,
        string what,
        ObjectStore? store,
        CancellationToken cancellationToken,
        bool fetches = true)
    {
        if (names.Count == 0)
        {
            return [];
        }

        var result = await RunForBytesAsync(directory, ["cat-file", "--batch"], cancellationToken, string.Join('\n', names) + '\n', store, fetches: fetches)
            .ConfigureAwait(false);

        Ensure(result, what);

        using var output = new StringReader(result.StandardOutput);
        var answers = new GitBatchAnswers(output);
        var read = new List<(string Type, string Content)?>(names.Count);

        foreach (var _ in names)
        {
            read.Add(await answers.NextWholeAsync(cancellationToken).ConfigureAwait(false));
        }

        return read;
    }

    /// <summary>A file's bytes, carried one to a character, as the text they are.</summary>
    /// <remarks>
    /// Read as a file on disk is read: a byte order mark says which encoding the rest is in - UTF-16,
    /// as a Windows PowerShell 5.1 redirect writes it - and is not part of the text, and UTF-8 is
    /// assumed where there is none. Read as UTF-8 regardless, a UTF-16 file became every other
    /// character a NUL, was taken for binary and skipped, and the commit passed a check that the
    /// same file on disk failed.
    /// </remarks>
    private static string Decoded(string bytes)
    {
        using var reader = new StreamReader(
            new MemoryStream(Encoding.Latin1.GetBytes(bytes)),
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: true);

        return reader.ReadToEnd();
    }

    /// <summary>
    /// Refuses where the first answer of a batch - the commit its files are read at, asked first in the same process - is
    /// no commit: git answers "missing" for a commit it cannot read exactly as it does for a file that was not there, and
    /// an unreadable commit passed off as absent files would pass a check that read nothing.
    /// </summary>
    /// <exception cref="HarnessException">The commit could not be read (<see cref="GitFailure.Exit"/>).</exception>
    private static void CommitRead(string? type, string what)
    {
        if (type != "commit")
        {
            throw GitFailure.Of($"Could not {what}: git cannot read that commit.");
        }
    }

    /// <summary>One entry of a commit's tree, as <c>git ls-tree</c> lists it.</summary>
    /// <param name="Mode">The octal mode, such as 100644 for a file, 100755 for an executable one or 120000 for a link.</param>
    /// <param name="Type">What the entry is: <c>blob</c>, <c>tree</c>, or <c>commit</c> for a submodule's.</param>
    /// <param name="ObjectId">The object git holds the entry in.</param>
    /// <param name="Name">The entry's path, from the repository's root.</param>
    private sealed record TreeEntry(string Mode, string Type, string ObjectId, GitName Name)
    {
        /// <summary>
        /// Whether the entry is a file - a symbolic link is one, its text the path it points at -
        /// rather than a directory, or a submodule's entry, which names a commit in another repository.
        /// </summary>
        public bool IsFile => Type == "blob";
    }

    public Task<GitCommandResult> RunAsync(
        string directory,
        IReadOnlyList<string> arguments,
        bool echoOutput = false,
        CancellationToken cancellationToken = default)
        => RunCoreAsync(directory, arguments, echoOutput, cancellationToken);

    /// <inheritdoc/>
    public Task<GitCommandResult> MakeRepositoryAsync(string directory, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        // Work may have made the directory: what git makes in it takes its access list, and is to be written by the tool alone.
        if (Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory))) is { } above)
        {
            UnfollowedFiles.CloseToContainers(_fileSystem, above, directory, below: false, cancellationToken);
        }

        return RunCoreAsync(directory, arguments, echoOutput: false, indexFile: null, standardInput: null, cancellationToken, makes: true);
    }

    /// <inheritdoc/>
    public void Laid(string tree, string lender)
    {
        if (pins?.Lay(_fileSystem.ResolveLinks(tree), lender) is false)
        {
            _output.Warn(GitExecutable, $"the tree made at '{tree}' is not recorded as the tool's, for this process runs inside an isolation, which keeps the record from it: outside it is told by its own mark alone");
        }
    }

    /// <inheritdoc/>
    public void TakenAway(string tree) => pins?.TakenAway(_fileSystem.ResolveLinks(tree));

    /// <inheritdoc/>
    public bool DeletionBegins(string tree, string mainCheckoutRoot, string address) => pins?.DeletionBegins(_fileSystem.ResolveLinks(tree), mainCheckoutRoot, address) == true;

    /// <inheritdoc/>
    public bool DeletionBegan(string tree, string mainCheckoutRoot, string address) => pins?.DeletionBegan(_fileSystem.ResolveLinks(tree), mainCheckoutRoot, address) == true;

    /// <inheritdoc/>
    public Task<long> MirrorWritesAsync(string tree, CancellationToken cancellationToken)
        => pins is null ? Task.FromResult(0L) : _mirrors.WritesAsync(pins, _fileSystem.ResolveLinks(tree), cancellationToken);

    /// <inheritdoc/>
    public Task<(bool Written, IDisposable? Hold)> HoldMirrorAsync(string tree, long? writes, CancellationToken cancellationToken)
        => pins is null ? Task.FromResult<(bool, IDisposable?)>((false, null)) : _mirrors.HoldAloneAsync(pins, _fileSystem.ResolveLinks(tree), writes, cancellationToken);

    /// <summary>
    /// The tree the tool made for work to run in - by the tool's own record (<see cref="MadeTrees"/>), which no work writes, or by the mark its repository carries, as one an
    /// earlier version made - that <paramref name="directory"/> is or is below, where no pin covers it - work ran
    /// there in a process that ended, whose launches no record names any more - with the innermost directory on the way that holds a <c>.git</c> git takes for a repository's
    /// (<see cref="GitDirectoryFiles.TakenForARepository"/>), whose files git reads there, null where that cannot be told or the tree's own is no directory any more, and whether the tree lost its git: nothing on the way is a repository git reads, the git directory it borrows from - by a mark alone, only that of a checkout the tree stands in, for the work may
    /// have written it - and <paramref name="directory"/> as the system names it, as a pin names a tree; null where there is none, where this process runs inside an isolation of the tool's (<see cref="GitDirectoryPins.Inside"/>), or where the tool laid it in this process and launched nothing over it since (<see cref="Laid"/>).
    /// </summary>
    private (string Tree, string Lender, string? Holds, string Asked, bool Lost)? LeftByWork(string directory)
    {
        if (pins is null || pins.Inside || pins.Covers(directory))
        {
            return null;
        }

        // The tool's own look, asked outside the work's view of the machine.
        using var whole = PhaseIsolation.Leave();
        string asked;

        try
        {
            asked = _fileSystem.ResolveLinks(directory);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // One that leads nowhere git goes either: git's own answer says so.
            return null;
        }

        // The directories on the way that hold a .git, the innermost first, but each git passes over: looked at only once a tree of the tool's is met.
        var gits = new List<(string At, PathKind Kind)>();

        for (var at = asked; at is not null; at = Path.GetDirectoryName(at))
        {
            var kind = _fileSystem.KindOf(Path.Combine(at, ".git"));

            if (kind != PathKind.None)
            {
                gits.Add((at, kind));
            }

            var lender = pins.LenderOf(at);

            if (lender is null && kind == PathKind.Directory && AgentRepositoryMark.OfMet(_fileSystem, at) is { } mark)
            {
                lender = mark.MainCheckout.Length > 0 && PathContainment.IsBelow(mark.MainCheckout, at, PathCase.Compared) ? Path.Combine(mark.MainCheckout, ".git") : string.Empty;
            }

            if (lender is null)
            {
                continue;
            }

            if (pins.LaidHere(at) && pins.Of(at) is null)
            {
                return null;
            }

            // A .git git does not take for a repository's, one that lost its HEAD say, it passes over and looks above: a tree with no other has lost its git.
            bool? taken = false;

            while (gits is [var innermost, ..] && (taken = innermost.Kind == PathKind.Directory ? GitDirectoryFiles.TakenForARepository(_fileSystem, Path.Combine(innermost.At, ".git")) : true) is false)
            {
                gits.RemoveAt(0);
            }

            return gits is [var holds, ..] ? (at, lender, kind == PathKind.Directory && taken is true ? holds.At : null, asked, false) : (at, lender, null, asked, true);
        }

        return null;
    }

    /// <inheritdoc/>
    public Task<GitCommandResult> RunInRepositoryAsync(string gitDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
        => AskRepositoryAsync(gitDirectory, arguments, cancellationToken);

    /// <inheritdoc/>
    public Task<GitCommandResult> RunWithinAsync(
        string directory,
        IReadOnlyList<string> arguments,
        TimeSpan limit,
        CancellationToken cancellationToken = default)
        => RunCoreAsync(directory, arguments, echoOutput: false, indexFile: null, standardInput: null, cancellationToken, limit: limit);

    /// <inheritdoc/>
    public Task<GitCommandResult> RunWithHooksAsync(
        string directory,
        IReadOnlyList<string> arguments,
        TimeSpan limit,
        ProcessIsolation? isolation,
        IReadOnlyDictionary<string, string>? values,
        CancellationToken cancellationToken = default,
        Action? started = null)
        => RunCoreAsync(
            directory,
            arguments,
            echoOutput: false,
            indexFile: null,
            standardInput: null,
            cancellationToken,
            limit: limit,
            hooks: new HookRun(isolation, values ?? new Dictionary<string, string>(StringComparer.Ordinal)),
            started: started);

    /// <inheritdoc/>
    public Task<GitCommandResult> RunRemoteAsync(
        string directory,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? values,
        string? standardInput,
        CancellationToken cancellationToken = default)
        => RunCoreAsync(
            directory,
            arguments,
            echoOutput: false,
            indexFile: null,
            standardInput is null ? null : ChildInput.Of(standardInput),
            cancellationToken,
            values: values);

    /// <inheritdoc/>
    public async Task<GitCredential?> CredentialAsync(string directory, string url, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);

        // Asked as git asks it before it connects, of the helpers the configuration names: one that has none to give
        // answers nothing, for nobody is there to type one.
        var result = await RunCoreAsync(directory, ["credential", "fill"], echoOutput: false, indexFile: null, ChildInput.Of($"url={url}\n\n"), cancellationToken)
            .ConfigureAwait(false);

        if (!result.Succeeded)
        {
            return null;
        }

        var said = result.OutputLines
            .Select(line => line.Split('=', 2))
            .Where(pair => pair.Length == 2)
            .GroupBy(pair => pair[0], StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Last()[1], StringComparer.Ordinal);

        return said.TryGetValue("username", out var username) && said.TryGetValue("password", out var password) && password.Length > 0
            ? new GitCredential(username, password)
            : null;
    }

    /// <summary>
    /// Runs a read-only query whose failure message is inspected: "not a git repository"
    /// (<see cref="NotARepositoryAnswers"/>) and "not a gitdir" are recognised by their text, which every git of the tool's
    /// says untranslated but one git runs the repository's hooks for, which no question is
    /// (<see cref="GitOwnSettings.Untranslated"/>).
    /// </summary>
    private Task<GitCommandResult> RunQueryAsync(
        string directory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
        => RunCoreAsync(directory, arguments, echoOutput: false, cancellationToken);

    private Task<GitCommandResult> RunCoreAsync(
        string directory,
        IReadOnlyList<string> arguments,
        bool echoOutput,
        CancellationToken cancellationToken)
        => RunCoreAsync(directory, arguments, echoOutput, indexFile: null, standardInput: null, cancellationToken);

    /// <summary>What git says where it finds no repository, said for it where it is not started.</summary>
    private static string NoRepository(string? directory) => $"fatal: not a git repository: '{directory}'";

    /// <summary>
    /// The answer of a git the tool would not run where it was asked, for <paramref name="why"/>, said: with whose launch it is
    /// where that is another process's, which ends by itself (<see cref="GitDirectoryPins.HeldByOthers"/>).
    /// </summary>
    private GitCommandResult NotRun(string directory, IReadOnlyList<string> arguments, string why, bool worktreesUntold, Action<string> say)
    {
        var held = pins?.HeldByOthers([directory, .. GitMirrors.NamedPlaces(arguments, directory).Select(one => one.Place)], _fileSystem);
        var refused = why + held?.Beside;
        say(refused);

        return new GitCommandResult(Refused, string.Empty, refused, TimedOut: false) { NotAsked = true, WorktreesUntold = worktreesUntold, HeldBy = held };
    }

    /// <summary>
    /// Runs git against <paramref name="indexFile"/> instead of the work tree's own index: a copy
    /// made to be changed, so the real index is never touched.
    /// </summary>
    private Task<GitCommandResult> RunWithIndexAsync(
        string directory,
        string indexFile,
        IReadOnlyList<string> arguments,
        string? standardInput,
        CancellationToken cancellationToken)
        => RunCoreAsync(directory, arguments, echoOutput: false, indexFile, standardInput, cancellationToken);

    private async Task<GitCommandResult> RunCoreAsync(
        string directory,
        IReadOnlyList<string> arguments,
        bool echoOutput,
        string? indexFile,
        ChildInput? standardInput,
        CancellationToken cancellationToken,
        Encoding? outputEncoding = null,
        ObjectStore? objects = null,
        TimeSpan? limit = null,
        HookRun? hooks = null,
        IReadOnlyDictionary<string, string>? values = null,
        NestedRepository? nested = null,
        bool fetches = true,
        GitOver? over = null,
        string? outputLog = null,
        IReadOnlyList<(string Name, string Value)>? settings = null,
        Stream? outputTo = null,
        bool makes = false,
        Action? started = null)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        // Without these, an operation that decides to ask for credentials - git's own prompt, or a credential manager's
        // window - blocks forever with no output. A hang is the one failure this tool cannot report, so git is told up
        // front that nobody is watching.
        var environment = new Dictionary<string, string?>(StringComparer.Ordinal);
        UnattendedCommands.Apply(environment);

        // What git starts of the person's own, a helper or what signs, finds no program by its bare name in the work tree it
        // stands in, where Windows looks first. A hook, the repository's own, starts as it would from the person's git.
        if (hooks is null)
        {
            environment["NoDefaultCurrentDirectoryInExePath"] = "1";
        }

        // Where the caller asked, whatever git works over below.
        var comparedIn = GitHooks.SubcommandAt(arguments) is >= 0 and var verb && arguments[verb] == "diff" && !arguments.Contains("--no-index", StringComparer.Ordinal) ? directory : null;

        // What a stop of git could not reach or end is said under git, by the command line asked for: the settings the tool
        // adds of its own below name nothing the caller asked.
        var asked = $"'{GitExecutable} {string.Join(' ', arguments)}'";
        Action<string> say = line => _output.Warn(GitExecutable, line);

        // A tree the tool made for work, met by a process that launched nothing over it: a git that may start a program its settings name is asked as after a launch of
        // this process, over the mirror, never with what the work left there; one that starts none fetches nothing and is told its work tree, and no mirror is made for it.
        string? placed = null;
        string? inTree = null;

        if (!makes && hooks is null && over is null && LeftByWork(directory) is { } worked)
        {
            // No git is started where the tree lost its git: it would answer for a repository above, or, the work having put back what was gone since the look, by what the work left there.
            if (worked.Lost)
            {
                GitCeilings.LostAt(directory);

                return new GitCommandResult(128, string.Empty, NoRepository(directory), TimedOut: false) { NotAsked = true };
            }

            // Neither finds a repository above the tree, whatever becomes of its git from here: told so by a ceiling, or, where git cannot be told of it, over the mirror, whose git it is given.
            (directory, inTree) = (worked.Asked, worked.Tree);

            if (worked.Holds is { } holds && GitCeilings.AboveATree(worked.Tree) is not null && GitMirrors.StartsNothing(arguments))
            {
                (fetches, placed) = (false, holds);
            }
            else
            {
                if (pins!.Of(worked.Tree) is null)
                {
                    pins.PinLeft(worked.Tree, worked.Lender);
                }
            }
        }

        // No git of the tool's starts in, or names, a repository of the work's own: a place an isolated launch's work writes
        // that no pinned tree covers (GitMirrors.InTheWorks) - before every other rule, hooked or not, over a mirror or not.
        if (GitMirrors.InTheWorks(pins, directory, arguments) is { } theWorks)
        {
            return NotRun(directory, arguments, theWorks, worktreesUntold: false, say);
        }

        // A client that runs no filter gives every git it runs - but the question that reads which drivers the configuration
        // names - the settings that keep each from running (GitOwnSettings.NoFilters), read of the same repository just
        // before, so no driver the attributes name runs, whoever wrote them: where they could not be read, what git answered
        // is the command's answer, and the command is not run.
        if (!filtersRun && GitHooks.SubcommandAt(arguments) is >= 0 and var named && arguments[named] != "config")
        {
            var configured = await RunCoreAsync(
                    directory,
                    GitOwnSettings.ConfiguredFilters,
                    echoOutput: false,
                    indexFile: null,
                    standardInput: null,
                    cancellationToken,
                    nested: nested,
                    over: over,
                    makes: makes)
                .ConfigureAwait(false);

            // 1 says that none is set.
            if (configured is not { TimedOut: false, ExitCode: 0 or 1 })
            {
                return configured;
            }

            settings = [.. settings ?? [], .. GitOwnSettings.NoFilters(GitOwnSettings.FilterDrivers(configured.StandardOutput))];
        }

        // Cleared before every question, not only before every change. Each outranks the repository,
        // the working tree or the index that `-C <directory>` would otherwise select, so a hook, or a
        // command started from another checkout, steers every answer git gives: the harness would then
        // read one tree's status and act on another's. A caller that genuinely wants a different index
        // passes it below, after the inherited one is gone.
        await _localVariables.ClearAsync(environment, say, cancellationToken).ConfigureAwait(false);

        // Set once the inherited ones are gone, by their one owner (GitOwnSettings): no file-system monitor; none of the
        // repository's hooks but where a command runs them on purpose - a hook is the repository's code, which every other
        // command would run outside the isolation as a side effect (GitHooks); no recursion into a submodule, and no
        // comparison that asks a submodule's own git about its work tree - a repository an agent made in its tree is
        // configuration of its own, its filters among it; and a tree an isolated agent works over read through the git
        // directories git named before its launch, whatever its own files say now.
        arguments = GitOwnSettings.Arguments(arguments);
        GitOwnSettings.Apply(environment, _system, arguments, hooksRun: hooks is not null, directory, pins);

        // A git over the tree of an isolated agent meets it by its verb's class (GitMirrors): every one runs over the mirror of
        // the tree and of its git directories, never over either - but a verb of worktrees that writes their records where the
        // isolation seals them, which runs where it is asked - the mirror synced now, the mirrors of the git directories
        // given wherever git is asked in the tree, nothing of the tree's or of its git directories' opened by git: a question
        // with the copy of the index the mirror keeps, a verb that reads the git directory alone with the mirror's own index,
        // and a writer - or a verb that may write the git directory - with that index too, what the mirror leaves out left
        // out of what stages from the work tree, and what it did carried back once it has run, however it ended; and a verb
        // of no class is refused, said, and run nowhere. The refresh of the copy is handed where it runs.
        IReadOnlyList<string>? before = null;
        Func<HarnessException?>? back = null;
        GitAnswered? mapped = null;

        // A hooked git runs over the tree itself, so only where the pins let it (GitMirrors.Hooked).
        if (hooks is not null && GitMirrors.Hooked(pins, directory, arguments) is { } unhooked)
        {
            return NotRun(directory, arguments, unhooked, worktreesUntold: false, say);
        }

        if (over is null && hooks is null)
        {
            var askedIn = directory;
            var met = await _mirrors.MeetAsync(
                pins,
                directory,
                arguments,
                nested,
                indexFile,
                objects?.Alternate,
                cancellationToken,
                given => RefreshAsync(given, cancellationToken),
                (given, leftOut, marked) => MarkAsync(given, leftOut, marked, cancellationToken),
                (given, directories) => HeldInIndexAsync(given.Directory, directories, given, cancellationToken),
                (tree, directories) => UnenteredAsync(tree, directories, cancellationToken),
                (remotes, legacy, mirrored) => ReachAsync(mirrored?.Directory ?? askedIn, remotes, legacy, mirrored, cancellationToken),
                say).ConfigureAwait(false);

            if (met.Refused is { } refused)
            {
                return NotRun(directory, arguments, refused, met.WorktreesUntold, say);
            }

            if (met.Over is { } meeting)
            {
                over = meeting;
                indexFile = met.Index ?? indexFile;
                arguments = met.Arguments ?? arguments;
                before = met.Before;
                back = met.Back;
                mapped = met.Answered;
            }

            // The objects a store of the question's own reads beside its own as the mirror of the repository's git directories
            // holds them, never a pinned git directory; a git apart from the tree, in a scratch of its own, that reads them so
            // holds that mirror until it has run.
            if (met.Objects is { } alternate && objects is not null)
            {
                objects = objects with { Alternate = alternate };
                back ??= met.Back;
            }
        }

        GitCommandResult answered;
        HarnessException? uncarried = null;
        var ranWhole = false;

        try
        {
            // Every git over a mirror is given where it works by one owner (GitOver.Given), the refresh as a question.
            if (over is { } mirror)
            {
                directory = mirror.Directory;
                indexFile = mirror.Given(environment, indexFile);
            }

            // An index of the tool's own is never one git leaves files unexamined in: under core.ignoreStat git marks each entry
            // it writes as unchanged, and every comparison made with it would then read an edited file as its entry's blob.
            if (indexFile is not null)
            {
                environment["GIT_INDEX_FILE"] = indexFile;
                arguments = ["-c", "core.ignoreStat=false", .. arguments];
            }

            // The git directory stays the tree's own, as git finds it from there or as it was pinned, and none of the other
            // repository's configuration is read (NestedRepository); over a mirror, its work tree and index are the mirror's
            // (GitOver).
            if (nested is not null && over is null)
            {
                environment["GIT_WORK_TREE"] = nested.WorkTree;
                environment["GIT_INDEX_FILE"] = nested.Index;
            }

            // What the repository's own settings say of where its work tree is outranks nothing given here.
            if (placed is not null && nested is null)
            {
                environment["GIT_WORK_TREE"] = placed;
            }

            if (nested is not null || !fetches || !fetchesLacked)
            {
                GitOwnSettings.FetchNothing(environment);
            }

            // As the index is: an object directory a caller asks for is set once the inherited one is gone. What git writes
            // goes there, and the repository's own objects are still read, beside it.
            if (objects is not null)
            {
                environment["GIT_OBJECT_DIRECTORY"] = objects.Directory;

                if (objects.AlternateList is { } alternates)
                {
                    environment["GIT_ALTERNATE_OBJECT_DIRECTORIES"] = alternates;
                }
            }

            // What a command that runs the hooks is handed as values - a push's credential - set last, so nothing above
            // clears it.
            foreach (var (name, value) in hooks?.Values ?? values ?? new Dictionary<string, string>())
            {
                environment[name] = value;
            }

            // Settings given whole, as git reads them from its environment: a filter's name or command may hold an equals sign.
            if (settings is { Count: > 0 })
            {
                GitOwnSettings.Counted(environment, settings);
            }

            var request = new ProcessRequest
            {
                FileName = GitExecutable,
                Arguments = arguments,
                WorkingDirectory = directory,
                OnOutputLine = echoOutput ? _output.Raw : null,
                OnErrorLine = echoOutput ? _output.RawError : null,
                Environment = environment,
                StandardInput = standardInput,
                StandardOutputEncoding = outputEncoding,
                Timeout = limit,
                Isolation = hooks?.Isolation,
                MakesItsRepository = makes,
                InTree = inTree,
                OnStarted = started,

                // An answer a caller reads from a file of its own is written there whole as it arrives, and only its tail is
                // held here: what one cat-file of a commit's every file answers is as large as the commit.
                OutputLog = outputLog,
                OutputKept = outputLog is null ? StreamKept.Whole : StreamKept.Tail,

                // An answer that is no text - a pack - written on as git writes it, byte for byte, and held nowhere whole.
                StandardOutputTo = outputTo,
            };

            // A command split in two over the mirror (commit -a) runs its first half first, given as the command is - its
            // own options before its subcommand - and the second only where the first succeeded: both over a copy of the
            // index beside it, as git's own commit -a stages into an index of its own, put in the index's place only once the
            // commit is made, so a commit that fails - no message, no identity - leaves the index as it was.
            var staged = before is not null && indexFile is not null ? indexFile + StagedIndex : null;
            var stagedGone = staged is null;
            string? unplaced = null;
            ProcessResult result;

            // git a look could not place is left to its start (IsInstalled), and one that start finds none of is missing in
            // git's words for it (StartedAsync), so a reader over this client says it as over the start.
            async Task<ProcessResult> Started(ProcessRequest starting)
            {
                try
                {
                    return await StartedAsync(_processRunner, () => _processRunner.RunAsync(starting, cancellationToken).SayingUnreached(asked, say)).ConfigureAwait(false);
                }
                catch (HarnessException above) when (KnownCauses.Answerable(above) && above.NoTreeOfItsOwn)
                {
                    // As git says it beneath a root it was told: no repository there.
                    return new ProcessResult(128, string.Empty, NoRepository(starting.WorkingDirectory), TimeSpan.Zero, TimedOut: false);
                }
            }

            try
            {
                if (staged is not null)
                {
                    // None where the repository has no index yet: git makes the copy as it would the index.
                    _fileSystem.DeleteFile(staged);

                    if (_fileSystem.IsFileOrUnlooked(indexFile!))
                    {
                        _fileSystem.CopyFile(indexFile!, staged);
                    }

                    request = request with { Environment = new Dictionary<string, string?>(environment, StringComparer.Ordinal) { ["GIT_INDEX_FILE"] = staged } };
                }

                var first = before is null
                    ? null
                    : await Started(request with { Arguments = [.. arguments.Take(GitGlobalOptions.SubcommandAt(arguments)).Where(word => word != "--literal-pathspecs"), .. before], StandardInput = null })
                        .ConfigureAwait(false);
                result = first is { ExitCode: not 0 } or { TimedOut: true }
                    ? first
                    : await Started(request).ConfigureAwait(false);

                // The commit made, its index is finished in place whatever the stop: left as it was, it would read as every
                // change the commit holds staged against it, undone. A refusal no wait changes is answered in git's place:
                // the commit made, the index not, and how to put it right.
                if (staged is not null && result is { ExitCode: 0, TimedOut: false })
                {
                    try
                    {
                        await _fileSystem.ReplaceFileAsync(staged, indexFile!, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (KnownCauses.FileFailure(ex))
                    {
                        unplaced = $"the commit was made, but its index could not be put in place of '{indexFile}': {ex.Message.TrimEnd('.')}; "
                            + $"that index is still the one from before the commit - 'git reset --mixed' in '{directory}' sets it to the "
                            + "commit's, the work tree left as it is";
                    }
                }
            }
            catch (OperationCanceledException stopped) when (staged is not null && KnownCauses.Stop(stopped))
            {
                // A stop takes the copy away; one it cannot is carried by the stop it is, never raised in its place.
                stagedGone = true;

                if (Discard(() => _fileSystem.DeleteFile(staged)) is { } left)
                {
                    var leaving = $"'{staged}', the copy of the index the commit staged into, could not be removed: {left}";
                    throw new StoppedLeavingException(mapped?.Of(leaving, null) ?? leaving, stopped.CancellationToken, stopped);
                }

                throw;
            }
            finally
            {
                // However else git ended, the copy is taken away; one that cannot be is said, never raised in place of how
                // git ended.
                if (!stagedGone && Discard(() => _fileSystem.DeleteFile(staged!)) is { } left)
                {
                    var kept = $"'{staged}', the copy of the index the commit staged into, could not be removed: {left}";
                    say(mapped?.Of(kept, null) ?? kept);
                }
            }

            // An answer over a mirror names the tree, never the mirror (GitAnswered).
            if (unplaced is not null)
            {
                var words = mapped?.Of(unplaced, null) ?? unplaced;
                say(words);
                answered = new GitCommandResult(Refused, mapped?.Of(result.StandardOutput, outputEncoding) ?? result.StandardOutput, words, TimedOut: false);
            }
            else
            {
                answered = new GitCommandResult(
                    result.ExitCode,
                    mapped?.Of(result.StandardOutput, outputEncoding) ?? result.StandardOutput,
                    mapped?.Of(result.StandardError, null) ?? result.StandardError,
                    result.TimedOut);
            }

            ranWhole = true;
        }
        finally
        {
            // The mirror let go however git ended, what a writer did over it carried back to the tree first. What could not be
            // is a file failure the harness met in its own mirror, never git's refusal: raised in its own code once git's run
            // ended whole; beside an end its run raised, said, that end raised as it came.
            if (back?.Invoke() is { } failed)
            {
                if (ranWhole)
                {
                    uncarried = failed;
                }
                else
                {
                    say(failed.Message);
                }
            }
        }

        return uncarried is null ? comparedIn is null ? answered : Compared(answered, comparedIn) : throw uncarried;
    }

    /// <summary>The usage git's <c>diff</c> prints where it compares two paths outside a repository: of a command that asked no such thing, that it found none.</summary>
    private const string PathsAlone = "usage: git diff --no-index";

    /// <summary>
    /// What a comparison answered in <paramref name="directory"/>: as git gave it, but where git found no repository there. Its <c>diff</c> then takes the
    /// question for one of two paths outside any (<see cref="PathsAlone"/>), warns, or knows no option it was given, and prints that whole usage where every other question ends in one line: that is said in one line
    /// too, naming the directory, in words read as git's own are (<see cref="NotARepositoryAnswers"/>).
    /// </summary>
    private static GitCommandResult Compared(GitCommandResult answered, string directory)
        => answered is { Succeeded: false, TimedOut: false } && (SaysNoRepository(answered) || answered.StandardError.Contains(PathsAlone, StringComparison.Ordinal))
            ? answered with { StandardError = $"'{directory}' is not a git repository: its .git is gone, or holds nothing git can read" }
            : answered;

    /// <summary>Whether git answered that a directory is in no repository it can open (<see cref="NotARepositoryAnswers"/>): the one reading of it.</summary>
    private static bool SaysNoRepository(GitCommandResult answered) => NotARepositoryAnswers.Any(answer => answered.StandardError.Contains(answer, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// What git reaches by the remotes a command line asks of (<see cref="GitMirrors.RemotesAsked"/>), asked of git itself in
    /// <paramref name="directory"/> as every git of the tool's there is asked, with the command line's own options before
    /// its verb (<see cref="GitRemotes"/>): its configuration, listed whole once - every level and include git reads; the
    /// branch HEAD names, where a default is asked and a branch's remote is set; and the addresses chosen, listed once as git
    /// reaches them, its rewrites made - three questions at most, however many words, remotes and groups. Where git could
    /// not answer one, what it reaches is not known, and why is said. Given where git works over a mirror, asked there, over
    /// it, as git there reads its configuration (<see cref="GitOver.Given"/>), under the hold the meeting has.
    /// </summary>
    /// <param name="directory">Where git is asked, as the command was; over a mirror, where git works there.</param>
    /// <param name="asked">What the command line asks of git's remotes.</param>
    /// <param name="legacy">The remote git's legacy files keep by a name (<see cref="GitRemotes.Legacy"/>).</param>
    /// <param name="over">Where git works over a mirror, once its sync is done; null before it.</param>
    /// <param name="cancellationToken">Stops the questions.</param>
    private async Task<GitRemoteReach> ReachAsync(string directory, GitRemoteAsk asked, Func<string, GitLegacyRemote?> legacy, GitOver? over, CancellationToken cancellationToken)
    {
        var listed = await RunCoreAsync(directory, [.. asked.Global, .. GitRemotes.ConfigurationAsked], echoOutput: false, indexFile: null, standardInput: null, cancellationToken, over: over).ConfigureAwait(false);

        if (!listed.Succeeded)
        {
            return GitRemoteReach.NotKnown($"git could not list its configuration ({listed.FailureMessage})");
        }

        var settings = GitRemoteSettings.Of(listed.StandardOutput);
        string? branch = null;

        if (GitRemotes.AsksBranch(asked, settings))
        {
            var head = await RunCoreAsync(directory, [.. asked.Global, .. GitRemotes.BranchAsked], echoOutput: false, indexFile: null, standardInput: null, cancellationToken, over: over).ConfigureAwait(false);

            // 1 says HEAD names no branch.
            if (head is not { TimedOut: false, ExitCode: 0 or 1 })
            {
                return GitRemoteReach.NotKnown($"git could not say which branch HEAD names ({head.FailureMessage})");
            }

            branch = head.Succeeded ? GitRemotes.BranchOf(head.StandardOutput) : null;
        }

        var choice = GitRemotes.Chosen(asked, settings, branch, legacy);

        // Git is asked nothing more where the choice is not known or chooses none.
        if (choice.Unknown is not null || choice.Raws.Count == 0)
        {
            return GitRemotes.Reached(choice, string.Empty);
        }

        var listedAddresses = await RunCoreAsync(directory, [.. asked.Global, .. GitRemotes.AddressesAsked], echoOutput: false, indexFile: null, standardInput: null, cancellationToken, over: over, settings: choice.Settings).ConfigureAwait(false);

        return listedAddresses.Succeeded
            ? GitRemotes.Reached(choice, listedAddresses.StandardOutput)
            : GitRemoteReach.NotKnown($"git could not list the addresses it reaches ({listedAddresses.FailureMessage})");
    }

    /// <summary>
    /// Refreshes the mirror's copy of the tree's index once, in place (<see cref="GitMirrors"/>): git's own refresh, over the
    /// mirror's work tree, with the copy named - so each entry records how its file stands now that the link moved its
    /// change time, and a question over the copy costs what one over the tree's own index did (measured: 14 ms a status).
    /// git answers 1 where files stand modified, a tree's ordinary state; any other answer is said, and the question is asked
    /// over the copy as it is, which costs the reading of every file again and changes no answer.
    /// </summary>
    /// <param name="over">Where it runs: the mirror's work tree, with the copy named, given as every git over a mirror is (<see cref="GitOver.Given"/>).</param>
    /// <param name="cancellationToken">Ends the refresh.</param>
    private async Task RefreshAsync(GitOver over, CancellationToken cancellationToken)
    {
        // --no-split-index: a split copy would write its shared part beside GIT_DIR - the mirror of the git directory - which
        // the next sync takes from under the copy.
        var refreshed = await RunCoreAsync(over.Directory, ["update-index", "--no-split-index", "-q", "--refresh"], echoOutput: false, indexFile: null, standardInput: null, cancellationToken, over: over).ConfigureAwait(false);

        if (refreshed.ExitCode is not (0 or 1))
        {
            _output.Warn(GitExecutable, $"the mirror's copy of the index was not refreshed (git answered {refreshed.ExitCode}): {GitLines.Of(refreshed.StandardError).FirstOrDefault()?.Trim()}; the question is asked over it as it is");
        }
    }

    /// <summary>
    /// Those of <paramref name="directories"/>, by their paths from the tree, that the tree's index holds an entry at or below, as
    /// git lists it - in whatever case, as the index may spell one otherwise than the disk. Linear in the entries.
    /// </summary>
    /// <param name="directory">Where git is asked.</param>
    /// <param name="directories">The directories, their names parted by <c>/</c>.</param>
    /// <param name="over">The mirror git runs over, with the index named; null where git is asked as anywhere.</param>
    /// <param name="cancellationToken">Ends git.</param>
    /// <exception cref="IOException">git could not list the index.</exception>
    private async Task<IReadOnlySet<string>> HeldInIndexAsync(string directory, IReadOnlyList<string> directories, GitOver? over, CancellationToken cancellationToken)
    {
        var listed = await RunCoreAsync(directory, ["ls-files", "-z", "--cached", "--full-name", "--", ":/"], echoOutput: false, indexFile: null, standardInput: null, cancellationToken, over: over).ConfigureAwait(false);

        if (!listed.Succeeded)
        {
            throw new IOException($"git could not list the index to tell what it holds in directories of the tree: {listed.FailureSentence}");
        }

        var holding = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in listed.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            // The entry and each directory above it, up to one already held, which has those above it held too.
            for (var at = entry.Length; at > 0 && holding.Add(entry[..at]); at = entry.LastIndexOf('/', at - 1))
            {
            }
        }

        return directories.Where(holding.Contains).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Those of <paramref name="directories"/>, by their paths from the root of <paramref name="tree"/>, that git enters for no question
    /// that keeps to its ignore rules: ignored, with nothing of the index below them - each with the file whose rule ignores it, whole. None where git cannot tell.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> UnenteredAsync(string tree, IReadOnlyList<string> directories, CancellationToken cancellationToken)
    {
        try
        {
            var ignored = (await ExplainIgnoredAsync(tree, directories, cancellationToken).ConfigureAwait(false))
                .Where(decision => decision.Ignored)
                .ToDictionary(decision => decision.Path, decision => Path.GetFullPath(decision.Source!, tree), StringComparer.Ordinal);

            if (ignored.Count == 0)
            {
                return ignored;
            }

            var tracked = await HeldInIndexAsync(tree, [.. ignored.Keys], over: null, cancellationToken).ConfigureAwait(false);

            return ignored.Where(one => !tracked.Contains(one.Key)).ToDictionary(StringComparer.Ordinal);
        }
        catch (Exception ex) when (KnownCauses.Answerable(ex) || KnownCauses.FileFailure(ex))
        {
            return new Dictionary<string, string>();
        }
    }

    /// <summary>
    /// Marks in the mirror's copy of the tree's index each tracked entry at or below a path of <paramref name="leftOut"/> - a
    /// path the mirror leaves out - as one git leaves unexamined in the work tree (git's skip-worktree), and unmarks each of
    /// <paramref name="marked"/>, the ones this tool marked, that is at none of them now (<see cref="GitMirrors"/>): the
    /// copy's entries listed by git over the mirror (<c>ls-files -t</c>, its tags telling an entry the index marks already),
    /// then each change made by git's own <c>update-index</c>, the paths handed on its input, ended by NULs. Every path as the
    /// system gave its bytes, one character a byte, so a name that is no UTF-8 is named exactly; compared as the system
    /// compares names (<see cref="PathCase.Compared"/>). Linear in the copy's entries and the paths left out.
    /// </summary>
    /// <param name="over">Where git runs: the mirror's work tree, the copy named.</param>
    /// <param name="leftOut">The paths the mirror leaves out, from the tree's root, one character a byte.</param>
    /// <param name="marked">The entries this tool marked in the copy before.</param>
    /// <param name="cancellationToken">Ends the gits.</param>
    /// <returns>The entries this tool has marked in the copy now.</returns>
    /// <exception cref="IOException">git could not list or mark the copy: the question is not asked over a copy that would answer an entry left out as gone.</exception>
    private async Task<IReadOnlySet<string>> MarkAsync(GitOver over, IReadOnlyList<string> leftOut, IReadOnlySet<string> marked, CancellationToken cancellationToken)
    {
        var comparison = PathCase.Compared;
        var listed = await RunCoreAsync(over.Directory, ["ls-files", "-z", "-t"], echoOutput: false, indexFile: null, standardInput: null, cancellationToken, outputEncoding: Encoding.Latin1, over: over).ConfigureAwait(false);

        if (!listed.Succeeded)
        {
            throw new IOException($"git could not list the mirror's copy of the index to mark what the mirror leaves out: {listed.FailureSentence}");
        }

        // The paths left out, by their names one level at a time, each it ends at marked: an entry is held where a walk of its
        // names down them meets one so marked - O(the path's length) for each entry, however many paths are left out.
        var top = new LeftOutLevel(comparison);

        foreach (var path in leftOut)
        {
            var level = top;

            foreach (var name in path.Split('/'))
            {
                level = level.Below.TryGetValue(name, out var below) ? below : (level.Below[name] = new LeftOutLevel(comparison));
            }

            level.Out = true;
        }

        var now = new HashSet<string>(StringComparer.Ordinal);
        var marking = new List<string>();
        var unmarking = new List<string>();

        foreach (var item in listed.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            // Each entry as its tag, a space, and its path.
            if (item.Length < 3 || item[1] != ' ')
            {
                continue;
            }

            var path = item[2..];
            var under = Holds(path);

            switch (item[0])
            {
                case 'H' when under:
                    marking.Add(path);
                    now.Add(path);
                    break;

                case 'S' when marked.Contains(path):
                    if (under)
                    {
                        now.Add(path);
                    }
                    else
                    {
                        unmarking.Add(path);
                    }

                    break;
            }
        }

        await UpdatedAsync("--skip-worktree", marking).ConfigureAwait(false);
        await UpdatedAsync("--no-skip-worktree", unmarking).ConfigureAwait(false);

        return now;

        // Whether a path left out is the entry's own or a directory above it.
        bool Holds(string path)
        {
            var level = top;

            foreach (var name in path.Split('/'))
            {
                if (!level.Below.TryGetValue(name, out var below))
                {
                    return false;
                }

                if (below.Out)
                {
                    return true;
                }

                level = below;
            }

            return false;
        }

        async Task UpdatedAsync(string flag, List<string> paths)
        {
            if (paths.Count == 0)
            {
                return;
            }

            var input = ChildInput.WrittenBy(stream =>
            {
                foreach (var path in paths)
                {
                    stream.Write(Encoding.Latin1.GetBytes(path));
                    stream.WriteByte(0);
                }
            });
            var updated = await RunCoreAsync(over.Directory, ["update-index", "--no-split-index", "-z", flag, "--stdin"], echoOutput: false, indexFile: null, input, cancellationToken, over: over).ConfigureAwait(false);

            if (!updated.Succeeded)
            {
                throw new IOException($"git could not mark what the mirror leaves out in its copy of the index: {updated.FailureSentence}");
            }
        }
    }

    /// <summary>One level of the paths a mirror leaves out, by their names (<see cref="MarkAsync"/>).</summary>
    /// <param name="comparison">How the system compares names.</param>
    private sealed class LeftOutLevel(StringComparison comparison)
    {
        /// <summary>The names below this level, each with its own.</summary>
        public Dictionary<string, LeftOutLevel> Below { get; } = new(StringComparer.FromComparison(comparison));

        /// <summary>Whether a path left out ends here: all below it is left out too.</summary>
        public bool Out { get; set; }
    }

    /// <summary>
    /// Parses <c>git worktree list --porcelain</c> of <paramref name="tree"/>, whose first entry is the main worktree: each
    /// worktree as git printed it, never trimmed, its place made whole by the one reading of a directory
    /// (<see cref="PlatformPaths.TryMadeWhole"/>), and one that reading makes none of handed out apart
    /// (<see cref="UnplacedWorktree"/>), never trimmed into another.
    /// </summary>
    private static GitWorktreeList ParseWorktrees(string output, string tree)
    {
        var gitOnWindows = OperatingSystem.IsWindows();
        var worktrees = new List<GitWorktree>();
        var unplaced = new List<UnplacedWorktree>();
        UnplacedWorktree? unplacedMain = null;
        var main = true;
        string? path = null;
        string? commit = null;
        string? branch = null;
        var bare = false;
        string? lockReason = null;

        void Flush()
        {
            if (path is null)
            {
                return;
            }

            if (PlatformPaths.TryMadeWhole(path, gitOnWindows, directory: true, out var whole, out var why))
            {
                worktrees.Add(new GitWorktree(whole, commit, branch, IsMain: main, IsBare: bare) { LockReason = lockReason, Spelled = path });
            }
            else if (main)
            {
                unplacedMain = new UnplacedWorktree(path, why);
            }
            else
            {
                unplaced.Add(new UnplacedWorktree(path, why));
            }

            main = false;
            path = null;
            commit = null;
            branch = null;
            bare = false;
            lockReason = null;
        }

        foreach (var line in GitLines.Of(output))
        {
            if (line.Length == 0)
            {
                Flush();
            }
            else if (line.StartsWith("worktree ", StringComparison.Ordinal))
            {
                Flush();
                path = line["worktree ".Length..];
            }
            else if (line.StartsWith("HEAD ", StringComparison.Ordinal))
            {
                // An unborn HEAD, as on an orphan branch, is listed as the null object id. It names no
                // commit, and handed to git as one it fails every command it reaches.
                var head = line["HEAD ".Length..];
                commit = head.All(character => character == '0') ? null : head;
            }
            else if (line.StartsWith("branch ", StringComparison.Ordinal))
            {
                // git reports a full ref; callers want the branch name they would type.
                branch = StripRefPrefix(line["branch ".Length..]);
            }
            else if (string.Equals(line, "bare", StringComparison.Ordinal))
            {
                bare = true;
            }
            else if (string.Equals(line, "locked", StringComparison.Ordinal))
            {
                lockReason = string.Empty;
            }
            else if (line.StartsWith("locked ", StringComparison.Ordinal))
            {
                lockReason = line["locked ".Length..];
            }
        }

        Flush();
        return new GitWorktreeList(tree, worktrees, unplaced) { UnplacedMain = unplacedMain };
    }

    /// <summary>
    /// The changes <c>git status --porcelain -z</c> printed, read as bytes one to a character: the one reading of its
    /// records, for every status question asked.
    /// </summary>
    /// <param name="output">What git printed.</param>
    /// <exception cref="HarnessException">A record is in a form this build cannot read.</exception>
    private static List<GitStatusEntry> ParseStatus(string output)
    {
        var fields = Records(output);
        var entries = new List<GitStatusEntry>();

        for (var index = 0; index < fields.Length; index++)
        {
            var field = fields[index];

            if (field.Length < 4 || field[2] != ' ')
            {
                throw GitFailure.Of(
                    $"git named a changed path in a form this build cannot read: '{GitName.FromBytes(field).Quoted}'");
            }

            var entry = new GitStatusEntry(field[0], field[1], GitName.FromBytes(field[3..]), Source: null);

            // A rename or copy is one change encoded as two NUL separated fields: the status with the new path, then the
            // original path. Treating the second field as another entry would report one rename as two changes, and the
            // second would have no status prefix at all. Either status column can mark one: a staged rename is marked in
            // the first, and a rename git finds in the work tree, such as that of an intent-to-add file, in the second.
            if (entry.IsRenameOrCopy)
            {
                if (++index >= fields.Length)
                {
                    throw GitFailure.Of($"git named a rename of '{entry.Path.Quoted}' with no path it was renamed from.");
                }

                entry = entry with { Source = GitName.FromBytes(fields[index]) };
            }

            entries.Add(entry);
        }

        return entries;
    }

    /// <summary>The status question whose answer names the commit HEAD names, before every option of what it lists.</summary>
    private static readonly string[] StatusNamingHead = ["status", "--porcelain=v2", "--branch", "--no-ahead-behind", "-z"];

    /// <summary>
    /// The records of a status asked with <see cref="StatusNamingHead"/> that name changes, and the commit its headers say
    /// HEAD names: null where git says there is none yet.
    /// </summary>
    /// <param name="output">What git printed.</param>
    /// <param name="what">What was asked, for the failure.</param>
    /// <param name="head">The commit's full id; null where HEAD names none yet.</param>
    /// <exception cref="HarnessException">No header names a commit, nor says there is none.</exception>
    private static List<string> RecordsAtHead(string output, string what, out string? head)
    {
        const string Commit = "# branch.oid ";
        var records = Records(output);
        var named = records.FirstOrDefault(record => record.StartsWith(Commit, StringComparison.Ordinal))?[Commit.Length..];

        head = named switch
        {
            "(initial)" => null,
            not null when GitObjectId.IsWhole(named) => named,
            _ => throw GitFailure.Of($"Could not {what}: git named no commit HEAD stands on, nor said there is none"),
        };

        return [.. records.Where(record => record[0] != '#')];
    }

    /// <summary>
    /// The changes <paramref name="records"/> name, in the form <c>--porcelain=v2</c> prints them, as <see cref="ParseStatus"/>
    /// reads the other form's: that one lists the tracked paths in the order of their bytes, a conflicted one among them,
    /// where this one lists the conflicted ones after the others.
    /// </summary>
    /// <exception cref="HarnessException">A record is in a form this build cannot read.</exception>
    private static List<GitStatusEntry> ParseStatusOfHead(List<string> records)
    {
        var tracked = new List<(string Bytes, GitStatusEntry Entry)>();
        var untracked = new List<GitStatusEntry>();

        for (var index = 0; index < records.Count; index++)
        {
            var record = records[index];

            // How many fields a record names before its path: an ordinary change eight, a rename or a copy one more, its
            // score, and its source in a record of its own, and a conflicted path ten.
            var fields = record[0] switch { '1' => 8, '2' => 9, 'u' => 10, '?' => 1, _ => 0 };
            var parts = fields == 0 ? [] : record.Split(' ', fields + 1);

            if (parts.Length != fields + 1 || (record[0] != '?' && parts[1].Length != 2))
            {
                throw GitFailure.Of($"git named a changed path in a form this build cannot read: '{GitName.FromBytes(record).Quoted}'");
            }

            var path = GitName.FromBytes(parts[^1]);

            if (record[0] == '?')
            {
                untracked.Add(new GitStatusEntry('?', '?', path, Source: null));
                continue;
            }

            GitName? source = null;

            if (record[0] == '2')
            {
                source = ++index < records.Count
                    ? GitName.FromBytes(records[index])
                    : throw GitFailure.Of($"git named a rename of '{path.Quoted}' with no path it was renamed from.");
            }

            tracked.Add((parts[^1], new GitStatusEntry(Column(parts[1][0]), Column(parts[1][1]), path, source)));
        }

        return [.. tracked.OrderBy(change => change.Bytes, StringComparer.Ordinal).Select(change => change.Entry), .. untracked];

        static char Column(char printed) => printed == '.' ? ' ' : printed;
    }

    /// <summary>
    /// Asks git of a git directory alone, which a submodule's is. The work tree is pointed at the git directory
    /// as well, because a submodule's repository names its checkout in core.worktree, and git stops
    /// when that checkout is gone, even for a question that never reads it. Its configuration can be an
    /// agent's, so nothing is fetched (<see cref="GitOwnSettings.FetchNothing"/>). Named so, git opens it as it stands:
    /// where trees are pinned, it is asked so only where it is a submodule's repository the isolation seals
    /// (<see cref="GitDirectoryPins.Seals"/>), and refused, said, anywhere else in a pinned tree or git directory
    /// (<see cref="GitMirrors.MeetAsync"/>), never asked over what the work wrote there: a submodule's of a repository whose
    /// git directory the work writes is named to no git, which runs in it, over a mirror (<see cref="GitDirectoryPins.Mirrors"/>).
    /// </summary>
    private Task<GitCommandResult> AskRepositoryAsync(string gitDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken, ChildInput? standardInput = null)
        => RunCoreAsync(
            gitDirectory,
            pins?.Mirrors(gitDirectory, _fileSystem) == true ? arguments : [$"--git-dir={gitDirectory}", $"--work-tree={gitDirectory}", .. arguments],
            echoOutput: false,
            indexFile: null,
            standardInput,
            cancellationToken,
            fetches: false);

    /// <summary>Reads the count <c>git rev-list --count</c> printed, or throws when git failed.</summary>
    private static int ReadCount(GitCommandResult result)
    {
        Ensure(result, "count commits");

        var text = result.StandardOutput.Trim();

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            ? count
            : throw GitFailure.Of(
                $"git counted commits in a form this build cannot read: '{text}'");
    }

    /// <summary>
    /// The version the git this client runs names itself by, as <c>git version</c> gives it - "2.47.1.windows.1" - and the
    /// release its first two numbers make, where they make one, its patch read as 0 - a git built from its own sources
    /// may name itself "2.56.GIT": asked of git once, and the answer kept.
    /// </summary>
    /// <exception cref="HarnessException">git could not say its version.</exception>
    private async Task<(string Named, SemanticVersion? Release)> InstalledVersionAsync(string directory, CancellationToken cancellationToken)
    {
        const string Answer = "git version ";

        if (_installed is null)
        {
            var result = await RunQueryAsync(directory, ["version"], cancellationToken).ConfigureAwait(false);

            Ensure(result, "read which git is installed");

            var line = result.OutputLines.FirstOrDefault() ?? string.Empty;
            _installed = line.StartsWith(Answer, StringComparison.Ordinal) ? line[Answer.Length..].Split(' ')[0] : line.Trim();
        }

        var numbers = _installed.Split('.');

        return (_installed, numbers.Length >= 2 && SemanticVersion.TryParse($"{numbers[0]}.{numbers[1]}.0", out var release) ? release : null);
    }

    /// <summary>
    /// Throws when git failed, carrying git's own message. Used where an empty
    /// result would be indistinguishable from a legitimate empty answer.
    /// </summary>
    private static void Ensure(GitCommandResult result, string what)
    {
        if (!result.Succeeded)
        {
            throw GitFailure.Of(
                $"Could not {what}: {result.FailureSentence}", met: result);
        }
    }

    /// <summary>
    /// Distinguishes git's "not a repository" answer from a genuine failure to run.
    /// git reports the former on stderr in a recognisable form (<see cref="NotARepositoryAnswers"/>); everything else
    /// (dubious ownership, a corrupt config, an unreadable object store, a timeout) is a
    /// failure whose own message tells the user what to do.
    /// </summary>
    private static void EnsureNotAnError(GitCommandResult result, string directory)
    {
        if (!result.TimedOut && SaysNoRepository(result))
        {
            return;
        }

        throw GitFailure.Of(CouldNotInspect(directory, result), met: result);
    }

    /// <summary>
    /// What is said where git could not inspect <paramref name="directory"/>, in git's own words: by a refusal
    /// (<see cref="EnsureNotAnError"/>) and by an answer that tells of no work tree there (<see cref="TopOfWorkTreeAsync"/>).
    /// </summary>
    private static string CouldNotInspect(string directory, GitCommandResult result)
        => $"git could not inspect '{directory}': {result.FailureSentence}";

    /// <summary>Reduces a full ref to the branch name a person would type.</summary>
    private static string StripRefPrefix(string reference)
        => reference.StartsWith("refs/heads/", StringComparison.Ordinal)
            ? reference["refs/heads/".Length..]
            : reference;

    /// <summary>
    /// A place git printed - <paramref name="spelled"/>, as git spells it, never trimmed, for a name may end in a space -
    /// made whole by the one reading of a place (<see cref="PlatformPaths.MadeWhole"/>), from <paramref name="from"/>, the
    /// directory git answered in or reads it from, where it is relative there: in the platform's own separator form with no
    /// separator after it, so a path git answers, with forward slashes, compares equal to one the harness built from it.
    /// Refused where that reading makes none of it - no whole path, or a form Windows reads as another place, as a
    /// directory whose last name ends in a space - never trimmed into another place, in one sentence ending in a full stop,
    /// which a caller may follow with its own, the remedy after a semicolon: moving
    /// what is there or setting the setting whose value git printed, one or the other (<see cref="GitPlaceRemedy"/>).
    /// The one reading of every place git answers a command of the tool's - where something is, and a setting's value -
    /// that refuses the command where it is none, whichever reader asked git for it. Three readers of places git prints read
    /// them by the same reading of a place (<see cref="PlatformPaths.TryMadeWhole"/>, <see cref="PlatformPaths.MadeWhole"/>)
    /// but not through this, for none refuses a command over one: the worktree list (<see cref="ParseWorktrees"/>), which
    /// hands one it cannot place out apart for each reader of the list to say or refuse (<see cref="UnplacedWorktree"/>);
    /// the isolation's places of a tree and its configuration files (<see cref="Agents.Isolation.AgentIsolation"/>), one of
    /// which keeps a launch from any isolation, naming the setting that moves it; and the alternates <c>count-objects</c>
    /// prints (<see cref="Repository.AgentRepositoryMark.BorrowsAsync"/>), one of which no reader can tell is never the
    /// object directory asked about.
    /// </summary>
    /// <param name="spelled">The place as git printed it.</param>
    /// <param name="asked">What git answered it for, as the refusal says it: <c>for the top of the work tree of 'x'</c>.</param>
    /// <param name="remedy">What the refusal asks of the person: what is moved, or the setting set.</param>
    /// <param name="directory">Whether it names a directory, which programs join names to; else a file, opened as it is spelt.</param>
    /// <param name="from">The directory git answered in, or reads it from, which a relative place is read from; none where git printed it whole.</param>
    /// <param name="rootedBelowFrom">
    /// Whether a place rooted with no drive - <c>\x</c>, <c>/x</c> on Windows - is read from <paramref name="from"/> too, as
    /// git-lfs reads its store (fs/fs.go, <c>New</c>: <c>filepath.Join(GitStorageDir, lfsdir)</c> unless
    /// <c>filepath.IsAbs(lfsdir)</c>, which on Windows holds only with a volume); else from the root of the drive it is read
    /// on, as git reads one. A drive's letter and colon with no separator after them is read as git reads it either way.
    /// </param>
    /// <exception cref="HarnessException">That reading makes none of it (<see cref="GitFailure.Exit"/>).</exception>
    internal static string Placed(string spelled, string asked, GitPlaceRemedy remedy, bool directory = true, string? from = null, bool rootedBelowFrom = false)
    {
        ArgumentNullException.ThrowIfNull(remedy);

        var gitOnWindows = OperatingSystem.IsWindows();
        var read = from is null ? spelled
            : rootedBelowFrom && Path.IsPathRooted(spelled) && !Path.IsPathFullyQualified(spelled) && !PlatformPaths.NamesADrive(spelled) ? Path.Join(from, spelled)
            : Path.Combine(from, spelled);

        return PlatformPaths.TryMadeWhole(read, gitOnWindows, directory, out var whole, out var why)
            ? whole
            : throw GitFailure.Of($"{PlatformPaths.Untold($"git answered '{spelled}' {asked}", why)}; {remedy.For(read)}.");
    }

    /// <summary>
    /// The place git printed in <paramref name="result"/>, a success, as git spells it: its first line, or - where git ends
    /// each answer with a NUL (<paramref name="nul"/>, <c>-z</c>) - what is before its first NUL, so no line break in a
    /// value ends it early. Refused where git printed none - no place at all, never read as an empty one, which joined to
    /// the directory git ran in is that directory itself.
    /// </summary>
    /// <param name="result">git's successful answer.</param>
    /// <param name="asked">What git was asked it for, as the refusal says it: <c>for where it keeps index in 'x'</c>.</param>
    /// <param name="nul">Whether git ends its answer with a NUL; else with a line break.</param>
    /// <exception cref="HarnessException">git printed no line, or no NUL (<see cref="GitFailure.Exit"/>).</exception>
    internal static string PlaceAnswered(GitCommandResult result, string asked, bool nul = false)
    {
        string? place;

        if (nul)
        {
            var end = result.StandardOutput.IndexOf('\0');
            place = end >= 0 ? result.StandardOutput[..end] : null;
        }
        else
        {
            place = result.OutputLines.FirstOrDefault();
        }

        return place ?? throw GitFailure.Of($"git answered nothing {asked}, so no place of it can be told.");
    }

    /// <summary>How a command that runs the repository's hooks on purpose runs: inside an isolation or none, and the values its environment is given.</summary>
    /// <param name="Isolation">The operating system's isolation it runs inside; null for none.</param>
    /// <param name="Values">Variables set in its environment, by name.</param>
    private sealed record HookRun(ProcessIsolation? Isolation, IReadOnlyDictionary<string, string> Values);
}
