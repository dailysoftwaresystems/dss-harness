namespace DssHarness.Core.FileSystem;

/// <summary>
/// A file not made because something stands at its path already (<see cref="IFileSystem.CreateNew"/>): raised for that
/// alone, read from the system's own refusal - so a create a disk's failure, a denial or a read-only file system refused is a
/// plain <see cref="IOException"/>, never taken for another's claim.
/// </summary>
public sealed class FileStandsException : IOException
{
    /// <summary>Something stands at <paramref name="path"/>.</summary>
    /// <param name="path">The path the file was to be made at.</param>
    /// <param name="innerException">What the system raised for the create.</param>
    public FileStandsException(string path, Exception innerException)
        : base($"'{path}' was not made: something stands there already.", innerException)
    {
        Path = path;
    }

    /// <summary>The path the file was to be made at.</summary>
    public string Path { get; }
}
