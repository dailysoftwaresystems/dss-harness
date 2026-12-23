using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>This machine's file system, for a test that hands it on and stands nothing in for any of it.</summary>
internal static class TestFiles
{
    /// <summary>This machine's file system.</summary>
    public static IFileSystem Here { get; } = new PhysicalFileSystem(FilePermissionsFactory.Create());
}
