using System.Globalization;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>Blobs written as git would check them out, in a directory of the question's own.</summary>
public sealed partial class GitClient
{
    /// <summary>The attribute that names the filter a path is checked out through.</summary>
    private const string FilterAttribute = "filter";

    public Task<T> CheckedOutAsync<T>(string directory, string path, string blob, bool executable, Func<string, Task<T>> use, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(blob);
        ArgumentNullException.ThrowIfNull(use);

        var what = $"write '{path}' as git would check it out";

        return HandedAsync(what, scratch => CheckOutIntoAsync(directory, path, blob, executable, scratch, what, cancellationToken), use);
    }

    public Task<T> CheckedOutTogetherAsync<T>(
        string directory,
        IReadOnlyList<(string Path, string Blob)> files,
        Func<string, IReadOnlyDictionary<string, string>, Task<T>> use,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(use);

        var what = $"write {ReportText.Counted(files.Count, "file")} as git would check them out";
        IReadOnlyDictionary<string, string> unwritten = new Dictionary<string, string>();

        return HandedAsync(
            what,
            async scratch =>
            {
                (var written, unwritten) = await CheckOutEachAsync(directory, files, scratch, what, cancellationToken).ConfigureAwait(false);
                return written;
            },
            written => use(written, unwritten));
    }

    /// <summary>
    /// Checks <paramref name="blob"/> out at <paramref name="path"/> as the work tree at <paramref name="directory"/> would,
    /// under a directory of <paramref name="scratch"/>, and names the file written.
    /// </summary>
    private async Task<string> CheckOutIntoAsync(string directory, string path, string blob, bool executable, string scratch, string what, CancellationToken cancellationToken)
    {
        var index = await IndexOfAsync(directory, [(executable ? GitEntry.ExecutableMode : GitEntry.FileMode, blob, path)], scratch, what, cancellationToken).ConfigureAwait(false);
        var (written, run) = await CheckOutOfAsync(directory, index, settings: [], [path], scratch, cancellationToken).ConfigureAwait(false);

        Ensure(run, what);

        // An older git ends well though it could not write a file it was told to.
        return File.Exists(WrittenAt(written, path))
            ? WrittenAt(written, path)
            : throw new HarnessException(HarnessExit.CommandFailed, $"Could not {what}: git wrote no '{path}'.");
    }

