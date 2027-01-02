using System.Globalization;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// The listing of a tree as it stands - its index, what of its working files is not the index's, and the blobs of those
/// files - none of which takes a lock.
/// </summary>
public sealed partial class GitClient
{
    /// <summary>How many paths one <c>hash-object</c> is given at a time, on its standard input, which no command line bounds.</summary>
    internal const int HashBatch = 200;

    /// <summary>The option that keeps git from taking the index's lock to refresh it on its own, which a person's git or a fold may need.</summary>
    private const string NoOptionalLocks = "--no-optional-locks";

    public Task<IReadOnlyList<GitIndexEntry>> ListIndexAsync(string directory, CancellationToken cancellationToken = default, NestedRepository? nested = null)
        => ReadIndexAsync(directory, null, cancellationToken, nested);

    public async Task<IReadOnlyList<GitIndexEntry>> ListIndexAsync(string directory, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var entries = new List<GitIndexEntry>();

        foreach (var batch in CommandLineBatches(paths))
        {
            entries.AddRange(await ReadIndexAsync(directory, batch, cancellationToken).ConfigureAwait(false));
        }

        return entries;
    }

    public Task<IReadOnlyList<GitWorkingFile>> ListWorkingFilesAsync(string directory, CancellationToken cancellationToken = default)
        => ListWorkingAsync(directory, null, cancellationToken);

    public async Task<IReadOnlyList<GitWorkingFile>> ListWorkingFilesAsync(string directory, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var working = new List<GitWorkingFile>();

        foreach (var batch in CommandLineBatches(paths))
        {
            working.AddRange(await ListWorkingAsync(directory, batch, cancellationToken).ConfigureAwait(false));
        }

        return working;
    }

    /// <summary>The arguments of a listing of every path, or of <paramref name="paths"/> alone, each spelt as it is.</summary>
    private static string[] Listing(string[] command, IReadOnlyList<string>? paths)
        => paths is null ? [NoOptionalLocks, .. command] : ["--literal-pathspecs", NoOptionalLocks, .. command, "--", .. paths];

    private async Task<IReadOnlyList<GitIndexEntry>> ReadIndexAsync(
        string directory,
        IReadOnlyList<string>? paths,
        CancellationToken cancellationToken,
        NestedRepository? nested = null,
        bool fetches = true)
    {
        // The whole index of a tree a session holds is listed once for as long as its file is the same.
        var listed = paths is null && nested is null
            ? await SessionTrees.IndexAsync(directory, _fileSystem, AskAsync).ConfigureAwait(false)
            : await AskAsync().ConfigureAwait(false);

        return IndexOf(listed);

        // -v is what shows the marks that hide an edit from status, and -z keeps every path intact; read as bytes, so a
        // name that is not UTF-8 is told apart from another that decodes alike.
        async Task<string> AskAsync()
        {
            var result = await RunForBytesAsync(directory, Listing(IndexListed, paths), cancellationToken, nested: nested, fetches: fetches)
                .ConfigureAwait(false);

            Ensure(result, "read the index");
            return result.StandardOutput;
        }
    }

    /// <summary>The question of every entry of an index, with the marks that hide an edit from status.</summary>
    private static readonly string[] IndexListed = ["ls-files", "--stage", "-v", "-z"];

    /// <summary>The entries of git's answer to <see cref="IndexListed"/>, read as bytes.</summary>
    private static List<GitIndexEntry> IndexOf(string listed)
    {
        var entries = new List<GitIndexEntry>();

        foreach (var record in Records(listed))
        {
            // The tag, mode, object and stage, separated by spaces, then a tab and the path; a conflicted path is listed
            // once for each of its stages.
            var tab = record.IndexOf('\t', StringComparison.Ordinal);
            string[] fields = tab < 0 ? [] : record[..tab].Split(' ');

            if (fields.Length != 4 || fields[0].Length != 1 || !int.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out var stage))
            {
                throw GitFailure.Of($"git listed an index entry in a form this build cannot read: '{GitName.FromBytes(record).Quoted}'");
            }

            entries.Add(new GitIndexEntry(fields[0][0], fields[1], fields[2], stage, GitName.FromBytes(record[(tab + 1)..])));
        }

