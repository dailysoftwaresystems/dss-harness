using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// The real file system, but that the system names what stands open in one directory by another spelling of it, as it names a
/// file of a substituted or a mapped drive: the directory itself, opened, and every file and directory below it.
/// </summary>
/// <param name="inner">The file system.</param>
/// <param name="directory">The directory, absolute.</param>
internal sealed class NamedOtherwise(IFileSystem inner, string directory) : PassThroughFileSystem(inner)
{
    private readonly string _directory = inner.FinalPathAt(directory);

    /// <summary>The other spelling.</summary>
    public string Named { get; } = Path.Combine(Path.GetPathRoot(directory)!, "S");

    /// <inheritdoc/>
    public override string FinalPathOf(Stream opened) => Otherwise(base.FinalPathOf(opened));

    /// <inheritdoc/>
    public override string FinalPathAt(string path) => Otherwise(base.FinalPathAt(path));

    private string Otherwise(string final)
        => final == _directory || final.StartsWith(_directory + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? Named + final[_directory.Length..] : final;
}
