using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Build;

/// <summary>
/// How MSBuild reads a path a project, a solution, a response file or its own answer writes: each backslash a separator on
/// every system, as its <c>FixFilePath</c> makes one the system's separator before the path is used - so a project written
/// on Windows builds alike on Linux and macOS. The one owner of that reading, for every reader of MSBuild's text: what a
/// build reads and leaves (<see cref="MSBuildResponseFiles"/>, <see cref="MSBuildWitness"/>,
/// <see cref="Projects.DotnetBuildOutputs"/>) and the codebase graph's, of a project and of what it imports.
/// </summary>
internal static class MSBuildPaths
{
    /// <summary><paramref name="path"/> as MSBuild fixes it for this system (its <c>FixFilePath</c>): each backslash this system's separator.</summary>
    /// <param name="path">The path, as MSBuild's text writes it.</param>
    public static string Fixed(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path.Replace('\\', Path.DirectorySeparatorChar);
    }

    /// <summary>
    /// <paramref name="path"/>, as MSBuild reads it, with <c>/</c> between its names on every system: fixed
    /// (<see cref="Fixed"/>), then written forward by the one owner of this system's separators
    /// (<see cref="PathContainment.Forward"/>).
    /// </summary>
    /// <param name="path">The path, as MSBuild's text writes it.</param>
    public static string Forward(string path) => PathContainment.Forward(Fixed(path));
}
