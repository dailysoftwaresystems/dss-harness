using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <inheritdoc cref="IGitClient"/>
/// <param name="processRunner">Runs git.</param>
/// <param name="output">Where git's own output is echoed, for the commands that echo it.</param>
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
public sealed partial class GitClient(
    IProcessRunner processRunner,
    IHarnessOutput output,
    IFilePermissions? filePermissions = null,
    GitLocalVariables? localVariables = null,
    IFileSystem? fileSystem = null,
    IHostPlatform? platform = null,
    GitDirectoryPins? pins = null,
    GitMirrors? mirrors = null,
    bool filtersRun = true) : IGitClient
{
    private const string GitExecutable = "git";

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
    /// What the index a copy's staging builds is called, beside the index git reads. Nothing else writes
    /// a file of this name, so one a stopped sync left, and the lock git took on it, are this tool's own.
    /// </summary>
    private const string StagingIndexSuffix = ".harness-sync";

    /// <summary>
    /// What the record a staging leaves beside the index while it is git's lock is called (<see cref="StagingIndexSuffix"/>
    /// and this): what its file is and what it holds, written before it is renamed to the lock and removed once the lock is
    /// renamed over the index or let go - so a lock that is that very file, holding those very bytes, is a lock of this tool's
    /// own that a sync stopped between the two renames left, and no other git's.
    /// </summary>
    private const string TakenLockSuffix = ".taken";

    /// <summary>
    /// How git says a directory is in no repository it can open: in none at all, or below a .git file naming one that is
    /// not there - in its own words since git 2.56, where older git said "not a git repository" for that too.
    /// </summary>
    private static readonly string[] NotARepositoryAnswers = ["not a git repository", "gitfile does not point to a valid repository"];

    private readonly IProcessRunner _processRunner = processRunner;
    private readonly IHarnessOutput _output = output;
    private readonly IFilePermissions _filePermissions = filePermissions ?? FilePermissionsFactory.Create();
    private readonly GitLocalVariables _localVariables = localVariables ?? new GitLocalVariables(processRunner);
    private readonly IFileSystem _fileSystem = fileSystem ?? new PhysicalFileSystem(filePermissions ?? FilePermissionsFactory.Create());
    private readonly PlatformId _system = (platform ?? new HostPlatform()).Current;
    private readonly GitMirrors _mirrors = mirrors ?? new GitMirrors(fileSystem ?? new PhysicalFileSystem(filePermissions ?? FilePermissionsFactory.Create()));

    /// <summary>The version the git this client runs names itself by, once read (<see cref="InstalledVersionAsync"/>).</summary>
    private string? _installed;

    /// <summary>Whether the filters the configuration names run where the repository's attributes name them.</summary>
    internal bool FiltersRun => filtersRun;

    public bool IsInstalled() => _processRunner.FindExecutable(GitExecutable) is not null;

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
        var result = await RunQueryAsync(
            directory,
            ["rev-parse", "--show-toplevel"],
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            EnsureNotAnError(result, directory);
            return null;
        }

        var root = result.StandardOutput.Trim();
        if (root.Length == 0)
        {
            // Older git answers a bare repository with success and no output.
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"git found a repository at '{directory}' but reported no working tree for it.");
        }

        return NormalizeDirectory(root);
    }

    public async Task<GitWorktree?> GetMainWorktreeAsync(
        string directory,
        CancellationToken cancellationToken = default)
    {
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
        var worktrees = ParseWorktrees(result.StandardOutput);

        if (worktrees.Count == 0)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"git listed no worktrees of '{directory}' (exit code {result.ExitCode}, no answer at all)");
        }

        // git always lists the main worktree first - named for the git directory its worktrees share:
        // that directory's parent, where it is called .git, and the directory itself otherwise, which is
        // no checkout. A submodule's is named so, kept under its superproject's .git/modules, and so is
        // one made apart from its checkout with --separate-git-dir.
        return worktrees.FirstOrDefault() is { IsBare: false } main
            && await IsGitDirectoryAsync(main.Path, cancellationToken).ConfigureAwait(false)
            ? await CheckoutOfAsync(directory, main, worktrees, cancellationToken).ConfigureAwait(false)
            : worktrees.FirstOrDefault();
    }

    /// <summary>
    /// Whether <paramref name="path"/>, as git spells a worktree it lists, is a git directory itself: git
    /// asked there names it as its own git directory, where a checkout's is the <c>.git</c> in it.
    /// <see langword="false"/> where git cannot say.
    /// </summary>
    /// <remarks>
    /// Asked where the git directory is, never with <c>--is-inside-git-dir</c>: in a submodule's git
    /// directory, whose <c>core.worktree</c> names its checkout, git 2.43 answers that false and git 2.55
    /// true. <c>--absolute-git-dir</c> resolves the path as the list does, so the two compare as written.
    /// </remarks>
    private async Task<bool> IsGitDirectoryAsync(string path, CancellationToken cancellationToken)
    {
        var result = await RunQueryAsync(path, ["rev-parse", "--absolute-git-dir"], cancellationToken).ConfigureAwait(false);

        return result.Succeeded
            && result.StandardOutput.Trim() is { Length: > 0 } gitDirectory
            && string.Equals(NormalizeDirectory(gitDirectory), path, StringComparison.Ordinal);
    }

    /// <summary>
    /// The main worktree git named <paramref name="listed"/>, its git directory: the checkout that
    /// directory's configuration records, as a submodule's <c>core.worktree</c> does - or, where it
    /// records none, as <c>--separate-git-dir</c> leaves it, the tree at <paramref name="directory"/>
    /// where <paramref name="worktrees"/> lists it as no linked worktree. <see langword="null"/> where
    /// neither says which checkout it is.
    /// </summary>
    private async Task<GitWorktree?> CheckoutOfAsync(
        string directory,
        GitWorktree listed,
        IReadOnlyList<GitWorktree> worktrees,
        CancellationToken cancellationToken)
    {
        var recorded = await RunQueryAsync(listed.Path, ["rev-parse", "--show-toplevel"], cancellationToken).ConfigureAwait(false);

        if (recorded.Succeeded && recorded.StandardOutput.Trim() is { Length: > 0 } checkout)
        {
            return listed with { Path = NormalizeDirectory(checkout) };
        }

        // git spells a worktree it lists as it spells the top of one it is asked from.
        var here = await GetRepositoryRootAsync(directory, cancellationToken).ConfigureAwait(false);

        return here is not null && !worktrees.Skip(1).Any(worktree => string.Equals(worktree.Path, here, StringComparison.Ordinal))
            ? listed with { Path = here }
            : null;
    }

    public async Task<bool> IsDirtyAsync(string directory, CancellationToken cancellationToken = default)
    {
        var entries = await GetStatusAsync(directory, cancellationToken).ConfigureAwait(false);
        return entries.Count > 0;
    }

    public Task<IReadOnlyList<GitStatusEntry>> GetStatusAsync(string directory, CancellationToken cancellationToken = default)
        => StatusAsync(directory, "normal", cancellationToken);

    public async Task<bool> IgnoresCaseAsync(string directory, CancellationToken cancellationToken = default)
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
    /// </remarks>
    private async Task<IReadOnlyList<GitStatusEntry>> StatusAsync(string directory, string untracked, CancellationToken cancellationToken)
    {
        var result = await RunForBytesAsync(
            directory,
            ["--no-optional-locks", "status", "--porcelain", "-z", $"--untracked-files={untracked}", GitOwnSettings.SubmoduleCommits],
            cancellationToken).ConfigureAwait(false);

        // An empty list must mean "nothing changed", never "the question failed": a caller reads it as a clean tree and
        // proceeds over uncommitted work.
        Ensure(result, "read the repository status");

        var entries = ParseStatus(result.StandardOutput);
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

        // Where the repository says it ignores case, git already finds an untracked name in the index in any case.
        if (files.Count == 0 || await IgnoresCaseAsync(directory, cancellationToken).ConfigureAwait(false))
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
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

        var lines = result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r'))
            .ToList();

        if (lines.Count != commits.Count + pairs.Count)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"git answered {ReportText.Counted(lines.Count, "line")} for the {commits.Count + pairs.Count} it was asked about {about}, so {untold} cannot be told.");
        }

        for (var at = 0; at < commits.Count; at++)
        {
            if (!lines[at].StartsWith("commit ", StringComparison.Ordinal))
            {
                throw new HarnessException(HarnessExit.CommandFailed, $"git cannot read commit {commits[at]}, so {untold} cannot be told: {lines[at]}");
            }
        }

        // An answer is the object's type and id; anything else is git's word that the commit holds nothing there.
        return [.. lines.Skip(commits.Count).Select(line => line.Split(' ') is [var type and ("blob" or "tree" or "commit" or "tag"), var id] ? (type, id) : ((string Type, string Id)?)null)];
    }

    public async Task<IReadOnlyList<GitWorktree>> ListWorktreesAsync(
        string directory,
        CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(
            directory,
            ["worktree", "list", "--porcelain"],
            cancellationToken: cancellationToken).ConfigureAwait(false);

        // Reporting an empty list would read as "this repository has no worktrees",
        // which is a different answer from "I could not find out".
        Ensure(result, "list the worktrees");

        return ParseWorktrees(result.StandardOutput);
    }

    public async Task<GitLocation?> GetLocationAsync(
        string directory,
        CancellationToken cancellationToken = default)
    {
        var result = await RunQueryAsync(
            directory,
            ["rev-parse", "--show-prefix", "--absolute-git-dir"],
            cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            EnsureNotAnError(result, directory);
            return null;
        }

        // Read by position: at the root of a work tree the prefix is an empty line, and
        // dropping empty lines would take the git directory for the prefix.
        var lines = result.StandardOutput.Split('\n');

        if (lines.Length < 2 || lines[1].TrimEnd('\r').Length == 0)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"git did not report where '{directory}' sits in its repository.");
        }

        return new GitLocation(lines[0].TrimEnd('\r'), NormalizeDirectory(lines[1].TrimEnd('\r')));
    }

    public async Task IndexExactlyAsync(
        string directory,
        IReadOnlyCollection<string> paths,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(paths);

        // Its own index and no other. A directory inside another repository's work tree is part of that
        // repository: staging there puts these files into a history that is not theirs, and takes out
        // whatever that repository tracks below the directory.
        if (await GetLocationAsync(directory, cancellationToken).ConfigureAwait(false) is not { Prefix.Length: 0 })
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"'{directory}' is not the top of a git repository of its own, so nothing was staged there: git "
                + "finds it inside another repository's work tree, or in none, and staging would write that "
                + "repository's index.");
        }

        var index = await GetIndexFileAsync(directory, cancellationToken).ConfigureAwait(false);
        var staging = index + StagingIndexSuffix;
        var name = Path.GetFileName(index);

        // A lock on the index a sync of this tool's own left between its two renames below - provably its own, by the record
        // it wrote first - is let go before anything is built; every other lock is a git's that may still run, met below.
        try
        {
            using var held = IndexDirectory(directory, index);
            LetGoOwnLeftLock(held, name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"The lock on '{index}' a staging that stopped part way left could not be let go: {ex.Message}");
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
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new HarnessException(
                    HarnessExit.CommandFailed,
                    $"'{left}', left by a staging that stopped part way, could not be removed: {ex.Message}");
            }
        }

        var wanted = paths
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Where(path => File.Exists(Path.Combine(directory, path)))
            .ToList();

        // Each file's bytes as they stand, through no filter and no line-ending conversion. Staging a file runs it
        // through the filters and conversions the repository's attributes name, under whatever git configuration the
        // machine has, and a filter that fails fails the whole staging: a host that set Git LFS up where a
        // non-interactive shell cannot find it, or one that refuses a line ending conversion it cannot undo, then
        // failed every sync. Nothing here needs what a filter makes of a file: the index names the files a tree holds,
        // and a build reads each one's bytes itself.
        var ids = await HashAsync(directory, wanted, new Hashing(Written: true, Filtered: false), "read what the tree holds", cancellationToken).ConfigureAwait(false);
        var modes = await ModesAsync(directory, wanted, cancellationToken).ConfigureAwait(false);

        // Built afresh in an index of this tool's own, and put in place whole. Staging into the index git
        // reads took its lock, and a sync stopped part way - a dropped connection kills git where it
        // stands - left that lock behind for good: every sync after it that changed a file failed. What is
        // left of this one is removed above, and what git reads is only ever a finished index.
        var emptied = await RunWithIndexAsync(directory, staging, ["read-tree", "--empty"], null, cancellationToken)
            .ConfigureAwait(false);

        Ensure(emptied, "start the index afresh");

        if (wanted.Count > 0)
        {
            // The paths travel on standard input, NUL-separated, so no list of them outgrows a command
            // line and no name is read as an option or a pathspec.
            var entries = new StringBuilder();

            for (var at = 0; at < wanted.Count; at++)
            {
                entries.Append(modes[at]).Append(' ').Append(ids[at]).Append(" 0\t").Append(wanted[at]).Append('\0');
            }

            var written = await RunWithIndexAsync(
                    directory,
                    staging,
                    ["update-index", "-z", "--index-info"],
                    entries.ToString(),
                    cancellationToken)
                .ConfigureAwait(false);

            Ensure(written, "write the index");
        }

        // Put in place by git's own lock protocol, through the index's directory held, never by the path alone: the staging
        // renamed to the index's lock where none is there - a git that holds it, or may, is never written past, nor writes
        // past this - and the lock renamed over the index. What it is and holds is recorded first, so a sync stopped between
        // the two renames leaves a lock provably its own, which the next lets go. Where the tree is one an isolated agent
        // works over, git wrote the staging in the mirror, and the way back carried it in.
        try
        {
            using var held = IndexDirectory(directory, index);
            var taken = name + StagingIndexSuffix + TakenLockSuffix;
            var record = Convert.ToHexString(held.IdentityOf(name + StagingIndexSuffix) ?? []) + "\n" + DigestOf(held, name + StagingIndexSuffix) + "\n";
            held.Write(taken, stream => stream.Write(Encoding.ASCII.GetBytes(record)), durable: true);

            try
            {
                held.Move(name + StagingIndexSuffix, held, name + ".lock", replace: false);
            }
            catch (IOException) when (held.KindOf(name + ".lock") is not PathKind.None)
            {
                // Another git's lock, which may still be writing the index: nothing of this staging's is left behind.
                held.DeleteFile(taken);
                held.DeleteFile(name + StagingIndexSuffix);

                throw new HarnessException(
                    HarnessExit.CommandFailed,
                    $"The index built for '{directory}' could not replace '{index}': '{index}.lock' is there - a git that may still "
                    + "run there holds the index's lock - and git's own protocol writes nothing past it. Once no git runs in "
                    + $"'{directory}', remove '{index}.lock' and run again.");
            }

            try
            {
                held.Move(name + ".lock", held, name, replace: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The lock this staging took let go, so no git meets it; where it cannot be, its record stays, and the next
                // sync lets it go.
                held.DeleteFile(name + ".lock");
                held.DeleteFile(taken);
                throw;
            }

            held.DeleteFile(taken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"The index built for '{directory}' could not replace '{index}': {ex.Message}");
        }
    }

    /// <summary>
    /// Lets go the lock on the index named <paramref name="name"/> of <paramref name="held"/> that a sync of this tool's own
    /// left between renaming its staging to the lock and the lock over the index, where its record (<see cref="TakenLockSuffix"/>)
    /// is there: only a lock that is the very file the record names, holding the very bytes it records - one no other git
    /// made, since git makes its lock a new file - and the record itself. A lock of any other git's stays as it is.
    /// </summary>
    /// <exception cref="IOException">The lock or the record could not be read or removed.</exception>
    private static void LetGoOwnLeftLock(HeldDirectory held, string name)
    {
        var taken = name + StagingIndexSuffix + TakenLockSuffix;
        var locked = name + ".lock";

        if (held.KindOf(taken) is not PathKind.File)
        {
            return;
        }

        string[] record;

        using (var read = new StreamReader(held.OpenRead(taken), Encoding.ASCII))
        {
            record = read.ReadToEnd().Split('\n');
        }

        if (record is [{ Length: > 0 } identity, { Length: > 0 } digest, ""]
            && held.KindOf(locked) is PathKind.File
            && held.IdentityOf(locked) is { } lockIdentity
            && string.Equals(Convert.ToHexString(lockIdentity), identity, StringComparison.Ordinal)
            && string.Equals(DigestOf(held, locked), digest, StringComparison.Ordinal))
        {
            held.DeleteFile(locked);
        }

        held.DeleteFile(taken);
    }

    /// <summary>The SHA-256 of the regular file <paramref name="name"/> of <paramref name="held"/>, in hexadecimal.</summary>
    /// <exception cref="IOException">It is no regular file, or could not be read.</exception>
    private static string DigestOf(HeldDirectory held, string name)
    {
        using var read = held.OpenRead(name);
        return Convert.ToHexString(SHA256.HashData(read));
    }

    /// <summary>
    /// The directory <paramref name="index"/> of the repository at <paramref name="directory"/> is in, held by its handle from
    /// the repository's top where it is below it - its <c>.git</c> a link refused where the work writes the tree, and followed
    /// where none does (<see cref="GitDirectoryFiles"/>) - and from itself where it is elsewhere, a linked worktree's: where
    /// the tool itself writes the files of an index.
    /// </summary>
    private HeldDirectory IndexDirectory(string directory, string index) => GitDirectoryFiles.Held(_fileSystem, directory, index, WorkWrites);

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
            Discard(index);
            Discard(index + ".lock");
        }
    }

    /// <summary>
    /// Removes <paramref name="path"/>, a file of one question's own in the system's temporary directory, where it is
    /// there and can be: one that cannot is left for the system to clear, and nothing is raised for it.
    /// </summary>
    /// <remarks>
    /// Never a removal that raises: raised from a <see langword="finally"/> it would take the place of whatever the
    /// question itself had failed with - git's own words for why a comparison could not be made - and fail a comparison
    /// that had been made.
    /// </remarks>
    internal static void Discard(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing reads it again: its name is this question's alone.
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

            var answers = hashed.StandardOutput
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.TrimEnd('\r'))
                .ToList();

            if (answers.Count != together.Count)
            {
                throw new HarnessException(
                    HarnessExit.CommandFailed,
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

    /// <summary>The mode git itself would record for each of <paramref name="paths"/>, in the same order.</summary>
    /// <remarks>
    /// Where the repository trusts file modes - <c>core.filemode</c>, which git sets false where the
    /// file system keeps none - a file is executable as its execute bit says. Where it does not, an entry
    /// the index already holds keeps its mode, and a file new to it is not executable.
    /// </remarks>
    private async Task<IReadOnlyList<string>> ModesAsync(
        string directory,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken)
    {
        var trusted = await RunQueryAsync(
                directory,
                ["config", "--bool", "--get", "core.filemode"],
                cancellationToken)
            .ConfigureAwait(false);

        // Unset is git's own default, which trusts them.
        var trustsModes = !trusted.Succeeded || !string.Equals(trusted.StandardOutput.Trim(), "false", StringComparison.Ordinal);

        var held = trustsModes
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : (await ListIndexAsync(directory, cancellationToken).ConfigureAwait(false))
                .Where(entry => entry.Stage == 0 && entry.IsRegularFile)
                .GroupBy(entry => entry.Path, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First().Mode, StringComparer.Ordinal);

        return
        [
            .. paths.Select(path => trustsModes
                ? _filePermissions.IsExecutable(Path.Combine(directory, path)) ? "100755" : "100644"
                : held.GetValueOrDefault(path, "100644")),
        ];
    }

    public Task<string> GetIndexFileAsync(string directory, CancellationToken cancellationToken = default)
        => GitPathAsync(directory, "index", "find the index", cancellationToken);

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
        var result = await RunQueryAsync(
            directory,
            ["rev-parse", "--resolve-git-dir", path],
            cancellationToken).ConfigureAwait(false);

        if (result.Succeeded)
        {
            return NormalizeDirectory(result.StandardOutput.Trim());
        }

        // "not a gitdir" is git's answer that the path is no repository; any other failure is git
        // unable to look, which must not read as a directory holding nothing.
        if (!result.TimedOut && result.StandardError.Contains("not a gitdir", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        throw new HarnessException(
            HarnessExit.CommandFailed,
            $"git could not tell whether '{path}' is a repository: {result.FailureMessage}");
    }

    public async Task<int> CountCommitsAsync(
        string directory,
        IReadOnlyList<string> revisions,
        CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(
            directory,
            ["rev-list", "--count", .. revisions],
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ReadCount(result);
    }

    public async Task<int> CountRepositoryCommitsAsync(
        string gitDirectory,
        IReadOnlyList<string> revisions,
        CancellationToken cancellationToken = default)
    {
        var result = await AskRepositoryAsync(
            gitDirectory,
            // The '--' ends the revisions: this command runs in the git directory, whose work tree it
            // also is, where a file named HEAD always sits - and a git that reads a name both ways
            // refuses it rather than guessing (measured on git 2.45.1: "fatal: ambiguous argument
            // 'HEAD': both revision and filename", where later releases take the revision). Every
            // revision is a revision; no path follows.
            ["rev-list", "--count", .. revisions, "--"],
            cancellationToken).ConfigureAwait(false);

        return ReadCount(result);
    }

    public async Task<IReadOnlyList<GitTouch>> CountTouchesAsync(
        string directory,
        string from,
        string to,
        IReadOnlyList<string> paths,
        StringComparison comparison,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(from);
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
                    "--no-color", "--no-show-signature", "--no-relative", "--format=@%H", $"{from}..{to}",
                ],
                cancellationToken)
            .ConfigureAwait(false);

        Ensure(result, $"count the commits between {from} and {to} that touched {ReportText.Counted(paths.Count, "path")}");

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
                throw new HarnessException(
                    HarnessExit.CommandFailed,
                    $"git answered the commits between {from} and {to} in a shape this build cannot read.");
            }

            // A status names one path, a rename or a copy two - the path it came from and the path it moved to, which
            // is the one the count follows. A path that is not UTF-8 cannot be one of the paths asked for by name.
            var status = record.Trim();
            var takes = status.StartsWith('R') || status.StartsWith('C') ? 2 : 1;
            var named = records[Math.Min(at, records.Length - 1)..Math.Min(at + takes, records.Length)];

            if (named.Length < takes)
            {
                throw new HarnessException(
                    HarnessExit.CommandFailed,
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
            _ => throw new HarnessException(
                HarnessExit.CommandFailed,
                $"Could not look for a stash in '{gitDirectory}': {result.FailureMessage}"),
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
            _ => throw new HarnessException(
                HarnessExit.CommandFailed,
                $"Could not determine whether '{path}' is ignored: {result.FailureMessage}"),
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
            throw new HarnessException(HarnessExit.CommandFailed, $"Could not ask git {asked}: {result.FailureMessage}");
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
                    throw new HarnessException(HarnessExit.CommandFailed, $"Could not ask git {asked}: {answer.FailureMessage}");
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
            throw new HarnessException(
                HarnessExit.CommandFailed,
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
                throw new HarnessException(
                    HarnessExit.CommandFailed,
                    $"git answered about '{answered}' where it was asked about '{Literally(path)}'.");
            }

            if (source.Length == 0)
            {
                decisions.Add(new IgnoreDecision(path, null, 0, null));
                continue;
            }

            if (!int.TryParse(fields[(index * 4) + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var line))
            {
                throw new HarnessException(
                    HarnessExit.CommandFailed,
                    $"git answered which rule decides '{path}' in a form this build cannot read: "
                    + $"'{fields[(index * 4) + 1]}' is not a line number.");
            }

            decisions.Add(new IgnoreDecision(path, source, line, pattern));
        }

        return decisions;
    }

    public async Task<string?> ResolveCommitAsync(
        string directory,
        string reference,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);

        // --end-of-options keeps a reference that starts with a dash from being read as an option,
        // and ^{commit} refuses a tag or tree that is not a commit.
        var result = await RunAsync(
            directory,
            ["rev-parse", "--verify", "--quiet", "--end-of-options", reference + "^{commit}"],
            cancellationToken: cancellationToken).ConfigureAwait(false);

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

        throw new HarnessException(
            HarnessExit.CommandFailed,
            $"Could not resolve '{reference}': {result.FailureMessage}");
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
            throw new HarnessException(HarnessExit.CommandFailed, $"git could not read the commit {commit}: {result.FailureMessage}");
        }

        return [.. result.StandardOutput.Split('\n')
            .TakeWhile(line => line.Length > 0)
            .Where(line => line.StartsWith("parent ", StringComparison.Ordinal))
            .Select(line => line["parent ".Length..].Trim())];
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
                    throw new HarnessException(
                        HarnessExit.CommandFailed,
                        $"git found nothing {named} share, and could not say whether this clone holds their whole history: {answer}");
            }
        }

        throw new HarnessException(
            HarnessExit.CommandFailed,
            $"Could not find where {named} part: {result.FailureMessage}");
    }

    public async Task<IReadOnlyList<string>> ListMergeHeadsAsync(string directory, CancellationToken cancellationToken = default)
    {
        // One line per commit coming in: an octopus merge brings several.
        var path = await GitPathAsync(directory, "MERGE_HEAD", "find where git records a merge in progress", cancellationToken).ConfigureAwait(false);

        // Read through its directory held, a pipe the work put there refused (GitDirectoryFiles), never waited on; none
        // there - the merge finished, or given up, between the look and the read - is no merge.
        try
        {
            return GitDirectoryFiles.Read(_fileSystem, directory, path, WorkWrites) is { } read
                ? [.. Encoding.UTF8.GetString(read).Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)]
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"Could not read '{path}', where git records the merge in progress: {ex.Message.TrimEnd('.')}.");
        }
    }

    public async Task<bool?> IsShallowAsync(string directory, CancellationToken cancellationToken = default)
        => (await ShallowAnswerAsync(directory, cancellationToken).ConfigureAwait(false)).Shallow;

    /// <summary>
    /// Whether the clone at <paramref name="directory"/> is shallow, or <see langword="null"/> where git could not say,
    /// with git's answer in words for a message: its failure, or output that is neither answer - the option itself,
    /// which a git older than 2.15 echoes back.
    /// </summary>
    private async Task<(bool? Shallow, string Answer)> ShallowAnswerAsync(string directory, CancellationToken cancellationToken)
    {
        var result = await RunAsync(
            directory,
            ["rev-parse", "--is-shallow-repository"],
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            return (null, result.FailureMessage);
        }

        return result.StandardOutput.Trim() switch
        {
            "true" => (true, "true"),
            "false" => (false, "false"),
            var other => (null, $"'{other}'"),
        };
    }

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

            if ((await ParentsNamedByAsync(directory, otherCommit, cancellationToken).ConfigureAwait(false)).Contains(firstCommit, StringComparer.Ordinal))
            {
                return firstCommit;
            }

            otherCommits.Add(otherCommit);
        }

        // The other way round against one commit alone: measured against a merge, first may share more with a commit
        // merged in than with the parent it names.
        return otherCommits is [var only]
            && (await ParentsNamedByAsync(directory, firstCommit, cancellationToken).ConfigureAwait(false)).Contains(only, StringComparer.Ordinal)
            ? only
            : null;
    }

    /// <summary>
    /// The parents <paramref name="commit"/>'s own object names, read from the object itself: where a shallow clone cut
    /// the history behind it, every view of the history answers that it has none.
    /// </summary>
    private async Task<IReadOnlyList<string>> ParentsNamedByAsync(string directory, string commit, CancellationToken cancellationToken)
    {
        var result = await RunAsync(directory, ["cat-file", "commit", commit], cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"Could not read commit {commit}: {result.FailureMessage}");
        }

        // The header ends at the first empty line, before the message, which may hold anything.
        return [.. result.StandardOutput
            .Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .TakeWhile(line => line.Length > 0)
            .Where(line => line.StartsWith("parent ", StringComparison.Ordinal))
            .Select(line => line["parent ".Length..].Trim())];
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
        var path = relativePath.Replace(Path.DirectorySeparatorChar, '/');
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
    /// <exception cref="HarnessException">One of them is listed, and could not be read (<see cref="HarnessExit.CommandFailed"/>).</exception>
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
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);

        var result = await RunForBytesAsync(directory, ["ls-tree", "-r", "-z", "--full-tree", commit], cancellationToken)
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
                : throw new HarnessException(
                    HarnessExit.CommandFailed,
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
        NestedRepository? nested = null)
        => RunCoreAsync(
            directory,
            arguments,
            echoOutput: false,
            indexFile: null,
            standardInput,
            cancellationToken,
            Encoding.Latin1,
            objects,
            nested: nested);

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
    private async Task<IReadOnlyList<(string Type, string Content)?>> ReadBatchAsync(
        string directory,
        IReadOnlyList<string> names,
        string what,
        ObjectStore? store,
        CancellationToken cancellationToken)
    {
        if (names.Count == 0)
        {
            return [];
        }

        var result = await RunForBytesAsync(directory, ["cat-file", "--batch"], cancellationToken, string.Join('\n', names) + '\n', store)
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
    /// <exception cref="HarnessException">The commit could not be read (<see cref="HarnessExit.CommandFailed"/>).</exception>
    private static void CommitRead(string? type, string what)
    {
        if (type != "commit")
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"Could not {what}: git cannot read that commit.");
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
        CancellationToken cancellationToken = default)
        => RunCoreAsync(
            directory,
            arguments,
            echoOutput: false,
            indexFile: null,
            standardInput: null,
            cancellationToken,
            limit: limit,
            hooks: new HookRun(isolation, values ?? new Dictionary<string, string>(StringComparer.Ordinal)));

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
        IReadOnlyList<(string Name, string Value)>? settings = null)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        // Without these, an operation that decides to ask for credentials - git's own prompt, or a credential manager's
        // window - blocks forever with no output. A hang is the one failure this tool cannot report, so git is told up
        // front that nobody is watching.
        var environment = new Dictionary<string, string?>(StringComparer.Ordinal);
        UnattendedCommands.Apply(environment);

        // What a stop of git could not reach or end is said under git, by the command line asked for: the settings the tool
        // adds of its own below name nothing the caller asked.
        var asked = $"'{GitExecutable} {string.Join(' ', arguments)}'";
        Action<string> say = line => _output.Warn(GitExecutable, line);

        // No git of the tool's starts in, or names, a repository of the work's own: a place a launch's work writes that no
        // pinned tree covers (GitMirrors.InTheWorks) - before every other rule, hooked or not, over a mirror or not.
        if (GitMirrors.InTheWorks(pins, directory, arguments) is { } theWorks)
        {
            say(theWorks);

            return new GitCommandResult(Refused, string.Empty, theWorks, TimedOut: false);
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
                    over: over)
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
        Func<string?>? back = null;
        GitAnswered? mapped = null;

        // A hooked git runs over the tree itself, so only where the pins let it (GitMirrors.Hooked).
        if (hooks is not null && GitMirrors.Hooked(pins, directory, arguments) is { } unhooked)
        {
            say(unhooked);

            return new GitCommandResult(Refused, string.Empty, unhooked, TimedOut: false);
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
                (remotes, legacy) => ReachAsync(askedIn, remotes, legacy, cancellationToken),
                say).ConfigureAwait(false);

            if (met.Refused is { } refused)
            {
                say(refused);

                return new GitCommandResult(Refused, string.Empty, refused, TimedOut: false);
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

            if (nested is not null || !fetches)
            {
                GitOwnSettings.FetchNothing(environment);
            }

            // As the index is: an object directory a caller asks for is set once the inherited one is gone. What git writes
            // goes there, and the repository's own objects are still read, beside it.
            if (objects is not null)
            {
                environment["GIT_OBJECT_DIRECTORY"] = objects.Directory;
                environment["GIT_ALTERNATE_OBJECT_DIRECTORIES"] = objects.AlternateList;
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

                // An answer a caller reads from a file of its own is written there whole as it arrives, and only its tail is
                // held here: what one cat-file of a commit's every file answers is as large as the commit.
                OutputLog = outputLog,
                OutputKept = outputLog is null ? StreamKept.Whole : StreamKept.Tail,
            };

            // A command split in two over the mirror (commit -a) runs its first half first, given as the command is - its
            // own options before its subcommand - and the second only where the first succeeded: both over a copy of the
            // index beside it, as git's own commit -a stages into an index of its own, put in the index's place only once the
            // commit is made, so a commit that fails - no message, no identity - leaves the index as it was.
            var staged = before is not null && indexFile is not null ? indexFile + StagedIndex : null;
            ProcessResult result;

            try
            {
                if (staged is not null)
                {
                    // None where the repository has no index yet: git makes the copy as it would the index.
                    File.Delete(staged);

                    if (File.Exists(indexFile))
                    {
                        File.Copy(indexFile!, staged);
                    }

                    request = request with { Environment = new Dictionary<string, string?>(environment, StringComparer.Ordinal) { ["GIT_INDEX_FILE"] = staged } };
                }

                var first = before is null
                    ? null
                    : await _processRunner.RunAsync(request with { Arguments = [.. arguments.Take(GitGlobalOptions.SubcommandAt(arguments)).Where(word => word != "--literal-pathspecs"), .. before], StandardInput = null }, cancellationToken)
                        .SayingUnreached(asked, say).ConfigureAwait(false);
                result = first is { ExitCode: not 0 } or { TimedOut: true }
                    ? first
                    : await _processRunner.RunAsync(request, cancellationToken).SayingUnreached(asked, say).ConfigureAwait(false);

                if (staged is not null && result is { ExitCode: 0, TimedOut: false })
                {
                    File.Move(staged, indexFile!, overwrite: true);
                }
            }
            finally
            {
                if (staged is not null)
                {
                    File.Delete(staged);
                }
            }

            // An answer over a mirror names the tree, never the mirror (GitAnswered).
            answered = new GitCommandResult(
                result.ExitCode,
                mapped?.Of(result.StandardOutput, outputEncoding) ?? result.StandardOutput,
                mapped?.Of(result.StandardError, null) ?? result.StandardError,
                result.TimedOut);
        }
        finally
        {
            // The mirror let go however git ended, what a writer did over it carried back to the tree first; what could not
            // be, said and answered as git's refusal.
            if (back?.Invoke() is { } uncarried)
            {
                say(uncarried);
                answered = new GitCommandResult(Refused, string.Empty, uncarried, TimedOut: false);
            }
        }

        return answered;
    }

    /// <summary>
    /// What git reaches by the remotes a command line asks of (<see cref="GitMirrors.RemotesAsked"/>), asked of git itself in
    /// <paramref name="directory"/> as every git of the tool's there is asked, with the command line's own options before
    /// its verb (<see cref="GitRemotes"/>): its configuration, listed whole once - every level and include git reads; the
    /// branch HEAD names, where a default is asked and a branch's remote is set; and the addresses chosen, listed once as git
    /// reaches them, its rewrites made - three questions at most, however many words, remotes and groups. Where git could
    /// not answer one, what it reaches is not known, and why is said.
    /// </summary>
    /// <param name="directory">Where git is asked, as the command was.</param>
    /// <param name="asked">What the command line asks of git's remotes.</param>
    /// <param name="legacy">The remote git's legacy files keep by a name (<see cref="GitRemotes.Legacy"/>).</param>
    /// <param name="cancellationToken">Stops the questions.</param>
    private async Task<GitRemoteReach> ReachAsync(string directory, GitRemoteAsk asked, Func<string, GitLegacyRemote?> legacy, CancellationToken cancellationToken)
    {
        var listed = await RunCoreAsync(directory, [.. asked.Global, .. GitRemotes.ConfigurationAsked], echoOutput: false, indexFile: null, standardInput: null, cancellationToken).ConfigureAwait(false);

        if (!listed.Succeeded)
        {
            return GitRemoteReach.NotKnown($"git could not list its configuration ({listed.FailureMessage})");
        }

        var settings = GitRemoteSettings.Of(listed.StandardOutput);
        string? branch = null;

        if (GitRemotes.AsksBranch(asked, settings))
        {
            var head = await RunCoreAsync(directory, [.. asked.Global, .. GitRemotes.BranchAsked], echoOutput: false, indexFile: null, standardInput: null, cancellationToken).ConfigureAwait(false);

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

        var listedAddresses = await RunCoreAsync(directory, [.. asked.Global, .. GitRemotes.AddressesAsked], echoOutput: false, indexFile: null, standardInput: null, cancellationToken, settings: choice.Settings).ConfigureAwait(false);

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
            _output.Warn(GitExecutable, $"the mirror's copy of the index was not refreshed (git answered {refreshed.ExitCode}): {refreshed.StandardError.Split('\n')[0].Trim()}; the question is asked over it as it is");
        }
    }

    /// <summary>
    /// Marks in the mirror's copy of the tree's index each tracked entry at or below a path of <paramref name="leftOut"/> - a
    /// path the mirror leaves out - as one git leaves unexamined in the work tree (git's skip-worktree), and unmarks each of
    /// <paramref name="marked"/>, the ones this tool marked, that is at none of them now (<see cref="GitMirrors"/>): the
    /// copy's entries listed by git over the mirror (<c>ls-files -t</c>, its tags telling an entry the index marks already),
    /// then each change made by git's own <c>update-index</c>, the paths handed on its input, ended by NULs. Every path as the
    /// system gave its bytes, one character a byte, so a name that is no UTF-8 is named exactly; compared as the system
    /// compares names (<see cref="HeldDirectory.NamesCompared"/>). Linear in the copy's entries and the paths left out.
    /// </summary>
    /// <param name="over">Where git runs: the mirror's work tree, the copy named.</param>
    /// <param name="leftOut">The paths the mirror leaves out, from the tree's root, one character a byte.</param>
    /// <param name="marked">The entries this tool marked in the copy before.</param>
    /// <param name="cancellationToken">Ends the gits.</param>
    /// <returns>The entries this tool has marked in the copy now.</returns>
    /// <exception cref="IOException">git could not list or mark the copy: the question is not asked over a copy that would answer an entry left out as gone.</exception>
    private async Task<IReadOnlySet<string>> MarkAsync(GitOver over, IReadOnlyList<string> leftOut, IReadOnlySet<string> marked, CancellationToken cancellationToken)
    {
        var comparison = HeldDirectory.NamesCompared;
        var listed = await RunCoreAsync(over.Directory, ["ls-files", "-z", "-t"], echoOutput: false, indexFile: null, standardInput: null, cancellationToken, outputEncoding: Encoding.Latin1, over: over).ConfigureAwait(false);

        if (!listed.Succeeded)
        {
            throw new IOException($"git could not list the mirror's copy of the index to mark what the mirror leaves out: {listed.FailureMessage}");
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
                throw new IOException($"git could not mark what the mirror leaves out in its copy of the index: {updated.FailureMessage}");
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

    /// <summary>Parses <c>git worktree list --porcelain</c>, whose first entry is the main worktree.</summary>
    private static List<GitWorktree> ParseWorktrees(string output)
    {
        var worktrees = new List<GitWorktree>();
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

            worktrees.Add(new GitWorktree(
                NormalizeDirectory(path),
                commit,
                branch,
                IsMain: worktrees.Count == 0,
                IsBare: bare)
            {
                LockReason = lockReason,
            });

            path = null;
            commit = null;
            branch = null;
            bare = false;
            lockReason = null;
        }

        foreach (var line in output.Split('\n').Select(l => l.TrimEnd('\r')))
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
        return worktrees;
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
                throw new HarnessException(
                    HarnessExit.CommandFailed,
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
                    throw new HarnessException(HarnessExit.CommandFailed, $"git named a rename of '{entry.Path.Quoted}' with no path it was renamed from.");
                }

                entry = entry with { Source = GitName.FromBytes(fields[index]) };
            }

            entries.Add(entry);
        }

        return entries;
    }

    /// <summary>
    /// Asks git of a git directory alone, which a submodule's is. The work tree is pointed at the git directory
    /// as well, because a submodule's repository names its checkout in core.worktree, and git stops
    /// when that checkout is gone, even for a question that never reads it. Its configuration can be an
    /// agent's, so nothing is fetched (<see cref="GitOwnSettings.FetchNothing"/>). Named so, git opens it as it stands:
    /// where trees are pinned, it is asked so only where it is a submodule's repository the isolation seals
    /// (<see cref="GitDirectoryPins.Seals"/>), and refused, said, anywhere else in a pinned tree or git directory
    /// (<see cref="GitMirrors.MeetAsync"/>), never asked over what the work wrote there.
    /// </summary>
    private Task<GitCommandResult> AskRepositoryAsync(string gitDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        => RunCoreAsync(
            gitDirectory,
            [$"--git-dir={gitDirectory}", $"--work-tree={gitDirectory}", .. arguments],
            echoOutput: false,
            indexFile: null,
            standardInput: null,
            cancellationToken,
            fetches: false);

    /// <summary>Reads the count <c>git rev-list --count</c> printed, or throws when git failed.</summary>
    private static int ReadCount(GitCommandResult result)
    {
        Ensure(result, "count commits");

        var text = result.StandardOutput.Trim();

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            ? count
            : throw new HarnessException(
                HarnessExit.CommandFailed,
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
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"Could not {what}: {result.FailureMessage}");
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
        if (!result.TimedOut
            && NotARepositoryAnswers.Any(answer => result.StandardError.Contains(answer, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        throw new HarnessException(
            HarnessExit.CommandFailed,
            $"git could not inspect '{directory}': {result.FailureMessage}");
    }

    /// <summary>Reduces a full ref to the branch name a person would type.</summary>
    private static string StripRefPrefix(string reference)
        => reference.StartsWith("refs/heads/", StringComparison.Ordinal)
            ? reference["refs/heads/".Length..]
            : reference;

    /// <summary>
    /// Renders a directory path in the platform's own separator form with no trailing
    /// separator, so paths from git (which always answers with forward slashes) compare
    /// equal to paths the harness built from them.
    /// </summary>
    private static string NormalizeDirectory(string path)
        => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>How a command that runs the repository's hooks on purpose runs: inside an isolation or none, and the values its environment is given.</summary>
    /// <param name="Isolation">The operating system's isolation it runs inside; null for none.</param>
    /// <param name="Values">Variables set in its environment, by name.</param>
    private sealed record HookRun(ProcessIsolation? Isolation, IReadOnlyDictionary<string, string> Values);
}
