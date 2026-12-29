using System.Collections.Concurrent;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Git;

/// <summary>
/// The worktrees roots git never looks above from a tree beneath one. A worktree whose <c>.git</c> is gone, or left with nothing git reads,
/// is a directory of the main checkout around it: git started there would answer for that checkout - its files listed as the worktree's, and a forced
/// checkout, a reset or a commit made in it - so every process the tool starts beneath a worktrees root is told to look no further
/// (<see cref="Variable"/>), and git says there is no repository instead. The root is the ceiling, never a tree's own parent: a copy
/// kept inside a worktree still finds that worktree's git, and one inside the main checkout, beneath no worktrees root, that checkout's.
/// </summary>
/// <remarks>
/// git resolves the links and the short names of each entry and of the directory it starts in, so the two meet however they are spelt - but of the
/// entries after an empty one, which it takes as they are. A path that holds the list's separator (<see cref="Path.PathSeparator"/>) can be said in no
/// entry (<see cref="Sayable"/>): each start beneath such a root asks git first where it finds a repository from there, and one it finds at the root or above
/// is refused (<see cref="Processes.ProcessRunner"/>), as git itself would say there is none. And the variables that name git a repository, which
/// outrank where it starts, are not handed on to a process beneath a root (<see cref="GitLocalVariables.OfARepositoryAsync"/>).
/// </remarks>
internal static class GitCeilings
{
    /// <summary>The variable that keeps git from looking for a repository in a directory, and above it, from one beneath.</summary>
    public const string Variable = "GIT_CEILING_DIRECTORIES";

    /// <summary>Each root this process resolved, whole: what a directory is beneath is found by its own parents.</summary>
    private static readonly ConcurrentDictionary<string, bool> Roots = new(PathCase.Comparer);

    /// <summary>Each directory beneath a root that is told no ceiling (<see cref="PassOver"/>).</summary>
    private static readonly ConcurrentDictionary<string, bool> PassedOver = new(PathCase.Comparer);

    /// <summary>Each directory a git was asked in that stands in a tree that lost its git (<see cref="LostAt"/>).</summary>
    private static readonly ConcurrentDictionary<string, bool> Lost = new(PathCase.Comparer);

    /// <summary>Holds <paramref name="root"/>, a worktrees root as a layout resolves it, as a ceiling, and gives it back.</summary>
    /// <param name="root">The root, whole.</param>
    public static string Holding(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Roots.TryAdd(Path.TrimEndingDirectorySeparator(root), Sayable(root));
        return root;
    }

    /// <summary>Whether <paramref name="root"/> can be said to git as a ceiling: not where it holds the list's separator.</summary>
    /// <param name="root">The root.</param>
    public static bool Sayable(string root) => !root.Contains(Path.PathSeparator, StringComparison.Ordinal);

    /// <summary>
    /// Holds <paramref name="directory"/>, beneath a root but no worktree's place, as one git is started in as anywhere in the main checkout: an orchestrator's own directory a
    /// command was typed in (<see cref="Repository.WorktreeStart"/>). It alone, never what is beneath it.
    /// </summary>
    /// <param name="directory">The directory.</param>
    public static void PassOver(string directory) => PassedOver.TryAdd(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)), true);

    /// <summary>Notes that <paramref name="directory"/>, as a caller spelt it, stands in a tree the tool made that holds no repository git can read, where no git was started.</summary>
    /// <param name="directory">The directory a git was asked in.</param>
    public static void LostAt(string directory) => Lost.TryAdd(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)), true);

    /// <summary>Whether <paramref name="directory"/> is where a worktree should be: beneath a root this process holds, or in a tree the tool made that lost its git (<see cref="LostAt"/>).</summary>
    /// <param name="directory">The directory.</param>
    public static bool Holds(string directory) => Lost.ContainsKey(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory))) || Over(() => directory) is not null;

    /// <summary>
    /// The ceiling of a git that works in the tree the tool made at <paramref name="tree"/>: the directory that holds it, whether a worktrees root or not, so where the tree lost its git
    /// after it was looked at, git says there is none and never answers for, nor writes a ref into, a repository above. Null where git cannot be told of it (<see cref="Sayable"/>).
    /// </summary>
    /// <param name="tree">The tree's root, every link followed.</param>
    public static string? AboveATree(string tree) => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(tree)) is { } above && Sayable(above) ? above : null;

    /// <summary>The root a process started in the directory <paramref name="startsIn"/> answers is beneath, how many names beneath it that is, and whether git can be told it; null where it is beneath none.</summary>
    /// <param name="startsIn">Where it starts, asked only where a root is held; null where that is no directory any more.</param>
    public static (string Root, int Beneath, bool Sayable)? Over(Func<string?> startsIn)
    {
        ArgumentNullException.ThrowIfNull(startsIn);

        if (Roots.IsEmpty || startsIn() is not { Length: > 0 } directory)
        {
            return null;
        }

        var at = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));

        if (PassedOver.ContainsKey(at))
        {
            return null;
        }

        for (var beneath = 1; Path.GetDirectoryName(at) is { } above; beneath++)
        {
            if (Roots.TryGetValue(above, out var sayable))
            {
                return (above, beneath, sayable);
            }

            at = above;
        }

        return null;
    }

    /// <summary>Gives a process <paramref name="root"/> as a ceiling, beside what <paramref name="environment"/> says already, which stays first.</summary>
    /// <param name="environment">The process's whole environment.</param>
    /// <param name="root">The root it starts beneath, which git can be told (<see cref="Sayable"/>).</param>
    public static void Give(IDictionary<string, string?> environment, string root)
    {
        ArgumentNullException.ThrowIfNull(environment);
        environment[Variable] = Beside(environment.TryGetValue(Variable, out var said) ? said : null, root);
    }

    /// <summary><paramref name="root"/> after the entries <paramref name="said"/> holds, but before an empty one, past which git resolves no link.</summary>
    internal static string Beside(string? said, string root)
    {
        if (string.IsNullOrEmpty(said))
        {
            return root;
        }

        var entries = said.Split(Path.PathSeparator).ToList();

        if (entries.Contains(root, PathCase.Comparer))
        {
            return said;
        }

        var empty = entries.IndexOf(string.Empty);
        entries.Insert(empty < 0 ? entries.Count : empty, root);
        return string.Join(Path.PathSeparator, entries);
    }
}
