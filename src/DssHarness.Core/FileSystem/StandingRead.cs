using DssHarness.Core.Execution;
using DssHarness.Core.Results;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// What was read of some files, kept for as long as each stands as it did when it was read (<see cref="FileStanding"/>), so
/// a caller that asks again and again reads them once, and again only where one was written since.
/// </summary>
/// <typeparam name="T">What was read of them.</typeparam>
/// <remarks>
/// For what a later reading decides for good - a look, a check made again before anything is written: what a standing cannot
/// tell, a rewrite of the same length within the clock's tick, is not seen here either.
/// </remarks>
internal sealed class StandingRead<T>
{
    private readonly IFileSystem _fileSystem;
    private readonly IReadOnlyList<(string Path, FileStanding? Standing)> _files;

    private StandingRead(IFileSystem fileSystem, IReadOnlyList<(string Path, FileStanding? Standing)> files, T read)
        => (_fileSystem, _files, Read) = (fileSystem, files, read);

    /// <summary>What was read.</summary>
    public T Read { get; }

    /// <summary>Whether every file still stands as it did; false where one was not there, or how one stands cannot be told, for that vouches for nothing.</summary>
    public bool Stands => _files.All(file => file.Standing is { } was && was.StandsAs(StandingOf(_fileSystem, file.Path)));

    /// <summary>What <paramref name="read"/> answers of <paramref name="paths"/>, each looked at before it is read, so one written meanwhile no longer stands.</summary>
    /// <param name="fileSystem">Where they are.</param>
    /// <param name="paths">The files.</param>
    /// <param name="read">Reads them.</param>
    public static StandingRead<T> Of(IFileSystem fileSystem, IEnumerable<string> paths, Func<T> read)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(read);

        var files = paths.Select(path => (path, StandingOf(fileSystem, path))).ToList();

        return new(fileSystem, files, read());
    }

    private static FileStanding? StandingOf(IFileSystem fileSystem, string path)
    {
        try
        {
            return InputFingerprint.StandingOf(fileSystem, path);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // The reading of it says why; a look that failed vouches for nothing.
            return null;
        }
    }
}
