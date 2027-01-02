using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Core.Repository;

/// <summary>
/// The one rule of what an agent's leg tools - <c>measure</c>, <c>list_tests</c>, <c>build_leg</c> and <c>run_runner</c> - and a run's set-ups
/// read of a tree's <see cref="HarnessLayout.DirectoryName"/>: what its HEAD holds. Each runs what that directory declares -
/// the legs, the runners, their action files and the set-ups' commands - and an agent's own tree, or the main tree a
/// side-task's agent writes, is a place an agent may write, so a file it wrote there and no person committed would run as
/// though one had. So while the tree's working copy of the directory differs from HEAD, each refuses before anything runs,
/// naming every file that differs, to be committed or reverted. Structural: what is asked is only which files differ, never
/// what any of them says.
/// </summary>
/// <remarks>
/// The files are git's: each the working copy changes against HEAD - modified, staged, deleted or untracked, both names of a
/// rename - as one status lists them (<see cref="IGitClient.ReadStatusAsync(string, CancellationToken)"/>), from the top of the work tree the tree is,
/// as every tree a leg runs in is. What git ignores is none of them, nor is what no commit holds by design wherever the
/// ignore rules a repository can edit away leave it: the tool's own state under the directory
/// (<see cref="HarnessLayout.StatePaths"/>), and the credential slots (<see cref="HarnessLayout.SecretSlots"/>), whose
/// values are told to no message as files to commit. The directory is told by its key (<see cref="PathCase.Refusing"/>),
/// so no spelling of it a file system takes for it escapes; what is left out is told exactly, so no spelling of another
/// place is left out. A tree no work tree of git's holds - a directory a test or a copy of no repository reads - has no
/// HEAD to read, and is asked nothing. In the copy a sync keeps on a host, whose HEAD is the tree's, what the copy holds is
/// asked: a file it does not hold and every sync leaves behind (<see cref="SyncExclusions.LeavesBehind"/>) was deleted by
/// nobody, and is none of them; one it holds that differs from HEAD is, whatever a sync carries, as is any other file missing.
/// </remarks>
public static class HarnessConfigAtHead
{
    /// <summary>
    /// Why <paramref name="who"/> runs nothing over <paramref name="tree"/>: the files of its
    /// <see cref="HarnessLayout.DirectoryName"/> whose working copy differs from HEAD, each named as git quotes it, in
    /// order; null where none does, or where no work tree of git's holds the tree.
    /// </summary>
    /// <param name="git">Asks git.</param>
    /// <param name="tree">The tree, the top of its work tree.</param>
    /// <param name="worktreesRoot">The configured worktrees root, among the tool's own state.</param>
    /// <param name="who">What the refusal names as reading the directory: <c>the run_runner call 'c1' of 'implement'</c>.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <param name="leftBehind">
    /// What stands in a host's copy at a path every sync leaves behind, asked of each that differs; null for a path a sync
    /// carries (<see cref="RequireAsync"/>). One with nothing there is missing by design, and one with something there is
    /// removed from the copy, which no commit and no sync mends. None where left out.
    /// </param>
    /// <exception cref="HarnessException">git could not read the tree's status, in its own words.</exception>
    public static async Task<string?> RefusalAsync(
        IGitClient git,
        string tree,
        string worktreesRoot,
        string who,
        CancellationToken cancellationToken,
        Func<string, PathKind?>? leftBehind = null)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentNullException.ThrowIfNull(worktreesRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(who);

        if (await git.GetWorkTreeTopAsync(tree, cancellationToken).ConfigureAwait(false) is null)
        {
            return null;
        }

        var directory = PathCase.Refusing(HarnessLayout.DirectoryName);
        var unheld = Unheld(worktreesRoot);
        var differing = (await git.ReadStatusAsync(tree, cancellationToken).ConfigureAwait(false))
            .SelectMany(entry => entry.Paths)
            .Where(name => Within(name.Text) is { } rest && !TreeFloor.Covers(unheld, HarnessLayout.DirectoryName + rest))
            .Select(name => (name.Quoted, Left: leftBehind?.Invoke(name.Text)))
            .Where(name => name.Left != PathKind.None)
            .DistinctBy(name => name.Quoted, StringComparer.Ordinal)
            .OrderBy(name => name.Quoted, StringComparer.Ordinal)
            .ToLookup(name => name.Left is not null, name => $"'{name.Quoted}'");
        string[] said =
        [
            .. differing[false].Any() ? [$"in {string.Join(", ", differing[false])}: commit or revert them"] : Array.Empty<string>(),
            .. differing[true].Any() ? [$"in {string.Join(", ", differing[true])}, which no sync carries: remove them from the host's copy, '{tree}'"] : Array.Empty<string>(),
        ];

        return said.Length == 0
            ? null
            : $"{who} reads {HarnessLayout.DirectoryName} as the tree's HEAD holds it, and the tree's working copy differs from HEAD "
                + $"{ReportText.Clauses(said)}. Nothing was run.";

        // What of a name follows the directory, from the separator on - empty for the directory itself - where its first
        // name is the directory; null where it is not.
        string? Within(string name)
        {
            var end = name.IndexOf('/', StringComparison.Ordinal);
            var first = end < 0 ? name : name[..end];

            return PathCase.Refusing(first) == directory ? (end < 0 ? string.Empty : name[end..]) : null;
        }
    }