        return entries;
    }

    public async Task<(IReadOnlyList<GitWorkingFile> Files, string? Head)> ListWorkingFilesAtHeadAsync(string directory, CancellationToken cancellationToken = default)
    {
        var result = await RunForBytesAsync(
            directory,
            Listing([.. StatusNamingHead, "--untracked-files=all", "--no-renames", GitOwnSettings.SubmoduleCommits], paths: null),
            cancellationToken).ConfigureAwait(false);

        const string What = "read the working tree's status";
        Ensure(result, What);

        return (WorkingOf(directory, RecordsAtHead(result.StandardOutput, What, out var head)), head);
    }

    private async Task<IReadOnlyList<GitWorkingFile>> ListWorkingAsync(string directory, IReadOnlyList<string>? paths, CancellationToken cancellationToken)
    {
        var result = await RunForBytesAsync(
            directory,
            Listing(["status", "--porcelain=v2", "-z", "--untracked-files=all", "--no-renames", GitOwnSettings.SubmoduleCommits], paths),
            cancellationToken).ConfigureAwait(false);

        Ensure(result, "read the working tree's status");

        return WorkingOf(directory, Records(result.StandardOutput));
    }

    /// <summary>
    /// The files <paramref name="records"/> name, each a change in the form <c>--porcelain=v2</c> prints it, less a whole write's
    /// temporary that is gone since (<see cref="WithoutTemporariesGone"/>).
    /// </summary>
    private List<GitWorkingFile> WorkingOf(string directory, IReadOnlyList<string> records)
    {
        var working = new List<GitWorkingFile>();

        foreach (var record in records)
        {
            // An ordinary change names eight fields before its path, an unmerged one ten, an untracked one only its tag;
            // the working tree's mode is the sixth or the seventh, all zeros where the file is not there.
            var (fields, worktreeMode) = record[0] switch
            {
                '1' => (8, 5),
                'u' => (10, 6),
                '?' => (1, -1),
                _ => (0, -1),
            };

            if (fields == 0)
            {
                // Ignored files are not asked for, and a rename is not made with --no-renames: nothing else is listed.
                throw GitFailure.Of($"git listed a change in a form this build cannot read: '{GitName.FromBytes(record).Quoted}'");
            }

            var parts = record.Split(' ', fields + 1);

            if (parts.Length != fields + 1)
            {
                throw GitFailure.Of($"git listed a change in a form this build cannot read: '{GitName.FromBytes(record).Quoted}'");
            }

            // The second column of an ordinary change says whether the working file differs from what the index holds;
            // a change staged and nothing more leaves the index's own object the file's.
            var mode = worktreeMode < 0 ? null : parts[worktreeMode];
            var differs = record[0] != '1' || parts[1] is not [_, '.'];
            working.Add(new GitWorkingFile(GitName.FromBytes(parts[^1]), Gone: mode == "000000", Untracked: record[0] == '?', mode) { Differs = differs });
        }

        return WithoutTemporariesGone(directory, working, file => file.Untracked ? file.Name : null);
    }

    public async Task<IReadOnlyList<GitName>> ListMarkedNamesChangedAsync(string directory, CancellationToken cancellationToken = default)
    {
        var marked = (await ReadIndexAsync(directory, paths: null, cancellationToken).ConfigureAwait(false))
            .Where(entry => entry.Stage == 0 && (entry.IsAssumedUnchanged || entry.IsSkipWorktree))
            .ToDictionary(entry => entry.Name);

        if (marked.Count == 0)
        {
            return [];
        }

        // An index of this question's own, holding each marked entry with no mark and nothing else, so git compares those files as it does any other
        // and looks at no other one. A name goes in by its bytes, UTF-8 or not.
        var index = Path.Combine(_fileSystem.TemporaryDirectory, $"dssharness-index-{Guid.NewGuid():N}");
        const string What = "compare the files marked assume-unchanged or skip-worktree";
        var changed = new List<GitName>();
        var gone = new List<GitName>();

        try
        {
            var entries = ChildInput.WrittenBy(stream =>
            {
                foreach (var entry in marked.Values)
                {
                    stream.Write(Encoding.ASCII.GetBytes($"{entry.Mode} {entry.ObjectId} 0\t"));
                    stream.Write(entry.Name.ToBytes());
                    stream.WriteByte(0);
                }
            });

            Ensure(await RunCoreAsync(directory, ["update-index", "--no-split-index", "-z", "--index-info"], echoOutput: false, index, entries, cancellationToken).ConfigureAwait(false), What);
            var differing = await RunCoreAsync(
                directory,
                [NoOptionalLocks, "diff", "--raw", "-z", "--no-renames", GitOwnSettings.SubmoduleCommits, "--"],
                echoOutput: false,
                index,
                standardInput: null,
                cancellationToken,
                Encoding.Latin1).ConfigureAwait(false);
            Ensure(differing, What);

            // Each change is its modes, objects and kind, then its name.
            foreach (var pair in Records(differing.StandardOutput).Chunk(2))
            {
                if (pair is not [[':', ..] kind, var name])
                {
                    throw GitFailure.Of($"git listed a change in a form this build cannot read: '{GitName.FromBytes(pair[0]).Quoted}'");
                }

                (kind.EndsWith('D') ? gone : changed).Add(GitName.FromBytes(name));
            }
        }
        finally
        {
            _ = Discard(() => _fileSystem.DeleteFile(index));
            _ = Discard(() => _fileSystem.DeleteFile(index + ".lock"));
        }

        // A sparse checkout leaves a file out by that mark, so its absence is no change of it - but where something else stands in its place.
        var absent = gone.Where(name => marked[name].IsSkipWorktree && !(name.IsUtf8 && _fileSystem.KindAtName(Path.Combine(directory, name.Text)) != PathKind.None)).ToHashSet();
        var leftOut = absent.Count > 0 && await IsSparseAsync(directory, cancellationToken).ConfigureAwait(false);

        return [.. changed, .. leftOut ? gone.Where(name => !absent.Contains(name)) : gone];
    }

    public async Task<IReadOnlyList<string?>> HashWorkingFilesAsync(string directory, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var how = new Hashing(Written: false, Filtered: true, Told: [NoOptionalLocks]);
        const string What = "hash the working tree's files";
        var ids = new List<string?>(paths.Count);

        bool There(string path) => _fileSystem.IsFileOrRaise(Path.Combine(directory, path));

        foreach (var batch in paths.Chunk(HashBatch))
        {
            try
            {
                ids.AddRange(await HashAsync(directory, batch, how, What, cancellationToken).ConfigureAwait(false));
                continue;
            }
            catch (HarnessException caught) when (KnownCauses.Answerable(caught) && !batch.All(There))
            {
                // git stops at the first file it cannot open, and says nothing of the rest.
            }

            // The batch is asked again without the files found gone, which answer null; only where that fails too - another
            // went meanwhile - is each asked on its own, one whose file is not there answering null where git cannot hash it.
            var there = batch.Where(There).ToList();
            var found = new Dictionary<string, string?>(StringComparer.Ordinal);

            try
            {
                var blobs = there.Count == 0 ? [] : await HashAsync(directory, there, how, What, cancellationToken).ConfigureAwait(false);

                for (var at = 0; at < there.Count; at++)
                {
                    found[there[at]] = blobs[at];
                }
            }
            catch (HarnessException caught) when (KnownCauses.Answerable(caught) && !there.All(There))
            {
                foreach (var path in there)
                {
                    try
                    {
                        found[path] = (await HashAsync(directory, [path], how, What, cancellationToken).ConfigureAwait(false))[0];
                    }
                    catch (HarnessException unhashed) when (KnownCauses.Answerable(unhashed) && !There(path))
                    {
                        found[path] = null;
                    }
                }
            }

            ids.AddRange(batch.Select(path => found.GetValueOrDefault(path)));
        }

        return ids;
    }
}

/// <summary>
/// One path whose working file is not what the index holds - changed, gone, conflicted, or changed in the index alone - or
/// that the index does not hold.
/// </summary>
/// <param name="Name">The path, from the repository's root.</param>
/// <param name="Gone">Whether its working file is not there.</param>
/// <param name="Untracked">Whether the index does not hold it, and git does not ignore it.</param>
/// <param name="Mode">Its working file's octal mode, where git says it; <see langword="null"/> for an untracked file.</param>
public sealed record GitWorkingFile(GitName Name, bool Gone, bool Untracked, string? Mode)
{
    /// <summary>
    /// Whether its working file differs from what the index holds - an untracked or conflicted file always does; a change
    /// staged and nothing more does not - so its object is to be asked of git.
    /// </summary>
    public bool Differs { get; init; } = true;
}