    /// <summary>
    /// Checks each of <paramref name="files"/> out as the work tree at <paramref name="directory"/> would, none as one that
    /// can be run, under a directory of <paramref name="scratch"/>: that directory, with why each git cannot check out is
    /// not to be read there.
    /// </summary>
    /// <remarks>
    /// git stops at the first file a filter it requires fails on, and says nothing of those after it. So where the one
    /// checkout of them all does not end well, they are checked out again with no filter required, which writes every file
    /// git can, one a filter failed on as if there were none - and each that passed is told from it: a filter run for each
    /// file is run by a command that writes down each it ends well on; what one that serves them all wrote is told by
    /// holding it to what git writes without it. However many the files, and however many of them fail, the processes are
    /// the same few.
    /// </remarks>
    private async Task<(string Written, IReadOnlyDictionary<string, string> Unwritten)> CheckOutEachAsync(
        string directory,
        IReadOnlyList<(string Path, string Blob)> files,
        string scratch,
        string what,
        CancellationToken cancellationToken)
    {
        List<string> paths = [.. files.Select(file => file.Path)];
        var unwritten = new Dictionary<string, string>(StringComparer.Ordinal);
        var index = await IndexOfAsync(directory, [.. files.Select(file => (GitEntry.FileMode, file.Blob, file.Path))], scratch, what, cancellationToken).ConfigureAwait(false);
        var (written, run) = await CheckOutOfAsync(directory, index, settings: [], paths, scratch, cancellationToken).ConfigureAwait(false);

        if (run.Succeeded && paths.All(path => File.Exists(WrittenAt(written, path))))
        {
            return (written, unwritten);
        }

        var filters = await RequiredFiltersAsync(directory, index, paths, what, cancellationToken).ConfigureAwait(false);
        var passing = Path.Combine(scratch, "passing");
        (written, run) = await CheckOutOfAsync(directory, index, NotRequired(filters.Values, passing), paths, scratch, cancellationToken).ConfigureAwait(false);

        foreach (var path in paths.Where(path => !File.Exists(WrittenAt(written, path))))
        {
            unwritten[path] = run.Succeeded ? $"git wrote no '{path}'" : $"git wrote no '{path}': {run.FailureMessage}";
        }

        paths.RemoveAll(unwritten.ContainsKey);

        if (!run.Succeeded)
        {
            // git may have stopped part way through one of those it wrote, so what it wrote is written again, alone and
            // whole: what none of it stops is all that is read.
            passing = Path.Combine(scratch, "passing-again");
            (written, run) = await CheckOutOfAsync(directory, index, NotRequired(filters.Values, passing), paths, scratch, cancellationToken).ConfigureAwait(false);

            Ensure(run, what);
        }

        var passed = File.Exists(passing)
            ? Records(await File.ReadAllTextAsync(passing, Encoding.UTF8, cancellationToken).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal)
            : [];
        var served = new List<string>();

        foreach (var path in paths.Where(filters.ContainsKey))
        {
            if (filters[path].ServesAll)
            {
                served.Add(path);
            }
            else if (!passed.Contains(path))
            {
                unwritten[path] = $"its filter '{filters[path].Name}' failed on it";
            }
        }

        if (served.Count > 0)
        {
            (var plain, run) = await CheckOutOfAsync(directory, index, Without(filters.Values), served, scratch, cancellationToken).ConfigureAwait(false);

            Ensure(run, what);

            foreach (var path in served)
            {
                if (await ContentOfAsync(WrittenAt(written, path), cancellationToken).ConfigureAwait(false) == await ContentOfAsync(WrittenAt(plain, path), cancellationToken).ConfigureAwait(false))
                {
                    unwritten[path] = $"its filter '{filters[path].Name}' failed on it, or left it as git stores it, and the two cannot be told apart";
                }
            }
        }

        return (written, unwritten);

        static async Task<string> ContentOfAsync(string file, CancellationToken cancellationToken)
        {
            var read = File.OpenRead(file);

            await using (read.ConfigureAwait(false))
            {
                return await FileContentHash.OfStreamAsync(read, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// An index of the question's own, in <paramref name="scratch"/>, that holds <paramref name="files"/> alone: so a
    /// checkout of them reads the attributes and settings of the work tree at <paramref name="directory"/> for each path,
    /// and writes nothing of the tree's.
    /// </summary>
    private async Task<string> IndexOfAsync(string directory, IReadOnlyList<(string Mode, string Blob, string Path)> files, string scratch, string what, CancellationToken cancellationToken)
    {
        var index = Path.Combine(scratch, $"index-{Guid.NewGuid():N}");

        // The files travel on standard input, NUL-separated, so no list of them outgrows a command line and no name is read
        // as an option or a pathspec. --no-split-index writes the index whole: a split one would otherwise be written as a
        // new shared index file in the work tree's git directory.
        var entries = await RunWithIndexAsync(
                directory,
                index,
                ["update-index", "--no-split-index", "-z", "--index-info"],
                string.Concat(files.Select(file => $"{file.Mode} {file.Blob} 0\t{file.Path}\0")),
                cancellationToken)
            .ConfigureAwait(false);

        Ensure(entries, what);

        return index;
    }

    /// <summary>
    /// Checks each of <paramref name="paths"/> out of <paramref name="index"/>, at its own path under a new directory of
    /// <paramref name="scratch"/>, git given <paramref name="settings"/>: that directory, and how git ended.
    /// </summary>
    private async Task<(string Written, GitCommandResult Run)> CheckOutOfAsync(
        string directory,
        string index,
        IReadOnlyList<(string Name, string Value)> settings,
        IReadOnlyList<string> paths,
        string scratch,
        CancellationToken cancellationToken)
    {
        var written = Path.Combine(scratch, $"checked-out-{Guid.NewGuid():N}") + Path.DirectorySeparatorChar;

        // git makes the directories that lead to the file inside the prefix, but not the prefix itself, so it is made
        // here before anything is checked out into it.
        Directory.CreateDirectory(written);

        // Given in its environment, where a name holds what it holds: a command line ends one at its first equals sign,
        // which a filter's may have.
        var given = new Dictionary<string, string>(StringComparer.Ordinal) { ["GIT_CONFIG_COUNT"] = settings.Count.ToString(CultureInfo.InvariantCulture) };

        for (var at = 0; at < settings.Count; at++)
        {
            given[FormattableString.Invariant($"GIT_CONFIG_KEY_{at}")] = settings[at].Name;
            given[FormattableString.Invariant($"GIT_CONFIG_VALUE_{at}")] = settings[at].Value;
        }

        var run = await RunCoreAsync(
                directory,
                ["checkout-index", $"--prefix={written}", "-z", "--stdin"],
                echoOutput: false,
                index,
                string.Concat(paths.Select(path => path + '\0')),
                cancellationToken,
                values: given)
            .ConfigureAwait(false);

        return (written, run);
    }

    /// <summary>The file git wrote for <paramref name="path"/> under the directory <paramref name="written"/>.</summary>
    private static string WrittenAt(string written, string path) => Path.Combine(written, path.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    /// Each of <paramref name="paths"/> that a checkout of <paramref name="index"/> writes through a filter git requires,
    /// with that filter: one git fails on where the filter fails, or is not there to run.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, RequiredFilter>> RequiredFiltersAsync(
        string directory,
        string index,
        IReadOnlyList<string> paths,
        string what,
        CancellationToken cancellationToken)
    {
        // Asked of the very index they are checked out of, as the checkout asks it, and read as bytes, as git's names are.
        var attributes = await RunCoreAsync(
                directory,
                ["check-attr", "-z", "--stdin", FilterAttribute],
                echoOutput: false,
                index,
                string.Concat(paths.Select(path => path + '\0')),
                cancellationToken,
                Encoding.Latin1)
            .ConfigureAwait(false);

        Ensure(attributes, what);

        var required = await FilterSettingsAsync(["--type=bool"], "required").ConfigureAwait(false);
        var commands = await FilterSettingsAsync([], "(smudge|process)").ConfigureAwait(false);
        var filters = new Dictionary<string, RequiredFilter>(StringComparer.Ordinal);
        var fields = attributes.StandardOutput.Split('\0');

        for (var at = 0; at + 2 < fields.Length; at += 3)
        {
            var name = GitName.FromBytes(fields[at + 2]).Text;

            if (required.GetValueOrDefault((name, "required")) == "true")
            {
                filters[GitName.FromBytes(fields[at]).Text] = new RequiredFilter(name, commands.GetValueOrDefault((name, "smudge")), commands.ContainsKey((name, "process")));
            }
        }

        return filters;

        // Each filter's settings that the pattern names, by its name and theirs: the last of each is what git reads.
        async Task<Dictionary<(string Filter, string Setting), string>> FilterSettingsAsync(IReadOnlyList<string> read, string pattern)
        {
            var result = await RunQueryAsync(directory, ["config", .. read, "-z", "--get-regexp", $@"^filter\..*\.{pattern}$"], cancellationToken).ConfigureAwait(false);

            // 1 says that none is set.
            if (result is not { TimedOut: false, ExitCode: 1 })
            {
                Ensure(result, what);
            }

            var settings = new Dictionary<(string, string), string>();

            foreach (var record in Records(result.StandardOutput))
            {
                var parts = record.Split('\n', 2);
                var (from, to) = (parts[0].IndexOf('.', StringComparison.Ordinal) + 1, parts[0].LastIndexOf('.'));

                settings[(parts[0][from..to], parts[0][(to + 1)..])] = parts.Length > 1 ? parts[1] : string.Empty;
            }

            return settings;
        }
    }

    /// <summary>
    /// What has git require none of <paramref name="filters"/>, and each that is run for every file write down, in
    /// <paramref name="passing"/>, the name of each file it ended well on, a NUL after it: one whose name could not be
    /// written down has failed.
    /// </summary>
    private static List<(string Name, string Value)> NotRequired(IEnumerable<RequiredFilter> filters, string passing)
    {
        // git reads a percent sign in a filter's command as its own, and a shell a quote: each is written as itself.
        var file = passing.Replace('\\', '/').Replace("%", "%%", StringComparison.Ordinal).Replace("'", @"'\''", StringComparison.Ordinal);
        var settings = new List<(string Name, string Value)>();

        foreach (var filter in filters.DistinctBy(filter => filter.Name, StringComparer.Ordinal))
        {
            settings.Add(($"filter.{filter.Name}.required", "false"));

            if (filter is { ServesAll: false, Smudge: { Length: > 0 } smudge })
            {
                // A line of its own ends it, so a comment it ends in closes nothing but itself.
                settings.Add(($"filter.{filter.Name}.smudge", $"( {smudge}\n) && printf '%%s\\000' %f >>'{file}'"));
            }
        }

        return settings;
    }

    /// <summary>What has git run none of <paramref name="filters"/> and require none.</summary>
    private static List<(string Name, string Value)> Without(IEnumerable<RequiredFilter> filters)
        => [.. filters.DistinctBy(filter => filter.Name, StringComparer.Ordinal)
            .SelectMany(filter => new[]
            {
                ($"filter.{filter.Name}.required", "false"),
                ($"filter.{filter.Name}.smudge", string.Empty),
                ($"filter.{filter.Name}.process", string.Empty),
            })];

    /// <summary>A filter git requires to end well on each file it is checked out through.</summary>
    /// <param name="Name">Its name.</param>
    /// <param name="Smudge">The command that checks one file out through it; null where none is set.</param>
    /// <param name="ServesAll">Whether one process of it serves every file, which git asks in place of <paramref name="Smudge"/>.</param>
    private sealed record RequiredFilter(string Name, string? Smudge, bool ServesAll);
}
