using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// The one place in its own tree an agent keeps the scripts and outputs of its work in: written by every step that writes,
/// whatever its <c>writes</c> name (<see cref="AgentPolicy"/>), and by a program its step runs. git ignores all it holds, so no
/// fold and no commit takes any of it: the directory is made holding a <c>.gitignore</c> that names everything beneath it, itself
/// among it, and no file of the repository's says so. The texts and prompts that tell an agent of it name it so.
/// </summary>
public static class AgentScratch
{
    /// <summary>The directory's name, below the tree the agent works in.</summary>
    public const string DirectoryName = ".temp";

    /// <summary>What a step's <c>writes</c> take in besides what they name: all the directory holds.</summary>
    public const string Pattern = DirectoryName + "/**";

    /// <summary>The scratch of the tree at <paramref name="tree"/>.</summary>
    /// <param name="tree">The tree the agent works in.</param>
    public static string Of(string tree) => Path.Combine(tree, DirectoryName);

    /// <summary>Whether <paramref name="relative"/>, as git names a path from the top of a tree, is the scratch or lies in it.</summary>
    /// <param name="relative">The path.</param>
    internal static bool Holds(string relative) => relative == DirectoryName || relative.StartsWith(DirectoryName + "/", StringComparison.Ordinal);

    /// <summary>
    /// Makes the scratch of the tree at <paramref name="tree"/> where nothing stands there, before anything is written into it,
    /// and its <c>.gitignore</c> where none does, which changes nothing of a file git tracks there. All else there is left as it is.
    /// </summary>
    /// <param name="fileSystem">Makes it.</param>
    /// <param name="tree">The tree the agent works in, which it may write.</param>
    /// <exception cref="LinkOnTheWayException">A link stands there: what it leads to is no scratch of the agent's.</exception>
    /// <exception cref="IOException">It could not be made, or what stands there is no directory.</exception>
    public static void Ready(IFileSystem fileSystem, string tree)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        var place = Of(tree);

        switch (fileSystem.KindOf(place))
        {
            case PathKind.Directory when fileSystem.KindOf(IgnoringOf(tree)) != PathKind.None:
                return;
            case PathKind.Directory:
                break;
            case PathKind.Link:
                throw new LinkOnTheWayException(place, place);
            case PathKind.None:
                break;
            default:
                throw new IOException($"'{place}', where an agent keeps the scripts of its work, is no directory");
        }

        UnfollowedFiles.CreateDirectory(fileSystem, tree, place);
        fileSystem.WriteAtomic(IgnoringOf(tree), stream => stream.Write(Encoding.UTF8.GetBytes("*\n")), CancellationToken.None);
    }

    /// <summary>
    /// Has git ignore what a step writes in the scratch of the agent's worktree at <paramref name="tree"/> where the repository
    /// keeps a <c>.gitignore</c> of its own there that does not: the scratch is named in the worktree's own
    /// <c>info/exclude</c>, and no file of the repository's is changed. Answers what git tracks there, which stays the
    /// repository's: a step that names it in no path of its own writes none of it.
    /// </summary>
    /// <param name="fileSystem">Writes the exclusion.</param>
    /// <param name="git">Says what is tracked there, and what is ignored.</param>
    /// <param name="tree">The agent's worktree.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">git could not say, or the exclusion could not be written.</exception>
    internal static async Task<IReadOnlyList<string>> IgnoredAsync(IFileSystem fileSystem, IGitClient git, string tree, CancellationToken cancellationToken)
    {
        var tracked = (await git.ListIndexAsync(tree, [DirectoryName], cancellationToken).ConfigureAwait(false)).Select(entry => entry.Path).Distinct(StringComparer.Ordinal).ToList();

        // Any name git is not asked about by a rule of its own; one no agent writes.
        const string Any = DirectoryName + "/.dssharness-scratch";

        if (fileSystem.KindOf(Of(tree)) != PathKind.Directory
            || fileSystem.KindOf(IgnoringOf(tree)) == PathKind.None
            || (await git.FindIgnoredAsync(tree, [Any], cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            return tracked;
        }

        var file = await git.GetGitFileAsync(tree, "info/exclude", cancellationToken).ConfigureAwait(false);

        try
        {
            var said = fileSystem.IsFileOrRaise(file) ? fileSystem.ReadAllBytes(file) : [];
            byte[] ends = said.Length == 0 || said[^1] == (byte)'\n' ? [] : [(byte)'\n'];
            fileSystem.CreateDirectory(Path.GetDirectoryName(file)!);
            fileSystem.WriteAtomic(file, stream => stream.Write([.. said, .. ends, .. Encoding.UTF8.GetBytes($"/{DirectoryName}/\n")]), cancellationToken);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"git ignores nothing in '{Of(tree)}', where the step keeps its scripts, and '{file}' could not be made to say so: {why}");
        }

        return tracked;
    }

    private static string IgnoringOf(string tree) => Path.Combine(Of(tree), ".gitignore");
}
