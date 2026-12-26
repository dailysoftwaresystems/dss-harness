using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Core.Git;

/// <content>The tags that cross with a whole history, and whether a repository may lack some of its own.</content>
public sealed partial class GitClient
{
    /// <summary>Where git keeps tags.</summary>
    private const string TagPrefix = "refs/tags/";

    /// <summary>What becomes of a repository's tags as it takes a whole history.</summary>
    /// <param name="Changed">Each to make, or to move from what it names.</param>
    /// <param name="Gone">The names of those to remove.</param>
    /// <param name="Standing">What each of those asked for that stands already names.</param>
    /// <param name="LeftOut">The names asked for, as a person reads them, that its file system cannot hold beside the others.</param>
    private sealed record TagsToPlace(IReadOnlyList<(GitTag Tag, string? Was)> Changed, IReadOnlyList<string> Gone, IReadOnlyList<string> Standing, IReadOnlyList<string> LeftOut);

    /// <summary>Every tag of the repository at <paramref name="directory"/>, by name.</summary>
    private async Task<IReadOnlyList<GitTag>> ListTagsAsync(string directory, CancellationToken cancellationToken)
    {
        var listed = await RunForBytesAsync(directory, ["--no-optional-locks", "for-each-ref", "--format=%(objectname) %(refname)", TagPrefix], cancellationToken)
            .ConfigureAwait(false);

        Ensure(listed, $"list the tags of '{directory}'");

        // A ref's name holds no space and no line break (git check-ref-format), so it ends each line whole.
        return [.. listed.StandardOutput.Split('\n')
            .Select(line => line.Split(' ', 2))
            .Where(parts => parts.Length == 2)
            .Select(parts => new GitTag(parts[1][TagPrefix.Length..], parts[0]))];
    }

    /// <summary>
    /// What is to become of the tags of the repository at <paramref name="directory"/> where <paramref name="wanted"/> is
    /// taken. In one a sync made they are the asker's, each where the asker's is and none besides, so git there answers by
    /// them as here; in one somebody else made, each it lacks is added and none of its own is touched. One whose name the
    /// repository's file system cannot hold as a file, or takes for another's, is left out and told of. Asked only where
    /// every commit is: the commit alone brings none.
    /// </summary>
    private async Task<TagsToPlace> TagsAsync(string directory, GitHistoryWanted wanted, bool ours, CancellationToken cancellationToken)
    {
        if (!wanted.Whole)
        {
            return new([], [], [], []);
        }

        var standing = (await ListTagsAsync(directory, cancellationToken).ConfigureAwait(false)).ToDictionary(tag => tag.Name, tag => tag.Id, StringComparer.Ordinal);
        var ignoreCase = ManifestBuilder.FindsNamesInAnyCase(_fileSystem, directory);
        var names = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var files = new HashSet<string>(ours ? [] : standing.Keys.Select(OnDisk), names);
        var directories = new HashSet<string>(ours ? [] : standing.Keys.Select(OnDisk).SelectMany(Above), names);
        var asked = new HashSet<string>(StringComparer.Ordinal);
        var changed = new List<(GitTag Tag, string? Was)>();
        var held = new List<string>();
        var leftOut = new List<string>();

        foreach (var tag in wanted.Tags)
        {
            GitObjectId.Require(tag.Id, "what a tag names");

            if (!HeldDirectory.IsWayOfNames(tag.Name, here: false))
            {
                throw SyncServe.DifferentBuilds($"'{ReportText.Printable(tag.Read.Quoted)}' is no name of a tag. The two ends are different builds.");
            }

            asked.Add(tag.Name);

            var stands = standing.TryGetValue(tag.Name, out var id);

            if (string.Equals(id, tag.Id, StringComparison.Ordinal))
            {
                held.Add(tag.Id);
            }

            // Somebody's own, wherever it is.
            if (stands && !ours)
            {
                continue;
            }

            var name = OnDisk(tag.Name);

            // git on Windows gives a name that is no UTF-8 another one.
            if (!HeldDirectory.IsWayOfNames(name, here: true) || (OperatingSystem.IsWindows() && !tag.Read.IsUtf8)
                || directories.Contains(name) || Above(name).Any(files.Contains) || !files.Add(name))
            {
                leftOut.Add(tag.Read.Quoted);
                continue;
            }

            directories.UnionWith(Above(name));

            if (!string.Equals(id, tag.Id, StringComparison.Ordinal))
            {
                changed.Add((tag, id));
            }
        }

        return new(changed, ours ? [.. standing.Keys.Where(name => !asked.Contains(name))] : [], held, leftOut);

        // Compared as the disk reads it, and by its bytes where they are no text.
        static string OnDisk(string name) => GitName.FromBytes(name) is { IsUtf8: true } read ? read.Text : name;

        // The directories git keeps the ref in, below the tags' own.
        static IEnumerable<string> Above(string name)
        {
            for (var at = name.IndexOf('/', StringComparison.Ordinal); at >= 0; at = name.IndexOf('/', at + 1))
            {
                yield return name[..at];
            }
        }
    }

