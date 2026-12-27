using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <content>
/// The changes commits made, file by file, told so that the same change made by another commit is known: by the lines
/// before and after it, whatever else each file holds.
/// </content>
public sealed partial class GitClient
{
    /// <summary>
    /// How a change is written out, each choice a configuration could make otherwise made here, so that two changes that are
    /// the same are written the same: by a history's walk, which reads the person's, and by a comparison of two commits,
    /// which reads less of it.
    /// </summary>
    private static readonly string[] PatchForm =
    [
        "-p", "-U3", "--inter-hunk-context=0", "--diff-algorithm=myers", "--no-indent-heuristic", "--no-renames", "--full-index", "--no-color",
        "--no-ext-diff", "--no-textconv", "--no-relative", "--src-prefix=a/", "--dst-prefix=b/", "--submodule=short",
    ];

    private static readonly string[] PatchSettings = ["-c", "diff.suppressBlankEmpty=false", "-c", "core.quotePath=true", "-c", "log.follow=false"];

    /// <inheritdoc/>
    public async Task<IReadOnlyList<GitCommitParents>> ListBeyondEveryRefAsync(string directory, IReadOnlyList<string> tips, IReadOnlyList<string> kept, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(kept);

        // Where standard input is read stands before what is left out, which is said on the command line: git's own way of
        // leaving out all that follows, in its input, is newer than the gits the tool runs with, and one commit at a time is not.
        var result = await RunCoreAsync(
                directory,
                ["rev-list", "--parents", "--ignore-missing", "--stdin", "--not", "--all", "--alternate-refs"],
                echoOutput: false,
                indexFile: null,
                Lines([.. tips, .. kept.Select(commit => $"^{commit}")]),
                cancellationToken)
            .ConfigureAwait(false);

        Ensure(result, $"list the commits of '{directory}' that no ref reaches");

        return [.. result.OutputLines.Select(line => line.Split(' ')).Select(ids => new GitCommitParents(ids[0], ids[1..]))];
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<IReadOnlyList<GitFilePatch>>> ListFilePatchesAsync(
        string directory,
        IReadOnlyList<(string Commit, string? Before)> changes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(changes);

        if (changes.Count == 0)
        {
            return [];
        }

        // Those compared with the commit they were made on go first: a commit given another to be compared with is that one's
        // to the same git from then on, asked alone after too.
        List<int> order = [.. Enumerable.Range(0, changes.Count).OrderBy(at => changes[at].Before is not null)];
        var asked = Lines([.. order.Select(at => changes[at]).Select(change => change.Before is null ? change.Commit : $"{change.Commit} {change.Before}")]);
        string[] compare = ["diff-tree", "--stdin", "--root", "--always", "-r"];
        var what = $"read what commits of '{directory}' changed";

        // Which files, as git separates them with NUL, whatever their names hold; and, of the same commits in the same order,
        // what of each.
        var listed = await RunForBytesAsync(directory, [.. PatchSettings, .. compare, "--raw", "-z", "--no-abbrev", "--no-renames"], cancellationToken, asked).ConfigureAwait(false);
        Ensure(listed, what);
        var written = await RunForBytesAsync(directory, [.. PatchSettings, .. compare, .. PatchForm], cancellationToken, asked).ConfigureAwait(false);
        Ensure(written, what);

        var records = Records(listed.StandardOutput);
        var patches = Patches(written.StandardOutput);
        var answers = new IReadOnlyList<GitFilePatch>[changes.Count];
        var record = 0;
        var patch = 0;

        foreach (var asking in order)
        {
            if (record >= records.Length || records[record++] != changes[asking].Commit)
            {
                throw Unreadable();
            }

            var files = new List<GitFilePatch>();

            for (; record < records.Length && records[record].StartsWith(':'); record += 2)
            {
                if (records[record][1..].Split(' ') is not [var before, var after, _, var blob, { Length: 1 } kind] || record + 1 == records.Length)
                {
                    throw Unreadable();
                }

                var count = kind == "T" ? 2 : 1;

                if (patch + count > patches.Count)
                {
                    throw Unreadable();
                }

                files.Add(new GitFilePatch(GitName.FromBytes(records[record + 1]), kind[0], before, after, blob, patches.GetRange(patch, count)));
                patch += count;
            }

            answers[asking] = files;
        }

        return record == records.Length && patch == patches.Count ? answers : throw Unreadable();

        HarnessException Unreadable() => GitFailure.Of($"git answered what commits of '{directory}' changed in a shape this build cannot read.");
    }

    /// <inheritdoc/>
    public async Task<IReadOnlySet<string>> ListPatchesAsync(
        string directory,
        string tip,
        IReadOnlyList<string> leftOut,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tip);
        ArgumentNullException.ThrowIfNull(leftOut);
        ArgumentNullException.ThrowIfNull(paths);

        // A path holding a line break is no line of what git reads: it is left out, and no change of it is told.
        var asked = paths.Where(path => !HoldsLineBreak(path)).Distinct(StringComparer.Ordinal).ToList();

        if (asked.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        // The whole of the history, as ListHeldInHistoryAsync walks it: what a merge dropped was still that history's.
        var result = await RunForBytesAsync(
                directory,
                ["--literal-pathspecs", .. PatchSettings, "log", "--format=", "--no-show-signature", "--full-history", "--root", .. PatchForm, "--stdin"],
                cancellationToken,
                Lines([tip, .. leftOut.Select(commit => "^" + commit), "--", .. asked]))
            .ConfigureAwait(false);

        Ensure(result, $"read what the history of {tip} changed");

        return Patches(result.StandardOutput).ToHashSet(StringComparer.Ordinal);
    }

    private static ChildInput Lines(IReadOnlyList<string> lines) => ChildInput.Of(string.Join('\n', lines) + '\n');

    /// <summary>
    /// Each file's change in <paramref name="output"/>, in order, by a hash of its text: git's header of it, which names the
    /// file and any mode it came to or lost, and its hunks, but for where in the file each stands. The blobs are in it only
    /// where no hunk is, as of a binary file, whose change its text does not tell.
    /// </summary>
    private static List<string> Patches(string output)
    {
        const string Begins = "diff --git ";

        var patches = new List<string>();
        StringBuilder? text = null;
        var blobs = string.Empty;
        var hunks = false;

        void End()
        {
            if (text is not null)
            {
                patches.Add(FileContentHash.Of(Encoding.Latin1.GetBytes(text.Append(hunks ? string.Empty : blobs).ToString())));
            }

            (text, blobs, hunks) = (null, string.Empty, false);
        }

        // Every line of a hunk begins with its mark, so one that begins as a header does is one, and one that is empty or a
        // commit's id is what git writes between two changes.
        foreach (var line in output.Split('\n'))
        {
            if (line.StartsWith(Begins, StringComparison.Ordinal))
            {
                End();
                text = new StringBuilder(line).Append('\n');
            }
            else if (line.Length == 0 || GitObjectId.IsWhole(line))
            {
                End();
            }
            else if (line.StartsWith("@@ ", StringComparison.Ordinal))
            {
                hunks = true;
                text?.Append("@@\n");
            }
            else if (!hunks && line.StartsWith("index ", StringComparison.Ordinal))
            {
                blobs = line;
            }
            else
            {
                text?.Append(line).Append('\n');
            }
        }

        End();
        return patches;
    }
}
