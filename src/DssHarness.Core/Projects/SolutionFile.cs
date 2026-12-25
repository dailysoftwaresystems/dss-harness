using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Projects;

/// <summary>
/// Which files are solutions of .NET's, by their names, as MSBuild tells them (dotnet/msbuild main's
/// <c>FileUtilities.IsSolutionFilename</c>): in the case its system compares paths in, so <c>App.SLN</c> is one on Windows
/// and macOS, and on Linux a file MSBuild takes for a project's. Here, where MSBuild runs on the system this process runs
/// on (<see cref="PathCase.Compared"/>); on a leg, by the system the leg declares (<see cref="ComparisonOn"/>). The one
/// owner of it.
/// </summary>
internal static class SolutionFile
{
    /// <summary>What the name of a solution filter ends with: a file that names a solution, and which of its projects to build.</summary>
    private const string Filter = ".slnf";

    /// <summary>What a solution's name ends with, of either format, and a filter's of one.</summary>
    public static IReadOnlyList<string> Kinds { get; } = [".sln", ".slnx", Filter];

    /// <summary>Whether <paramref name="file"/> is a solution, or a filter of one, by its name, as MSBuild here tells it.</summary>
    /// <param name="file">The file.</param>
    public static bool IsSolution(string file) => Kinds.Any(kind => file.EndsWith(kind, PathCase.Compared));

    /// <summary>Whether <paramref name="file"/> is a filter of a solution, by its name, as MSBuild here tells it.</summary>
    /// <param name="file">The file.</param>
    public static bool IsFilter(string file) => file.EndsWith(Filter, PathCase.Compared);

    /// <summary>
    /// How MSBuild on the operating system <paramref name="os"/> compares a path's letters, and so a solution's name
    /// (<c>FileUtilities.PathComparison</c>): in any case on Windows and on macOS, and letter by letter on every other system
    /// (its <c>IsFileSystemCaseSensitive</c>, <c>!(IsWindows || IsOSX)</c>).
    /// </summary>
    /// <param name="os">The operating system, as a leg names it (<see cref="PlatformNames"/>).</param>
    public static StringComparison ComparisonOn(string os)
        => PlatformNames.Same(os, PlatformNames.Windows) || PlatformNames.Same(os, PlatformNames.MacOs)
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    /// <summary>
    /// Whether <paramref name="file"/> is a solution, or a filter of one, by its name, to MSBuild on the operating system
    /// <paramref name="os"/> (<see cref="ComparisonOn"/>).
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="os">The operating system, as a leg names it.</param>
    public static bool IsSolutionOn(string file, string os)
    {
        ArgumentNullException.ThrowIfNull(file);

        var comparison = ComparisonOn(os);

        return Kinds.Any(kind => file.EndsWith(kind, comparison));
    }

    /// <summary>Whether <paramref name="file"/> is a filter of a solution, by its name, to MSBuild on the operating system <paramref name="os"/>.</summary>
    /// <param name="file">The file.</param>
    /// <param name="os">The operating system, as a leg names it.</param>
    public static bool IsFilterOn(string file, string os)
    {
        ArgumentNullException.ThrowIfNull(file);

        return file.EndsWith(Filter, ComparisonOn(os));
    }

    /// <summary>
    /// The name <paramref name="file"/> takes to be a solution, or a filter of one, to MSBuild on the operating system
    /// <paramref name="os"/>, where its name is one only in another letter case there - its kind's ending spelt as MSBuild
    /// spells it; <see langword="null"/> where it is one there, or none in any case. MSBuild there reads such a file as a
    /// project's, and never builds it.
    /// </summary>
    /// <param name="file">The file, as configured.</param>
    /// <param name="os">The operating system, as a leg names it.</param>
    public static string? Renamed(string file, string os)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (IsSolutionOn(file, os))
        {
            return null;
        }

        var name = Path.GetFileName(file);

        // No kind's ending ends another's, so the one a name ends with in any case is its kind.
        return Kinds.FirstOrDefault(kind => name.EndsWith(kind, StringComparison.OrdinalIgnoreCase)) is { } found
            ? name[..^found.Length] + found
            : null;
    }

    /// <summary>
    /// Why <paramref name="file"/> is no solution to MSBuild on <paramref name="os"/>, where its name is one only in another
    /// letter case (<see cref="Renamed"/>): what it is, who would build it there, what MSBuild there does with it, and the
    /// name to give it; <see langword="null"/> where it is no such file. The one sentence of it, a leg's refusal and
    /// <c>init</c>'s note alike.
    /// </summary>
    /// <param name="file">The file, as configured.</param>
    /// <param name="os">The operating system, as a leg names it.</param>
    /// <param name="builders">Who would build it there, as a clause: <c>leg 'a' builds it</c>.</param>
    public static string? Misread(string file, string os, string builders)
        => Renamed(file, os) is { } renamed
            ? $"'{file}' is a solution's name only in another letter case, and MSBuild on {os}, where {builders}, compares "
                + $"a path's letters exactly: it reads the file as a project's and never builds it; rename it '{renamed}'"
            : null;
}