    /// <summary>
    /// Removes and then sets each tag <paramref name="tags"/> names: apart, for one removed may stand where another's directory
    /// goes. Set together, or, where git could not, each by itself, so one the system there cannot hold keeps no other from
    /// its place; one new is made only where nothing stands by its name, so a name the disk takes for another's never moves that.
    /// </summary>
    /// <returns>Those git could not set, each with what it said.</returns>
    private async Task<IReadOnlyList<string>> PlaceTagsAsync(string directory, TagsToPlace tags, CancellationToken cancellationToken)
    {
        if (tags.Gone.Count > 0)
        {
            Ensure(await UpdateAsync(tags.Gone.Select(name => $"delete {TagPrefix}{name}\0\0")).ConfigureAwait(false), $"remove the tags of '{directory}' that are no more");
        }

        if (tags.Changed.Count == 0 || (await UpdateAsync(tags.Changed.Select(Line)).ConfigureAwait(false)).Succeeded)
        {
            return [];
        }

        var unset = new List<string>();

        foreach (var change in tags.Changed)
        {
            if (await UpdateAsync([Line(change)]).ConfigureAwait(false) is { Succeeded: false } refused)
            {
                unset.Add($"{change.Tag.Read.Quoted} ({refused.FailureSentence})");
            }
        }

        return unset;

        static string Line((GitTag Tag, string? Was) change)
            => change.Was is null
                ? $"create {TagPrefix}{change.Tag.Name}\0{change.Tag.Id}\0"
                : $"update {TagPrefix}{change.Tag.Name}\0{change.Tag.Id}\0{change.Was}\0";

        // Each ref ends with a NUL, so no byte of a name is read as anything else, and each byte is written as it is.
        Task<GitCommandResult> UpdateAsync(IEnumerable<string> lines)
        {
            var asked = Encoding.Latin1.GetBytes(string.Concat(lines));

            return RunForBytesAsync(directory, ["update-ref", "--no-deref", "-z", "--stdin"], cancellationToken, ChildInput.WrittenBy(input => input.Write(asked)));
        }
    }

    /// <summary>Whether the repository at <paramref name="directory"/> is a clone made with a filter, by its own configuration.</summary>
    private async Task<bool> IsPartialAsync(string directory, CancellationToken cancellationToken)
    {
        var set = await RunQueryAsync(directory, ["config", "--get-regexp", @"^(extensions\.partialclone|remote\..*\.promisor)$"], cancellationToken).ConfigureAwait(false);

        // Exit code 1 with nothing said is git's answer that none is set.
        if (set.ExitCode == 1 && !set.TimedOut)
        {
            return false;
        }

        Ensure(set, $"read whether '{directory}' was cloned with a filter");

        return set.OutputLines.Any(line => !line.EndsWith(" false", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>What has the clone at <paramref name="directory"/> hold all that a filter left out of it.</summary>
    private static string FetchWhole(string directory) => $"git -C \"{directory}\" fetch --refetch --no-filter";
}
