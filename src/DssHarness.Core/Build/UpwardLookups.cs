namespace DssHarness.Core.Build;

/// <summary>
/// What a build looks for in the directory of a project or a solution and in each above it, by the names the tools give
/// those files: MSBuild's imports and response file, the SDK's version, NuGet's sources - in each spelling it reads where
/// case tells names apart - the tools the repository installs, and the settings a test run takes by itself. So a file of
/// such a name reaches every build below it without any project naming it, and one that is taken away is looked for
/// further up. The one owner of those names, read by the codebase graph, which links a project to each such file above it,
/// and by the copy a red test is run again in, which a lookup leaving it would read the main tree's file from.
/// </summary>
public static class UpwardLookups
{
    /// <summary>What a build of a project or of a solution looks for in its directory and in each above it.</summary>
    public static IReadOnlyList<string> Above { get; } =
    [
        "Directory.Build.rsp", "global.json", "nuget.config", "NuGet.config", "NuGet.Config", ".config/dotnet-tools.json", ".runsettings",
    ];

    /// <summary>What it looks for there of a project besides.</summary>
    public static IReadOnlyList<string> AboveProject { get; } = ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", .. Above];

    /// <summary>What it looks for there of a solution besides.</summary>
    public static IReadOnlyList<string> AboveSolution { get; } = ["Directory.Solution.props", "Directory.Solution.targets", .. Above];

    /// <summary>Every name a build looks for above what it builds, of a project or of a solution, each once.</summary>
    private static readonly IReadOnlyList<string> Every = [.. AboveProject.Concat(AboveSolution).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// The name a build looks for above what it builds that <paramref name="path"/> is - its file's name, or its last two
    /// parts for one looked for in a directory of its own (<c>.config/dotnet-tools.json</c>) - by its spelling; null where it
    /// is none.
    /// </summary>
    /// <param name="path">A path relative to a tree's root, with forward separators.</param>
    public static string? LookedFor(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        foreach (var name in Every)
        {
            if (string.Equals(path, name, StringComparison.Ordinal) || (path.EndsWith(name, StringComparison.Ordinal) && path[path.Length - name.Length - 1] == '/'))
            {
                return name;
            }
        }

        return null;
    }
}
