using System.Globalization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>This machine's file system, for a test that hands it on and stands nothing in for any of it, and what a test reads of a file another process writes.</summary>
internal static class TestFiles
{
    /// <summary>This machine's file system.</summary>
    public static IFileSystem Here { get; } = new PhysicalFileSystem(FilePermissionsFactory.Create());

    /// <summary>
    /// What another process has written to <paramref name="path"/> so far, for a test that looks till it holds what it waits for: read
    /// beside any use of it, its removal and renaming among them; null where it is not there yet, or is held from every reader. A file
    /// written beside and renamed is there by its name while Windows still holds it for the renaming, which a read that shares no
    /// removal, as <see cref="File.ReadAllText(string)"/>, is refused for.
    /// </summary>
    /// <param name="path">The file.</param>
    public static string? Written(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The process id another process wrote to <paramref name="path"/>, beside it and renamed so none is read half written; null while <see cref="Written"/> has none.</summary>
    /// <param name="path">The file.</param>
    public static int? IdWritten(string path)
        => int.TryParse(Written(path), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
}