    /// <summary>
    /// What <see cref="RefusalAsync"/> answers of the tree a run is started in, thrown where it refuses
    /// (<see cref="HarnessExit.Refused"/>): the tree somebody works in, or the copy of it a sync keeps on this host
    /// (<see cref="HarnessContext.IsSyncedCopy"/>), where a file every sync leaves behind is missing by design - by the copy's
    /// own configuration, which every sync places there and is itself held to HEAD.
    /// </summary>
    /// <param name="git">Asks git.</param>
    /// <param name="fileSystem">Says what stands at a path of a copy that differs from HEAD.</param>
    /// <param name="context">The tree the run is started in, and its configuration.</param>
    /// <param name="who">What the refusal names as reading the directory.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <exception cref="HarnessException">The directory's working copy differs from HEAD, or git could not read the tree's status.</exception>
    public static async Task RequireAsync(IGitClient git, IFileSystem fileSystem, HarnessContext context, string who, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(context);

        var tree = context.Layout.RepositoryRoot;
        Func<string, PathKind?>? leftBehind = null;

        if (context.IsSyncedCopy)
        {
            var carried = new SyncExclusions(context.Config.Sync, context.Config.Worktrees.Root);

            // Looked at, never read off git's columns: a file the copy's index lacks and an ignore rule covers is told as
            // deleted alone, while it stands there.
            leftBehind = path => carried.LeavesBehind(path) ? fileSystem.KindAtNameOrUnlooked(Path.Combine(tree, path)) : null;
        }

        if (await RefusalAsync(git, tree, context.Config.Worktrees.Root, who, cancellationToken, leftBehind).ConfigureAwait(false) is { } refused)
        {
            throw new HarnessException(HarnessExit.Refused, refused);
        }
    }

    /// <summary>
    /// The commit a leg tool reads <paramref name="tree"/>'s <see cref="HarnessLayout.DirectoryName"/> at - its HEAD's now,
    /// said to be taken as <paramref name="taken"/> says - with the tree as git names the top of its work tree, the one
    /// spelling every leg's tree has (<see cref="RepositoryLocator"/> asks git the same), so a tree reached through a link is
    /// the tree a leg's run works in; null for a tree no work tree of git's holds, or whose HEAD names no commit yet, whose
    /// own files are read. The one member a leg tool takes HEAD by: a call's (<see cref="CheckedAsync"/>) and the offer's.
    /// </summary>
    /// <param name="git">Asks git.</param>
    /// <param name="tree">The tree, as its caller names it.</param>
    /// <param name="taken">When the commit is taken.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <exception cref="HarnessException">git could not say, in its own words.</exception>
    public static async Task<HarnessHead?> HeadAsync(IGitClient git, string tree, HeadTaken taken, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        return await git.GetWorkTreeTopAsync(tree, cancellationToken).ConfigureAwait(false) is { } top
            && await git.ResolveCommitAsync(tree, "HEAD", cancellationToken).ConfigureAwait(false) is { } commit
                ? new HarnessHead(top, commit, taken)
                : null;
    }

