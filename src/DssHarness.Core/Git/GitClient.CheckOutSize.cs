using System.Text;
using DssHarness.Core.Codebase;

namespace DssHarness.Core.Git;

/// <summary>What a checkout of a commit writes (<see cref="IGitClient.SizeOfCheckOutAsync"/>).</summary>
/// <param name="Bytes">What the files whose size the repository tells come to.</param>
/// <param name="Untold">How many more there are, whose size it does not tell: a partial clone holds neither them nor how large they are.</param>
public sealed record GitCheckOutSize(long Bytes, int Untold)
{
    /// <summary>Whether the commit names submodules, whose files are none of these.</summary>
    public bool NamesSubmodules { get; init; }
}

public sealed partial class GitClient
{
    /// <summary>What the size of a checkout turns on: a partial clone's remotes, and what Git LFS writes a file with.</summary>
    private const string CheckOutSettings = @"^(extensions\.partialclone|remote\..*\.promisor|filter\.lfs\.(smudge|process))$";

    /// <summary>Whether the checkout at <paramref name="directory"/> leaves files out by its sparse patterns.</summary>
    private async Task<bool> IsSparseAsync(string directory, CancellationToken cancellationToken)
    {
        // Git's own exit for a setting nobody made is 1.
        var sparse = await RunAsync(directory, ["config", "--type=bool", "--get", "core.sparsecheckout"], cancellationToken: cancellationToken).ConfigureAwait(false);
        EnsureAsked(sparse, "read whether the checkout is sparse");

        return sparse.Succeeded && sparse.StandardOutput.Trim() == "true";
    }

    public async Task<GitCheckOutSize> SizeOfCheckOutAsync(string directory, string commit, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);

        var files = (await ListTreeAsync(directory, commit, cancellationToken, fetches: false).ConfigureAwait(false)).Where(entry => entry.IsFile).ToList();

        if (await IsSparseAsync(directory, cancellationToken).ConfigureAwait(false))
        {
            // The index says which paths the patterns leave out, by git's own reading of them; a path it does not hold is counted.
            var left = (await ReadIndexAsync(directory, paths: null, cancellationToken, fetches: false).ConfigureAwait(false))
                .Where(entry => entry.IsSkipWorktree)
                .Select(entry => entry.Name)
                .ToHashSet();
            _ = files.RemoveAll(file => left.Contains(file.Name));
        }

        var settings = await RunAsync(directory, ["config", "--null", "--get-regexp", CheckOutSettings], cancellationToken: cancellationToken).ConfigureAwait(false);
        EnsureAsked(settings, "read what the size of a checkout turns on");
        var set = settings.Succeeded ? Records(settings.StandardOutput).Select(entry => entry.Split('\n', 2)).ToList() : [];

        var held = set.Exists(setting => !setting[0].StartsWith("filter.", StringComparison.Ordinal))
            ? await HeldOfAsync(directory, commit, cancellationToken).ConfigureAwait(false)
            : null;
        var ids = files.Select(file => file.ObjectId).Distinct(StringComparer.Ordinal).Where(id => held?.Contains(id) != false).ToList();
        var sizes = ids.Zip(await SizesOfBlobsAsync(directory, ids, fetches: false, cancellationToken).ConfigureAwait(false))
            .Where(read => read.Second is not null)
            .ToDictionary(read => read.First, read => read.Second!.Value, StringComparer.Ordinal);

        // Where no filter of Git LFS is set, or it is told to skip, a checkout writes the pointers themselves.
        var writes = set.Where(setting => setting[0].StartsWith("filter.", StringComparison.Ordinal)).ToList();

        if (writes.Count > 0 && !writes.Exists(setting => setting is [_, var command] && command.Contains("--skip", StringComparison.Ordinal)))
        {
            await NameWhatPointersStandForAsync(directory, sizes, cancellationToken).ConfigureAwait(false);
        }

        return new(files.Sum(file => sizes.GetValueOrDefault(file.ObjectId)), files.Count(file => !sizes.ContainsKey(file.ObjectId))) { NamesSubmodules = files.Exists(file => file.Name.Text == ".gitmodules") };
    }

    /// <summary>Puts, for each blob of <paramref name="sizes"/> that is the pointer of a file Git LFS keeps here, the size it names in the place of its own.</summary>
    private async Task NameWhatPointersStandForAsync(string directory, Dictionary<string, long> sizes, CancellationToken cancellationToken)
    {
        var filtered = await RunForBytesAsync(directory, [NoOptionalLocks, "ls-files", "--stage", "-z", "--", ":(top,attr:filter=lfs)"], cancellationToken, fetches: false).ConfigureAwait(false);
        Ensure(filtered, "list the files Git LFS keeps");

        // '<mode> <object> <stage>TAB<name>'.
        var asked = Records(filtered.StandardOutput)
            .Select(entry => entry.Split(' ', 3))
            .Where(fields => fields.Length == 3 && sizes.TryGetValue(fields[1], out var size) && size < CodeFileText.LfsPointerUnder)
            .Select(fields => fields[1])
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var pointers = await ReadBatchAsync(directory, asked, "read the pointers of the files Git LFS keeps", store: null, cancellationToken, fetches: false).ConfigureAwait(false);

        foreach (var (id, read) in asked.Zip(pointers))
        {
            if (read is { Type: "blob" } blob && CodeFileText.SizeAPointerNames(Encoding.Latin1.GetBytes(blob.Content)) is { } named)
            {
                sizes[id] = named;
            }
        }
    }

    /// <summary>
    /// The objects of <paramref name="commit"/>'s tree that a partial clone holds: git's own walk of them, which goes past one it lacks and fetches none, whatever
    /// git it is - one from before <see cref="GitOwnSettings.NoLazyFetchVariable"/> ends over the first it is refused, asked for any other way.
    /// </summary>
    private async Task<HashSet<string>> HeldOfAsync(string directory, string commit, CancellationToken cancellationToken)
    {
        var walked = await RunForBytesAsync(directory, ["rev-list", "--objects", "--no-object-names", "--missing=print", $"{commit}^{{tree}}"], cancellationToken, fetches: false).ConfigureAwait(false);
        Ensure(walked, $"list which objects of {commit} are here");

        // One it lacks is listed with a '?' before its id.
        return walked.OutputLines.Where(line => !line.StartsWith('?')).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Raises where <paramref name="result"/>, git's answer for a setting, is no answer: it exits 1 where nobody set one.</summary>
    private static void EnsureAsked(GitCommandResult result, string what)
    {
        if (result.ExitCode != 1 || result.TimedOut)
        {
            Ensure(result, what);
        }
    }
}
