using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;

namespace DssHarness.Core.Worktrees;

/// <summary>
/// The commits an agent's repository of its own would lose with its store though no ref of its own reaches them: work
/// committed in it that HEAD was moved off with nothing put in its place, and that stands nowhere else.
/// </summary>
/// <remarks>
/// <para>
/// HEAD's log says how each commit was left, in words git never translates and reads itself (<c>@{-1}</c> is found by them).
/// One a checkout or a switch went away from, or a branch begun with no commit, was left as it was, and git warns so. One
/// an amend, a reset, a rebase or any other move replaced was left on purpose: its work is what was put in its place, or
/// what was thrown away by whoever moved it - <c>git reset --soft</c>, which a refusal of the tool's own names to turn
/// commits back into changes a fold reads, among them. The tool's own moves of an agent's HEAD leave none: the move of its
/// base resets it, and the bringing of its tree to a commit, which discards what was in it, empties the log.
/// </para>
/// <para>
/// Of those left, one is safe to lose where a ref of the main checkout's reaches it, or where what it changed, file by file,
/// before and after, was changed so by a commit the main checkout's history took since the two parted, or stands in its work
/// tree, as a fold not committed yet leaves it: what the commit itself changed, or, of one HEAD was moved off, all that it
/// and those below it changed together, as a fold takes it. Nothing else makes it safe: not that the main checkout's store
/// holds the object where no ref reaches it, for git may prune it, nor that the history held a file so before they parted,
/// which says nothing of a commit that takes the file back to it. What cannot be told counts as work: a merge, a commit that
/// changed no file, a removal or a change of mode no commit there made, and, where commits were left at more than one base, a
/// change the main checkout took before the last of them parted.
/// </para>
/// </remarks>
/// <param name="gitClient">Asks both repositories.</param>
/// <param name="fileSystem">Reads HEAD's log.</param>
internal sealed class LeftCommits(IGitClient gitClient, IFileSystem fileSystem)
{
    private const string WentAway = "checkout: moving from ";