    /// <summary>
    /// The commit whose <see cref="HarnessLayout.DirectoryName"/> a leg tool's run reads, or why <paramref name="who"/> runs
    /// nothing: the one check a leg tool makes. HEAD is taken before the check (<see cref="HeadAsync"/>), so whatever HEAD
    /// the check then compares, what the run reads - its configuration, each action and each file beside it, as the
    /// commit's copy in the run's own place holds it (<see cref="CommittedHarness.WrittenOutAsync"/>) - is what a commit holds, never a
    /// write of the tree after the check, which no second look could keep out. A tree no work tree of git's holds has no commit, is asked nothing, and is read as it is.
    /// </summary>
    /// <param name="git">Asks git.</param>
    /// <param name="tree">The tree, the top of its work tree.</param>
    /// <param name="worktreesRoot">The configured worktrees root, among the tool's own state.</param>
    /// <param name="who">What a refusal names as reading the directory: <c>the measure call 'm1' of 'implement'</c>.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <returns>
    /// The commit and no refusal; no commit and no refusal for a tree no work tree of git's holds, or whose HEAD names no
    /// commit yet; or no commit and the refusal - the files that differ from HEAD, or git's own words where it could not say.
    /// </returns>
    public static async Task<(HarnessHead? Head, string? Refusal)> CheckedAsync(IGitClient git, string tree, string worktreesRoot, string who, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        try
        {
            var head = await HeadAsync(git, tree, HeadTaken.AsTheCallBegan, cancellationToken).ConfigureAwait(false);

            return await RefusalAsync(git, tree, worktreesRoot, who, cancellationToken).ConfigureAwait(false) is { } refused
                ? (null, refused)
                : (head, null);
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread))
        {
            return (null, unread.Message);
        }
    }

    /// <summary>
    /// The paths of the tree's <see cref="HarnessLayout.DirectoryName"/> no commit holds by design - the tool's own state
    /// there (<see cref="HarnessLayout.StatePaths"/>) and the credential slots (<see cref="HarnessLayout.SecretSlots"/>) -
    /// as paths from the tree's top, each in any spelling of it (<see cref="TreeFloor.Covers"/>): what the check leaves out of what differs, and what a call's run is never given of
    /// a commit.
    /// </summary>
    /// <param name="worktreesRoot">The configured worktrees root, among the tool's own state.</param>
    internal static IReadOnlyList<string> Unheld(string worktreesRoot) => [.. HarnessLayout.StatePaths(worktreesRoot), .. HarnessLayout.SecretSlots];

    /// <summary>
    /// The refusal of <paramref name="head"/>'s commit holding no <see cref="HarnessLayout.ConfigFileName"/>
    /// (<see cref="HarnessExit.NotInitialized"/>): the one wording of a configuration a commit lacks, whether it lacks the
    /// file or the directory that would hold it - only the configuration the commit holds is run by, so it is committed.
    /// </summary>
    /// <param name="head">The commit, as its caller took it.</param>
    internal static HarnessException NoConfig(HarnessHead head)
    {
        ArgumentNullException.ThrowIfNull(head);

        return new HarnessException(
            HarnessExit.NotInitialized,
            $"'{HarnessLayout.ConfigFileRelative}' is no file of {head.Named}, and only the configuration that commit holds is run by: commit it.");
    }

    /// <summary>
    /// The tree's <see cref="HarnessLayout.ConfigFileName"/> as <paramref name="head"/>'s commit holds it, its text
    /// <paramref name="text"/>, read by the one reader of the file (<see cref="JsonConfigStore.Parse"/>): what a leg tool's
    /// run takes its configuration from - its legs, its runners and every command they run - in place of the working
    /// tree's, which another agent may write after the check (<see cref="CheckedAsync"/>). A file the commit lacks, or one
    /// the reader refuses, is a refusal naming the commit as its caller took it, never a defect: only the configuration the
    /// commit holds is run by, so the fix is committed.
    /// </summary>
    /// <param name="text">The file's text, as the commit holds it; null where it holds none.</param>
    /// <param name="head">The commit, as its caller took it.</param>
    /// <exception cref="HarnessException">
    /// The commit holds no such file (<see cref="HarnessExit.NotInitialized"/>), or the reader refuses the one it holds
    /// (<see cref="HarnessExit.ConfigInvalid"/>), in its own words.
    /// </exception>
    internal static HarnessConfig ConfigOf(string? text, HarnessHead head)
    {
        ArgumentNullException.ThrowIfNull(head);

        if (text is null)
        {
            throw NoConfig(head);
        }

        try
        {
            return JsonConfigStore.Parse(text, CommittedHarness.FileOf(head.Commit, HarnessLayout.ConfigFileRelative));
        }
        catch (ConfigException refused)
        {
            throw new HarnessException(
                HarnessExit.ConfigInvalid,
                $"{ReportText.Sentence(refused.Message)} That is the configuration of {head.Named}, and only the configuration that commit holds is run by: commit the fix.");
        }
    }
}

/// <summary>
/// The commit a leg tool reads a tree's <see cref="HarnessLayout.DirectoryName"/> at, as
/// <see cref="HarnessConfigAtHead.HeadAsync"/> takes it from the tree's HEAD - the one maker of it, so its tree is always
/// as git names it.
/// </summary>
public sealed class HarnessHead
{
    internal HarnessHead(string tree, string commit, HeadTaken taken)
    {
        Tree = tree;
        Commit = commit;
        Taken = taken;
    }

    /// <summary>The tree as git names the top of its work tree: the spelling every leg's tree has.</summary>
    public string Tree { get; }

    /// <summary>The commit HEAD named: its full id.</summary>
    public string Commit { get; }

    /// <summary>When it was taken.</summary>
    public HeadTaken Taken { get; }

    /// <summary>The commit as a message names it: its id, and when the tree's HEAD named it.</summary>
    public string Named => $"the commit {Commit} the tree's HEAD named " + Taken switch
    {
        HeadTaken.AsTheCallBegan => "as the call began, before its check",
        HeadTaken.AsTheToolsWereGiven => "as the leg tools were given",
        _ => throw new ArgumentOutOfRangeException(nameof(Taken), Taken, "a time a commit is taken that no message says"),
    };
}

/// <summary>When a leg tool takes the commit a tree's HEAD names (<see cref="HarnessConfigAtHead.HeadAsync"/>), as a message says it.</summary>
public enum HeadTaken
{
    /// <summary>The commit a leg tool's call's run reads: taken as the call began, before its check.</summary>
    AsTheCallBegan,

    /// <summary>The commit what <c>run_runner</c> offers is read from: taken as the step's leg tools are given.</summary>
    AsTheToolsWereGiven,
}
