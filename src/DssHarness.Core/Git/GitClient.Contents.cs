using System.Text;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Git;

/// <summary>One side of a file two trees are compared by, held outside both.</summary>
/// <param name="File">The file that holds its content, whole-named: a link's is the target it names.</param>
/// <param name="Executable">Whether it can be run.</param>
/// <param name="Link">Whether it is a symbolic link.</param>
public sealed record GitContentSide(string File, bool Executable, bool Link);

/// <summary>Both sides of one path.</summary>
/// <param name="Path">The path, relative to the repository's root with forward separators.</param>
/// <param name="Before">What stood there; null where nothing did.</param>
/// <param name="After">What stands there; null where nothing does.</param>
public sealed record GitContentPair(string Path, GitContentSide? Before, GitContentSide? After);

/// <summary>The diff of contents no tree of the repository holds.</summary>
public sealed partial class GitClient
{
    public Task DiffContentsAsync(string directory, IReadOnlyList<GitContentPair> pairs, Func<string, CancellationToken, ValueTask> line, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(pairs);
        ArgumentNullException.ThrowIfNull(line);

        const string what = "compare both sides of what changed";

        return HandingAsync(what, async scratch =>
        {
            // Alone, without the repository's objects beside it: every object the two trees hold is written here, and git asked to
            // write one it finds in another store sets the time of that one instead, a write in the repository.
            var store = new ObjectStore(Path.Combine(scratch, "objects"), Alternate: null);
            _fileSystem.CreateDirectory(store.Directory);
            var files = pairs.SelectMany(pair => new[] { pair.Before?.File, pair.After?.File }).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
            var ids = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var batch in CommandLineBatches(files))
            {
                var hashed = await HashAsync(directory, batch, new Hashing(Written: true, Filtered: false, Store: store), what, cancellationToken).ConfigureAwait(false);

                foreach (var (file, id) in batch.Zip(hashed))
                {
                    ids[file] = id;
                }
            }

            var before = await TreeAsync("before", pair => pair.Before).ConfigureAwait(false);
            var after = await TreeAsync("after", pair => pair.After).ConfigureAwait(false);
            var diff = Path.Combine(scratch, "diff");
            var result = await RunCoreAsync(
                directory,
                [NoOptionalLocks, "diff", "--no-color", "--find-renames=100%", "--submodule=short", "--src-prefix=a/", "--dst-prefix=b/", $"--output={diff}", before, after, "--"],
                echoOutput: false,
                indexFile: null,
                standardInput: null,
                cancellationToken,
                objects: store).ConfigureAwait(false);

            Ensure(result, what);

            using var reader = new StreamReader(_fileSystem.OpenRead(diff), Encoding.UTF8, detectEncodingFromByteOrderMarks: false);

            await foreach (var read in RecordsAsync(reader, '\n', cancellationToken).ConfigureAwait(false))
            {
                await TheirsAsync(async () => await line(read.EndsWith('\r') ? read[..^1] : read, cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
            }

            return true;

            // One side of every pair as a tree of the question's own, by an index of its own.
            async Task<string> TreeAsync(string name, Func<GitContentPair, GitContentSide?> side)
            {
                var index = Path.Combine(scratch, name);
                var entries = new StringBuilder();

                foreach (var pair in pairs)
                {
                    if (side(pair) is { } held)
                    {
                        entries.Append(held.Link ? "120000" : held.Executable ? "100755" : "100644").Append(' ').Append(ids[held.File]).Append(" 0\t").Append(pair.Path).Append('\0');
                    }
                }

                var filled = await RunCoreAsync(directory, ["update-index", "--no-split-index", "-z", "--index-info"], echoOutput: false, index, entries.ToString(), cancellationToken, objects: store).ConfigureAwait(false);
                Ensure(filled, what);

                var tree = await RunCoreAsync(directory, ["write-tree"], echoOutput: false, index, standardInput: null, cancellationToken, objects: store).ConfigureAwait(false);
                Ensure(tree, what);

                return tree.StandardOutput.Trim();
            }
        });
    }
}
