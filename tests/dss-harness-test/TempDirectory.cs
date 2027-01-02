using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// A throwaway directory for tests that do real file work. Services that touch the
/// file system are exercised against a real one: an in-memory substitute would
/// prove they satisfy the substitute, not that they work.
/// </summary>
public sealed class TempDirectory : IDisposable
{
    private static readonly IFileSystem Cleaner =
        new PhysicalFileSystem(FilePermissionsFactory.Create());

    public TempDirectory()
        : this(TestHost.TemporaryRoot, string.Empty)
    {
    }

    /// <summary>
    /// A directory of its own under <paramref name="root"/>, named from <paramref name="prefix"/>, rather than under the
    /// suite's temporary root: for a test of what is read from one place alone, as a path from the account's home is.
    /// </summary>
    public TempDirectory(string root, string prefix)
    {
        Path = System.IO.Path.Combine(root, prefix + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(Path);
    }

    /// <summary>Absolute path of the directory.</summary>
    public string Path { get; }

    /// <summary><paramref name="path"/> as a configured template names it: a brace of its own doubled, which the machine's temporary directory may hold.</summary>
    public static string InTemplate(string path) => path.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal);

    /// <summary>Combines a relative path against this directory.</summary>
    public string Combine(params string[] parts)
        => System.IO.Path.Combine([Path, .. parts]);

    private readonly List<string> _beside = [];

    /// <summary>
    /// A path beside this directory, never in it, whole and named from <paramref name="prefix"/> as no other is: for what a
    /// test puts outside the tree it works on. Nothing is made; whatever stands there goes with this directory.
    /// </summary>
    /// <param name="prefix">What its name begins with.</param>
    public string Beside(string prefix)
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path)!, prefix + Guid.NewGuid().ToString("N")[..8]);

        lock (_beside)
        {
            _beside.Add(path);
        }

        return path;
    }

    /// <summary>Writes a file, creating parent directories as needed.</summary>
    public string WriteFile(string relativePath, string contents = "")
    {
        var full = Combine(relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, contents);
        return full;
    }

    /// <summary>
    /// Writes a program that would start, named <paramref name="name"/> in
    /// <paramref name="relativeDirectory"/>: with <c>.exe</c> on Windows, where a bare name starts
    /// nothing, and marked executable elsewhere.
    /// </summary>
    /// <returns>The program's whole path.</returns>
    public string WriteProgram(string relativeDirectory, string name, string contents = "#!/bin/sh\nexit 0\n")
    {
        var full = WriteFile(System.IO.Path.Combine(relativeDirectory, OperatingSystem.IsWindows() ? name + ".exe" : name), contents);

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(full, File.GetUnixFileMode(full) | UnixFileMode.UserExecute);
        }

        return full;
    }

    public void Dispose()
    {
        // What the runs of the test say stands in it: held to name no step by its key before it goes.
        SaidKeys.HoldRuns(Path);

        foreach (var path in _beside.Prepend(Path))
        {
            Remove(path);
        }
    }

    private static void Remove(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                return;
            }

            // The harness's own delete, which handles the read only files git leaves
            // behind. Plain Directory.Delete refuses those on Windows.
            Cleaner.DeleteDirectory(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Cleanup must not fail a test that passed, but a failure here is also a signal
            // about the delete code under test, so it is surfaced rather than swallowed.
            TestContext.Current.AddWarning($"Could not remove temporary directory '{path}': {ex.Message}");
        }
    }
}
