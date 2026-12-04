using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>A file system where one program's file stands by a short name, whose long name is another's: as Windows names a file it keeps a short name for.</summary>
/// <param name="shortName">The program's path by its short name.</param>
/// <param name="longName">The path its short name stands for.</param>
internal sealed class ShortNamedProgram(string shortName, string longName) : PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()))
{
    public override bool FileExists(string path) => Is(path) || base.FileExists(path);

    public override bool IsLink(string path) => !Is(path) && base.IsLink(path);

    public override string FinalPathAt(string directory) => Is(directory) ? longName : base.FinalPathAt(directory);

    private bool Is(string path) => string.Equals(path, shortName, StringComparison.OrdinalIgnoreCase);
}
