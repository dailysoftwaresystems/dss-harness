using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// What a copy is asked to write, and an index to hold, with nothing said of whether a file can be run: for a row that is
/// about something else.
/// </summary>
internal static class NothingSaidOfRunning
{
    private static readonly HashSet<string> None = [];

    /// <summary><see cref="ISyncTransport.WriteFileAsync"/>, nothing said of whether the file can be run.</summary>
    public static Task WriteFileAsync(this ISyncTransport transport, string root, string relativePath, byte[] contents, CancellationToken cancellationToken)
        => transport.WriteFileAsync(root, relativePath, contents, executable: null, cancellationToken);

    /// <summary><see cref="ISyncTransport.PlacePiecesAsync"/>, nothing said of whether the file can be run.</summary>
    public static Task<PiecesPlaced> PlacePiecesAsync(this ISyncTransport transport, string root, string relativePath, FileContent whole, CancellationToken cancellationToken)
        => transport.PlacePiecesAsync(root, relativePath, whole, executable: null, cancellationToken);

    /// <summary><see cref="ISyncTransport.IndexAsync"/>, no file one that can be run.</summary>
    public static Task IndexAsync(this ISyncTransport transport, string root, IReadOnlyList<string> paths, CancellationToken cancellationToken)
        => transport.IndexAsync(root, paths, None, cancellationToken);

    /// <summary><see cref="IGitClient.IndexExactlyAsync"/>, no file one that can be run where git does not go by the disk.</summary>
    public static Task IndexExactlyAsync(this IGitClient git, string directory, IReadOnlyCollection<string> paths, CancellationToken cancellationToken)
        => git.IndexExactlyAsync(directory, paths, None, cancellationToken);
}
