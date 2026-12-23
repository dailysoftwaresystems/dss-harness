using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The sources a bind's compilers read - the tree's own compiler's, each other's share, and the compiler that runs a project's
/// generators - with what tells whether each was read as the tree lists it (<see cref="StandAsync"/>). A bind's keys are made of
/// the listed blobs, and its compilers read the disk after: a source written between and put back before the next sync leaves
/// nothing that sync sees moved, so what was bound of the text between is held under no key of the listed one's.
/// </summary>
/// <param name="fileSystem">Reads the sources.</param>
/// <param name="paths">How the tree's file system compares paths.</param>
internal sealed class SourceReads(IFileSystem fileSystem, StringComparer paths)
{
    /// <summary>Each source read whose bytes do not hash to its listed blob - read otherwise than listed, or one git cleans -, with how it stood before its first such read; null where it was not there.</summary>
    private readonly Dictionary<string, FileStanding?> _unproven = new(paths);

    /// <summary>What each source read that the tree does not list stands for by what was read of it, each reading of it.</summary>
    private readonly HashSet<(string Path, string Digest)> _unlisted = [];

    /// <summary>Each file a child was given to read by its path, with how it stood before the child began.</summary>
    private readonly Dictionary<string, FileStanding?> _given = new(paths);

    /// <summary>Each file read since the reads were last held to the listing (<see cref="StandAsync"/>).</summary>
    private readonly HashSet<string> _read = new(paths);

    /// <summary>The text of each file read as the reads were held to the listing, by its path: given to the first who asks for it, never read again for that.</summary>
    private readonly Dictionary<string, string?> _ahead = new(paths);

    /// <summary>The blob the tree lists the file at a full path by; null of one it does not list.</summary>
    public Func<string, string?> ListedAs { get; set; } = _ => null;

    /// <summary>What stands for a source not there, where a source's content is told by a digest.</summary>
    public const string Absent = "absent";

    /// <summary>
    /// The text of the source at <paramref name="path"/> as <paramref name="fileSystem"/> holds it, its encoding told by its byte
    /// order mark, else UTF-8; null where it is not there. The one reading of a source's text the compiler is given.
    /// </summary>
    /// <param name="fileSystem">The file system the source is read through.</param>
    /// <param name="path">The source's full path.</param>
    public static string? TextOf(IFileSystem fileSystem, string path) => BytesOf(fileSystem, path) is { } bytes ? Text(bytes) : null;

    /// <summary>The text of the source at <paramref name="path"/> (<see cref="TextOf(IFileSystem, string)"/>), held to what the tree lists.</summary>
    /// <param name="path">The source's full path.</param>
    public string? TextOf(string path)
    {
        Work.Step();

        if (_ahead.Remove(path, out var ahead))
        {
            return ahead;
        }

        _read.Add(path);
        var seen = Standing(path);
        var bytes = BytesOf(fileSystem, path);
        var text = bytes is null ? null : Text(bytes);

        if (ListedAs(path) is not { } blob)
        {
            _unlisted.Add((path, text is null ? Absent : FileContentHash.OfText(text)));
        }
        else if (bytes is null || !Holds(bytes, blob))
        {
            _unproven.TryAdd(path, bytes is null ? null : seen);
        }

        return text;
    }

    /// <summary>Tells that a child is about to read the file at <paramref name="path"/>, whose reading is held to how the file stands once it ended.</summary>
    /// <param name="path">The file's full path.</param>
    public void Give(string path)
    {
        Work.Step();
        _given.TryAdd(path, Standing(path));
    }

    /// <summary>
    /// Whether each source read since the last time this was asked was read as the tree lists it: its bytes hash to its listed
    /// blob - as they are, or with its line ends as git keeps them -, or, where they do not, the tree lists it by that blob
    /// still and it stands as its read saw it (<paramref name="listed"/>), as the graph's own reads are held; one the tree does
    /// not list, by what stands for it in a key (<paramref name="content"/>); one a child read, by its standing before the
    /// child began, still its own, and by what it holds - read here where the bind did not read it since, its text kept for the
    /// first who asks for it.
    /// </summary>
    /// <param name="content">What stands for a source the tree does not list in a key, by its full path.</param>
    /// <param name="listed">Whether the tree lists each of these by its blob still and each stands as seen; null where nothing tells, and each is taken to.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    public async Task<bool> StandAsync(Func<string, string> content, Func<IReadOnlyList<(string Path, FileStanding? Seen)>, CancellationToken, Task<bool>>? listed, CancellationToken cancellationToken)
    {
        _ahead.Clear();

        foreach (var path in Work.Each(_given.Keys).Where(path => !_read.Contains(path)))
        {
            _ahead[path] = TextOf(path);
        }

        var stand = _given.All(file => Standing(file.Key) is var now && (now?.Length, now?.Written) == (file.Value?.Length, file.Value?.Written))
            && Work.Each(_unlisted).All(read => content(read.Path) == read.Digest)
            && (_unproven.Count == 0 || listed is null || await listed([.. _unproven.Select(read => (read.Key, read.Value))], cancellationToken).ConfigureAwait(false));

        _read.Clear();
        _given.Clear();
        _unlisted.Clear();
        _unproven.Clear();
        return stand;
    }

    /// <summary>How the file at <paramref name="path"/> stands; null where it is not there or cannot be looked at, as nothing it was.</summary>
    private FileStanding? Standing(string path)
    {
        try
        {
            return fileSystem.StandingOf(path);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>Whether <paramref name="bytes"/> are those of <paramref name="blob"/>, or are once each line feed's carriage return is left out, as git keeps a text whose line ends its working file has another way.</summary>
    private static bool Holds(byte[] bytes, string blob)
    {
        if (WorkflowCache.BlobSha(bytes) == blob)
        {
            return true;
        }

        var kept = new byte[bytes.Length];
        var length = 0;

        for (var at = 0; at < bytes.Length; at++)
        {
            if (bytes[at] != (byte)'\r' || at + 1 == bytes.Length || bytes[at + 1] != (byte)'\n')
            {
                kept[length++] = bytes[at];
            }
        }

        return length < bytes.Length && WorkflowCache.BlobSha(kept[..length]) == blob;
    }

    private static byte[]? BytesOf(IFileSystem fileSystem, string path)
    {
        if (!fileSystem.IsFileOrUnlooked(path))
        {
            return null;
        }

        using var stream = fileSystem.OpenRead(path);
        using var held = new MemoryStream();
        stream.CopyTo(held);
        return held.ToArray();
    }

    private static string Text(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