    /// <summary>
    /// The commits of the agent's repository at <paramref name="path"/> that would be lost so; none, with git asked nothing,
    /// where HEAD's log says none was left.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="path">The agent's repository.</param>
    /// <param name="head">The commit its HEAD names; null where it names none yet.</param>
    /// <param name="kept">Asks what the main checkout's refs name (<see cref="RefCommits"/>), once and only where git finds a commit no ref reaches.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="Results.HarnessException">git could not answer, or HEAD's log could not be read.</exception>
    public async Task<IReadOnlySet<string>> FindAsync(string mainCheckoutRoot, string path, string? head, Func<Task<IReadOnlyList<string>>> kept, CancellationToken cancellationToken)
    {
        var tips = LeftBy(Log(path), head);

        if (tips.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var commits = await gitClient.ListBeyondEveryRefAsync(path, tips, [], cancellationToken).ConfigureAwait(false);

        if (commits.Count > 0)
        {
            commits = await gitClient.ListBeyondEveryRefAsync(path, tips, await kept().ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        }

        var lost = commits.ToDictionary(commit => commit.Id, commit => commit.Parents, StringComparer.Ordinal);
        var left = lost.Keys.ToHashSet(StringComparer.Ordinal);

        if (left.Count > 0 && await gitClient.ResolveCommitAsync(mainCheckoutRoot, "HEAD", cancellationToken).ConfigureAwait(false) is { } main)
        {
            left.ExceptWith(await HeldAsync(mainCheckoutRoot, path, main, lost, [.. tips.Where(lost.ContainsKey)], cancellationToken).ConfigureAwait(false));
        }

        return left;
    }

    /// <summary>
    /// Those of <paramref name="lost"/> whose work the main checkout holds. Its history is walked once, from where it and
    /// <paramref name="tips"/> parted, however many they are, and each change looked up in what that walk told.
    /// </summary>
    private async Task<IReadOnlySet<string>> HeldAsync(
        string mainCheckoutRoot,
        string path,
        string main,
        Dictionary<string, IReadOnlyList<string>> lost,
        List<string> tips,
        CancellationToken cancellationToken)
    {
        // Each commit alone; and, of each tip with others below it, all of them together.
        List<(string Commit, string? Before)> asked = [.. lost.Where(commit => commit.Value.Count < 2).Select(commit => (commit.Key, (string?)null))];
        var alone = asked.Count;
        var bases = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (var tip in tips)
        {
            if (Base(tip, lost, bases) is { } below && (lost[tip].Count > 1 || lost[tip][0] != below))
            {
                asked.Add((tip, below));
            }
        }

        var changes = await gitClient.ListFilePatchesAsync(path, asked, cancellationToken).ConfigureAwait(false);
        List<GitFilePatch> files = [.. changes.SelectMany(changed => changed).Where(file => file.Path.IsUtf8)];

        // Asked in the agent's repository, which holds its own commits and borrows the main checkout's.
        var taken = await gitClient
            .ListPatchesAsync(path, main, tips, [.. files.Select(file => file.Path.Text).Distinct(StringComparer.Ordinal)], cancellationToken)
            .ConfigureAwait(false);

        List<string> looked = [.. files.Where(file => !Taken(file) && MayStand(file)).Select(file => file.Path.Text).Distinct(StringComparer.Ordinal)];
        var hashes = await gitClient.HashWorkingFilesAsync(mainCheckoutRoot, looked, cancellationToken).ConfigureAwait(false);
        var standing = looked.Zip(hashes).ToDictionary(file => file.First, file => file.Second, StringComparer.Ordinal);
        var held = new HashSet<string>(StringComparer.Ordinal);

        // Those held with all below them: gone down from once, whatever tips stand on them.
        var wholes = new HashSet<string>(StringComparer.Ordinal);

        for (var at = 0; at < asked.Count; at++)
        {
            // Commits that changed no file hold no work a fold could have taken, so nothing says it was.
            if (changes[at].Count > 0 && changes[at].All(file => Taken(file) || (MayStand(file) && standing[file.Path.Text] == file.BlobAfter)))
            {
                if (at < alone)
                {
                    held.Add(asked[at].Commit);
                }
                else
                {
                    HoldWithThoseBelow(asked[at].Commit);
                }
            }
        }

        return held;

        bool Taken(GitFilePatch file) => file.Path.IsUtf8 && file.Patches.All(taken.Contains);

        // A mode, a link and a removal are no content a file of a work tree could be told by.
        static bool MayStand(GitFilePatch file)
            => file.Path.IsUtf8 && (file is { Kind: 'A', ModeAfter: "100644" } || (file is { Kind: 'M', ModeAfter: "100644" or "100755" } && file.ModeBefore == file.ModeAfter));

        void HoldWithThoseBelow(string tip)
        {
            var next = new Stack<string>([tip]);

            while (next.TryPop(out var commit))
            {
                if (lost.TryGetValue(commit, out var parents) && wholes.Add(commit))
                {
                    held.Add(commit);

                    foreach (var parent in parents)
                    {
                        next.Push(parent);
                    }
                }
            }
        }
    }

    /// <summary>
    /// The commit the lost ones up to <paramref name="tip"/> were made on: the first that is not lost, going down by the
    /// first parent of each; null where a lost one began a history. Each commit is gone down from once, whatever tips share it.
    /// </summary>
    private static string? Base(string tip, Dictionary<string, IReadOnlyList<string>> lost, Dictionary<string, string?> bases)
    {
        var passed = new List<string>();
        string? at = tip;

        while (at is not null && lost.TryGetValue(at, out var parents))
        {
            if (bases.TryGetValue(at, out var known))
            {
                at = known;
                break;
            }

            passed.Add(at);
            at = parents.Count == 0 ? null : parents[0];
        }

        foreach (var commit in passed)
        {
            bases[commit] = at;
        }

        return at;
    }

    /// <summary>
    /// The commits HEAD was moved off with nothing put in their place, as <paramref name="log"/> tells its moves, oldest first:
    /// each a checkout went away from, and each HEAD was at and the next line does not begin at, which a branch begun with no
    /// commit leaves without a line - but one HEAD came back to since, which how it was left then says.
    /// </summary>
    /// <param name="log">HEAD's log.</param>
    /// <param name="head">The commit HEAD names now; null where it names none yet.</param>
    internal static IReadOnlyList<string> LeftBy(string log, string? head)
    {
        ArgumentNullException.ThrowIfNull(log);

        var left = new HashSet<string>(StringComparer.Ordinal);
        string? at = null;

        foreach (var line in log.Split('\n'))
        {
            var ids = line.Split(' ', 3);

            if (ids.Length < 3 || !GitObjectId.IsWhole(ids[0]) || !GitObjectId.IsWhole(ids[1]))
            {
                continue;
            }

            if (at is not null && at != ids[0])
            {
                left.Add(at);
            }

            // Who moved it comes before why: a name, which may hold a tab, and an address, whose end is the first '>' of the
            // line, for git writes none in either. Why it was moved is after the first tab past it.
            var tab = line.IndexOf('\t', Math.Max(0, line.IndexOf('>', StringComparison.Ordinal)));
            var why = tab >= 0 ? line[(tab + 1)..] : string.Empty;

            if (why.StartsWith(WentAway, StringComparison.Ordinal))
            {
                left.Add(ids[0]);
            }
            else
            {
                left.Remove(ids[0]);
            }

            at = ids[1];
            left.Remove(at);
        }

        if (at is not null && at != head)
        {
            left.Add(at);
        }

        return [.. left.Where(id => id.Any(digit => digit != '0'))];
    }

    /// <summary>HEAD's log in the repository at <paramref name="path"/>, read as the tool reads every file of an agent's git directory: never through a link; empty where there is none.</summary>
    private string Log(string path)
    {
        try
        {
            return GitDirectoryFiles.Read(fileSystem, path, Path.Combine(path, GitFile.Name, "logs", "HEAD"), workWrites: _ => true) is { } bytes ? Encoding.UTF8.GetString(bytes) : string.Empty;
        }
        catch (Exception ex) when (Results.KnownCauses.FileFailure(ex))
        {
            throw Results.KnownCauses.OfADirectory(ex, why => $"What HEAD of the repository at '{path}' was moved off could not be read: {why}");
        }
    }
}
