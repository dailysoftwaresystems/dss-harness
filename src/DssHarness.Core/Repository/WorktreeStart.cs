using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Repository;

/// <summary>
/// The one rule of a command typed where a worktree should be: it works on the worktree it stands in, or on nothing. The worktrees root is told by the configuration
/// of the repository git finds, so the first git of a process is asked with no ceiling (<see cref="GitCeilings"/>), and answers for a worktree that
/// lost its <c>.git</c> with the main checkout around it - which would then be built and tested as the worktree, or written into.
/// </summary>
internal static class WorktreeStart
{
    /// <summary>
    /// Refuses a start that stands where a worktree should, and that git answered with the main checkout of <paramref name="layout"/>: beneath the worktrees root
    /// <paramref name="root"/>; where an agent's record says its worktree is, whatever root it was made under, for git lists no repository of an agent's own; or in a worktree
    /// git itself lists, wherever a person or an earlier root put it, for it goes on listing one whose <c>.git</c> is gone, one another system of this machine made among them. Where the start is that checkout's top, as most are, or git
    /// found a tree of its own, there is nothing to decide; else by what git told as it placed the start (<see cref="HarnessLayout.Start"/>) - how far below the top it stands, however links,
    /// short names or letter case spell it, every link followed, so each place it is held to is told the same way, and its list - so git is asked nothing more.
    /// The root itself is no worktree's place, nor is an orchestrator's own directory beneath it, which holds its agents' worktrees: a command typed there works on the main
    /// checkout, on purpose, and goes on finding it (<see cref="GitCeilings.PassOver"/>).
    /// </summary>
    /// <param name="fileSystem">Reads the orchestrators' records, and follows links.</param>
    /// <param name="output">Where the store of them says what it must.</param>
    /// <param name="layout">Where git placed the start.</param>
    /// <param name="startDirectory">The start.</param>
    /// <param name="root">The configured worktrees root, relative to the main checkout; not held as a ceiling yet by the first command of a process.</param>
    /// <exception cref="HarnessException">It stands where a worktree should, in none git finds (<see cref="HarnessExit.Refused"/>, naming it).</exception>
    public static void RequireItsOwnTree(IFileSystem fileSystem, IHarnessOutput output, HarnessLayout layout, string startDirectory, string root)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);

        if (layout.Start is not { } start)
        {
            return;
        }

        var names = start.Names;
        var main = PathContainment.PlaceOrSpelling(fileSystem, layout.MainCheckoutRoot).Text;
        var trees = NamesTo(layout.WorktreesRootAt(root));
        var listed = false;

        if (trees is not null && names.Length > trees.Length && StandsIn(trees))
        {
            if (names.Length == trees.Length + 1 && fileSystem.IsFileOrUnlooked(OrchestratorLayout.Of(layout, names[^1]).RecordFile))
            {
                GitCeilings.PassOver(startDirectory);
                return;
            }
        }
        else if (!StandsAtAnAgents(new OrchestrationStore(fileSystem, output), layout, names, NamesTo))
        {
            var mounts = new Lazy<WindowsMountTable?>(() => WindowsDriveMounts.Table(fileSystem));

            listed = start.Trees.Placed.Any(tree => !tree.IsMain && StandsIn(NamesTo(tree.Path)))
                || start.Trees.Unplaced.Select(tree => tree.Spelled).Concat(start.Trees.Placed.Where(tree => !tree.IsMain).Select(tree => SpeltByAnother(tree.Spelled, OperatingSystem.IsWindows())).OfType<string>())
                    .Any(spelt => StandsInOneSpeltByAnother(spelt, names, main, OperatingSystem.IsWindows(), () => mounts.Value, path => PathContainment.PlaceOrSpelling(fileSystem, path).Text));

            if (!listed)
            {
                return;
            }
        }

        throw new HarnessException(HarnessExit.Refused, Said(startDirectory, layout.MainCheckoutRoot, listed)) { NoTreeOfItsOwn = true };

        // The names from the main checkout down to a place, both with every link followed; null where it is not beneath it.
        string[]? NamesTo(string place) => Names(main, PathContainment.PlaceOrSpelling(fileSystem, place).Text);

        bool StandsIn(string[]? tree) => tree is not null && names.Length >= tree.Length && names.Take(tree.Length).SequenceEqual(tree, PathCase.Comparer);
    }

    /// <summary>
    /// Whether two names in a row of <paramref name="names"/>, the start's from the main checkout down, are an orchestrator's and an agent's of it whose record places its worktree
    /// just there: one made under a worktrees root the configuration names no more. One look at a record's name for each two.
    /// </summary>
    private static bool StandsAtAnAgents(OrchestrationStore store, HarnessLayout layout, string[] names, Func<string, string[]?> namesTo)
        => Enumerable.Range(0, Math.Max(0, names.Length - 1)).Any(at =>
            OrchestrationRules.NameProblem(names[at]) is null
            && OrchestrationRules.NameProblem(names[at + 1]) is null
            && store.ReadAgent(OrchestratorLayout.Of(layout, names[at]), names[at + 1]) is { State: not AgentStates.Deleted } record
            && record.WorktreePath(layout) is { } place
            && namesTo(place) is { } its
            && its.SequenceEqual(names.Take(at + 2), PathCase.Comparer));

    /// <summary>
    /// How another system of this machine spelt a worktree git places here all the same: a drive's path Windows' git recorded, which git on Linux takes for one relative to its own record
    /// of the worktree and lists beneath it (<c>.git/worktrees/w/C:/repo/w</c>), or one of a distribution's own files by the share Windows serves them under. Null for every other.
    /// </summary>
    /// <param name="listed">The worktree as git printed it.</param>
    /// <param name="windows">Whether this system is Windows, whose git takes each such spelling for whole.</param>
    internal static string? SpeltByAnother(string listed, bool windows)
    {
        if (windows || WslShares.DistributionOf(listed) is not null)
        {
            return windows ? null : listed;
        }

        var names = listed.Split('/');
        var drive = Array.FindIndex(names, name => name.Length == 2 && PlatformPaths.NamesADrive(name));

        return drive > 2 && names[drive - 2] == "worktrees" ? string.Join('/', names[drive..]) : null;
    }

    /// <summary>
    /// Whether the start stands at or beneath a worktree git lists by a place this system does not spell so: one the git of another system of this machine made, Windows' or a WSL
    /// distribution's. Read as this system reaches it, by the owner of each spelling - a drive by its mount (<see cref="PlatformPaths.WindowsDriveOfAMount"/>,
    /// <see cref="WindowsMountTable.PathsOf"/>), a distribution's own files by their share (<see cref="WslShares"/>) - and compared. One none of them reads has no
    /// place here: the start is taken to stand in it where it ends in the main checkout's own name and, after it, the start's names from there down, or the first of them. Never by the
    /// start's names alone, which another directory of the main checkout may have too, so a main checkout that is a drive's root, with no name, is told by a place alone.
    /// </summary>
    /// <param name="spelt">The worktree, as the other system spelt it.</param>
    /// <param name="names">The start's names, from the main checkout down.</param>
    /// <param name="main">The main checkout, every link followed.</param>
    /// <param name="windows">Whether this system is Windows.</param>
    /// <param name="mounts">This system's table of mounts of the Windows machine's files, asked only where a drive's place is read elsewhere than on Windows.</param>
    /// <param name="placeOf">Where a path of this system leads.</param>
    internal static bool StandsInOneSpeltByAnother(string spelt, string[] names, string main, bool windows, Func<WindowsMountTable?> mounts, Func<string, string> placeOf)
    {
        IReadOnlyList<string> reached = windows
            ? (PlatformPaths.WindowsDriveOfAMount(spelt) ?? WslShares.Beside(main, spelt)) is { } here ? [here] : []
            : WslShares.DistributionOf(spelt) is { } distribution ? [WslShares.InDistribution(spelt, distribution)!]
            : mounts()?.PathsOf(spelt) ?? [];

        var above = Split(main, windows);
        var compared = windows ? StringComparer.OrdinalIgnoreCase : PathCase.Comparer;

        if (reached.Count > 0)
        {
            string[] start = [.. above, .. names];

            return reached.Select(path => Split(placeOf(path), windows)).Any(tree => tree.Length > start.Length - names.Length && tree.Length <= start.Length && start.Take(tree.Length).SequenceEqual(tree, compared));
        }

        if (above.Length == 0 || windows && PlatformPaths.NamesADrive(above[^1]))
        {
            return false;
        }

        // The longest run of the main checkout's name and the start's that the worktree ends in, in one pass over both: each name knows how much of it the names before it had matched.
        string?[] both = [above[^1], .. names, null, .. Split(spelt, windows: !spelt.StartsWith('/'))];
        var matched = new int[both.Length];

        for (var at = 1; at < both.Length; at++)
        {
            var so = matched[at - 1];

            while (so > 0 && !Same(both[at], both[so]))
            {
                so = matched[so - 1];
            }

            matched[at] = both[at] is not null && Same(both[at], both[so]) ? so + 1 : 0;
        }

        return matched[^1] > 1;

        bool Same(string? one, string? other) => compared.Equals(one, other);
    }

    /// <summary>The names of a path, as Windows splits one or as every other system does.</summary>
    private static string[] Split(string path, bool windows) => path.Split(windows ? ['\\', '/'] : ['/'], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The names from <paramref name="above"/> down to <paramref name="below"/>; null where it is not beneath it.</summary>
    private static string[]? Names(string above, string below)
        => Path.GetRelativePath(above, below).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) is var names && names[0] is ".." or "." || Path.IsPathRooted(names[0]) ? null : names;

    /// <summary>
    /// Holds the worktrees root of a loaded context as a ceiling (<see cref="GitCeilings"/>), by its own name and, where a link is on the way to it, by the place it leads to: git
    /// names a worktree beneath it by that place, and so is every process started in one. Not where the main checkout is that place or beneath it, which every process in it would be held to.
    /// </summary>
    /// <param name="fileSystem">Follows the links.</param>
    /// <param name="layout">The context's.</param>
    /// <param name="root">The configured root.</param>
    public static void HoldRoot(IFileSystem fileSystem, HarnessLayout layout, string root)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var held = layout.WorktreesDirectoryUnder(root);
        var place = PathContainment.PlaceOrSpelling(fileSystem, held).Text;

        if (!PathContainment.AreSame(held, place, PathCase.Compared)
            && !PathContainment.IsInsideOrSame(place, PathContainment.PlaceOrSpelling(fileSystem, layout.MainCheckoutRoot).Text, PathCase.Compared))
        {
            _ = GitCeilings.Holding(place);
        }
    }

    /// <summary>What is said of a start that stands where a worktree should and is in none git finds, and what to do.</summary>
    /// <param name="startDirectory">The start.</param>
    /// <param name="mainCheckoutRoot">The main checkout; null where it is not known.</param>
    /// <param name="listed">Whether git's own list of worktrees alone says one should be there.</param>
    public static string Said(string startDirectory, string? mainCheckoutRoot, bool listed = false)
        => $"'{ReportText.Printable(startDirectory)}' is where a worktree should be, {(listed ? "for git lists one there" : "beneath the worktrees root")}, and in none git can read: the .git of the one it was in is gone, or holds nothing git can read. "
            + $"Nothing was done, and the main checkout{(mainCheckoutRoot is null ? string.Empty : $", '{ReportText.Printable(mainCheckoutRoot)}',")} was not taken in its place. "
            + "Run the command from the main checkout; to work there again, save what the directory still holds that you need, delete it, and make the worktree again."
            + (listed ? " Where no worktree is meant to be there any more, 'git worktree prune' in the main checkout takes it off git's list ('git worktree unlock' first, where it is locked)." : string.Empty);
}
