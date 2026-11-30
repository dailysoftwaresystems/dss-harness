using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Text;

namespace DssHarness.Core.Build;

/// <summary>
/// The response file MSBuild reads with nothing on its command line naming it: <c>Directory.Build.rsp</c>, the nearest in
/// the directory of what it builds or above it. What it holds is arguments to the build, so it chooses the build as the
/// command line does, and nothing MSBuild keeps says what it held.
/// </summary>
internal static class MSBuildResponseFile
{
    /// <summary>Its name.</summary>
    public const string FileName = "Directory.Build.rsp";

    /// <summary>The variable that names its own directory, which says nothing of anything else.</summary>
    private const string OwnDirectory = "%MSBuildThisFileDirectory%";

    /// <summary>Another response file, named as an argument, or a variable: either is read as the build starts.</summary>
    private static readonly Regex Elsewhere = LinearRegex.Compile(@"(^|[\s""])@[^\s]|%[^%\r\n]+%", RegexOptions.Multiline);

    /// <summary>The one read for a build of <paramref name="built"/>, or <see langword="null"/> where there is none.</summary>
    /// <param name="fileSystem">Looks for it.</param>
    /// <param name="built">The project or solution built, whole.</param>
    public static string? For(IFileSystem fileSystem, string built)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        for (var directory = Path.GetDirectoryName(built); !string.IsNullOrEmpty(directory); directory = Path.GetDirectoryName(directory))
        {
            var file = Path.Combine(directory, FileName);

            if (fileSystem.FileExists(file))
            {
                return file;
            }
        }

        return null;
    }

    /// <summary>
    /// What <paramref name="file"/> gives the build, or <see langword="null"/> where its text does not say it all: it cannot
    /// be read, or names another response file or a variable, whose own text or value is part of it.
    /// </summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="file">The response file.</param>
    public static string? Given(IFileSystem fileSystem, string file)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        try
        {
            var text = fileSystem.ReadAllText(file);

            return Elsewhere.IsMatch(text.Replace(OwnDirectory, "", StringComparison.OrdinalIgnoreCase)) ? null : text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
