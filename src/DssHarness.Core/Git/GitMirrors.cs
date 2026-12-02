using System.Collections.Concurrent;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Git;

/// <summary>
/// The mirrors of the trees isolated agents work over (<see cref="TreeMirror"/>), one for each tree whose git directories are
/// pinned (<see cref="GitDirectoryPins"/>), and the one way a git question meets such a tree: never over the tree itself,
/// whose files the agent's commands write - a pipe named <c>.gitignore</c>, <c>.gitattributes</c> or <c>.gitmodules</c> holds
/// git for ever (measured: WSL Ubuntu 24.04, git 2.43.0, under <c>bwrap --unshare-pid</c> too) - but over the mirror of it,
/// synced before the question, with the mirror's copy of the tree's index named by <c>GIT_INDEX_FILE</c>, refreshed once
/// where it was made now (measured: 14 ms a status over the refreshed copy, against about 200 ms over the tree's own index
/// after the links moved every file's change time). So no git process opens a name of the tree for a question. Linux and
/// macOS, where an open can wait (<see cref="IHeldNative.WaitsOnOpens"/>); on Windows a question runs over the tree as it
/// always did, as nothing waits there.
/// </summary>
/// <remarks>
/// <para>
/// What is a question is by the subcommand (<see cref="IsQuestion"/>): one that reads the work tree and writes nothing -
/// status, a listing, a diff, where a name is looked up, a file's blame, a search through the tree. Every other command
/// meets the tree as it always did; the commands that write, the index or the tree, are not yet taken over the mirror.
/// </para>
/// <para>
/// The mirror is made the first time a tree is asked about, in its git directory under one name (<see cref="PlaceName"/>),
/// which the isolation seals and the work cannot write; it is kept for the life of the process. What a crash left under
/// that name is removed before a mirror is made anew.
/// </para>
/// </remarks>
/// <param name="fileSystem">Names where a link leads, for the mirror's links; the whole file system.</param>
public sealed class GitMirrors(IFileSystem fileSystem)
{
    /// <summary>What a tree's mirror is called, in the tree's git directory.</summary>
    public const string PlaceName = "dssharness-mirror";

    /// <summary>
    /// The subcommands that read the work tree and write nothing there and nothing in the index: each is a question, with
    /// <c>--no-optional-locks</c> so that status writes no index.
    /// </summary>
    private static readonly HashSet<string> Questions = ["status", "ls-files", "diff", "diff-files", "diff-index", "blame", "annotate", "grep", "check-ignore", "check-attr"];

    private readonly IHeldNative _native = HeldDirectory.SystemNative;
    private readonly ConcurrentDictionary<string, Lazy<TreeMirror>> _mirrors = new(StringComparer.Ordinal);

    /// <summary>Whether a mirror is made on this system: where an open of a file can wait.</summary>
    public bool MakesMirrors => _native.WaitsOnOpens;

    /// <summary>
    /// Whether the command <paramref name="arguments"/> ask for is a question: one that reads the work tree and writes
    /// nothing (<see cref="Questions"/>), so it may be asked over the mirror of the tree.
    /// </summary>
    /// <param name="arguments">The command's arguments, as git takes them.</param>
    public static bool IsQuestion(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var at = GitHooks.SubcommandAt(arguments);

        return at >= 0 && at < arguments.Count && Questions.Contains(arguments[at], StringComparer.Ordinal);
    }

    /// <summary>
    /// Where a question over <paramref name="directory"/>, in a tree whose git directories are pinned, is asked: the mirror
    /// of the tree, synced now, with its copy of the tree's index - or nowhere, where no tree is pinned there, a repository of
    /// its own stands between the two (<see cref="GitDirectoryPins.Above"/>) or no mirror is made on this system, and the
    /// question is asked over the directory as it always was. A copy made now is refreshed once, in place, through
    /// <paramref name="refresh"/>, the one way this runs git.
    /// </summary>
    /// <param name="pins">The pins; none where null.</param>
    /// <param name="directory">The directory the question is asked in.</param>
    /// <param name="cancellationToken">Stops the sync between entries.</param>
    /// <param name="refresh">Runs git's refresh of the copy over the mirror's work tree; given the two paths.</param>
    /// <returns>Where the question is asked, and the copy of the index to name; null where it is asked as it always was.</returns>
    /// <exception cref="IOException">The mirror could not be made or synced, or the tree's index not read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not make or read the mirror.</exception>
    /// <exception cref="OperationCanceledException">The sync was stopped.</exception>
    internal async Task<GitOver?> OverAsync(GitDirectoryPins? pins, string directory, CancellationToken cancellationToken, Func<string, string, Task> refresh)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(refresh);

        if (pins?.Above(directory, fileSystem) is not { } pin || !_native.WaitsOnOpens)
        {
            return null;
        }

        var mirror = _mirrors.GetOrAdd(pin.Tree, tree => new Lazy<TreeMirror>(() => TreeMirror.Hold(_native, new HiddenPlaces(fileSystem, pin.Hidden, []), tree, pin.GitDirectory, Path.Combine(pin.GitDirectory, PlaceName)))).Value;

        mirror.Sync(cancellationToken);

        var copy = mirror.TakeIndex();

        if (copy.Fresh)
        {
            await refresh(mirror.Path, copy.Path).ConfigureAwait(false);
        }

        // The directory asked in, as it stands in the mirror: the tree's root, or one below it.
        var below = Path.GetRelativePath(pin.Tree, Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)));
        var asked = below == "." ? mirror.Path : Path.GetFullPath(Path.Combine(mirror.Path, below));

        return new GitOver(mirror.Path, asked, copy.Path, pin.GitDirectory, pin.CommonDirectory);
    }
}

/// <summary>Where a question over a pinned tree is asked (<see cref="GitMirrors.OverAsync"/>).</summary>
/// <param name="WorkTree">The mirror's work tree, to name by <c>GIT_WORK_TREE</c>.</param>
/// <param name="Directory">The directory to run git in: the one asked about, as it stands in the mirror.</param>
/// <param name="IndexPath">The mirror's copy of the tree's index, to name by <c>GIT_INDEX_FILE</c>.</param>
/// <param name="GitDirectory">The tree's own git directory, pinned, to name by <c>GIT_DIR</c>.</param>
/// <param name="CommonDirectory">The common directory the tree shares, pinned, to name by <c>GIT_COMMON_DIR</c>.</param>
internal readonly record struct GitOver(string WorkTree, string Directory, string IndexPath, string GitDirectory, string CommonDirectory);
