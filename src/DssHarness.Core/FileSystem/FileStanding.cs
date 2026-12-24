using DssHarness.Core.Results;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// How a file stood when it was looked at: how many bytes it held, and when it was last written and created - what
/// tells a file still standing as it was read from one written since, without reading its bytes again.
/// </summary>
/// <param name="Length">How many bytes it held.</param>
/// <param name="Written">When it was last written; <see langword="null"/> where that could not be read.</param>
/// <param name="Created">When it was created; <see langword="null"/> where that could not be read.</param>
/// <remarks>
/// The times are compared for equality alone, never ordered: one host this tool serves has a clock that steps
/// forward by about 25 seconds every few seconds, and the steps reach file times. What equality cannot see is a
/// rewrite of the same length that puts the old times back, or one within the same tick of the clock the times are kept
/// by - a file made under a name another left a moment before takes, on Windows, that one's creation time - which only
/// reading the bytes again would. A record whose writings must never be taken for each other names each writing in its
/// content instead, as the graph's manifest does (<see cref="Orchestration.OrchestrationStore.GraphManifestStands"/>).
/// </remarks>
public sealed record FileStanding(long Length, DateTime? Written, DateTime? Created)
{
    /// <summary>Whether it is a link, whose <see cref="Length"/> is its own and not that of what it leads to.</summary>
    public bool Link { get; init; }

    /// <summary>
    /// Whether a file standing as <paramref name="now"/> stands as this one did: there, the same length, and written
    /// and created when it was. A standing either of whose times could not be read confirms nothing, and a file not
    /// there stands as nothing it was.
    /// </summary>
    /// <param name="now">How the file stands now, or <see langword="null"/> where it is not there.</param>
    public bool StandsAs(FileStanding? now)
        => now is not null && Written is not null && Created is not null && this == now;

    /// <summary>
    /// How the file at <paramref name="path"/> stands now, read in one look; <see langword="null"/> where no file is
    /// there - nothing, or a directory. A link is one, standing as itself, whatever it leads to
    /// (<see cref="IsLinkToAnything"/>).
    /// </summary>
    /// <param name="path">The file.</param>
    /// <exception cref="IOException">It could not be looked up.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <remarks>
    /// One look for all three, where asking each of them alone asks the file system three times: a reading of a tree
    /// looks at every file of it once more after hashing them all.
    /// </remarks>
    public static FileStanding? Of(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var info = new FileInfo(path);

        // Refreshed, so it answers for now; a path with nothing at it, or a directory, reads as no file there, and its
        // times as the year 1601, which reads as a real time.
        info.Refresh();

        if (info.Exists ? LeadsElsewhere(info) : IsLinkToAnything(info))
        {
            // On Linux and macOS as long as what it says, byte for byte as the system has it: the runtime gives no length of
            // one that leads to a directory, and reads what one says as UTF-8, which on Linux it need not be. Gone since it
            // was looked at, it is no file there.
            long? length = OperatingSystem.IsWindows() ? info.Length : UnixFiles.LinkBytesOf(info.FullName)?.LongLength;

            return length is { } said ? new FileStanding(said, info.LastWriteTimeUtc, info.CreationTimeUtc) { Link = true } : null;
        }

        if (info.Exists)
        {
            return new FileStanding(info.Length, info.LastWriteTimeUtc, info.CreationTimeUtc);
        }

        // The runtime says of one it could not look up that it does not exist, and raises what kept it from looking only as
        // its times are asked: 1601 for nothing, and for a directory its own.
        try
        {
            _ = info.LastWriteTimeUtc;
        }
        catch (Exception met) when (KnownCauses.TheAskersPath(met))
        {
            // No file is at such a path, for any process alike.
        }

        return null;
    }

    /// <summary>
    /// Whether <paramref name="entry"/> is a link that does not itself say whether it leads to a directory, as none does on
    /// Linux and macOS. The runtime takes one there for a directory where it leads to one, which is no answer of the link,
    /// and can be one of a place that whoever asks is shown nothing of. On Windows each says it, and is taken at its word.
    /// </summary>
    /// <param name="entry">What is at a path.</param>
    internal static bool IsLinkToAnything(FileSystemInfo entry) => !OperatingSystem.IsWindows() && entry.LinkTarget is not null;

    /// <summary>
    /// Whether <paramref name="entry"/> is a link or a junction: what leads nowhere and is none has the attribute of one
    /// too, as a file a cloud or deduplication service keeps does.
    /// </summary>
    /// <param name="entry">What is at a path.</param>
    internal static bool LeadsElsewhere(FileSystemInfo entry) => entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && LinkPaths.IsLinkAt(entry.FullName);
}
