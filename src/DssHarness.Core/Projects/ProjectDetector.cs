using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Projects;

/// <inheritdoc cref="IProjectDetector"/>
public sealed class ProjectDetector(IFileSystem fileSystem) : IProjectDetector
{
    /// <summary>
    /// Marker files in priority order. Only the tree root is examined: guessing at
    /// depth produces confident nonsense on large repositories, and the point is to
    /// seed a starting configuration the user then edits, not to be authoritative.
    /// </summary>
    private static readonly (string Marker, string Type)[] Markers =
    [
        ("CMakeLists.txt", "cmake"),
        (Pubspec.FileName, "dart"),
    ];

    /// <summary>What a project is found by at the tree's root, as a line that found none says it.</summary>
    internal static string Looked { get; } = $"{string.Join(", ", Markers.Select(marker => marker.Marker))}, a .NET solution or a .csproj";

    private readonly IFileSystem _fileSystem = fileSystem;

    public ProjectDetection Detect(string treeRoot, string os)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(treeRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(os);

        var detected = new List<DetectedProject>();

        if (!_fileSystem.IsDirectoryOrUnlooked(treeRoot))
        {
            return new(detected, []);
        }

        var names = _fileSystem
            .EnumerateFiles(treeRoot, recursive: false)
            .Select(file => Path.GetFileName(file))
            .OfType<string>()
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Read from the listing, never asked for one by one: a root that may be listed and not searched answers no look at a
        // file in it, and its project would be passed over unsaid.
        foreach (var (marker, type) in Markers)
        {
            if (names.FirstOrDefault(name => string.Equals(name, marker, SolutionFile.ComparisonOn(os))) is { } found)
            {
                detected.Add(new DetectedProject(type, ".", marker)
                {
                    Flutter = type == "dart" && Pubspec.TakesFlutter(_fileSystem.ReadAllText(Path.Combine(treeRoot, found))),
                });
            }
        }

        // A solution names the whole .NET build. A repository with project files but no
        // solution is still recognised, through its first project file.
        var dotnet = names.FirstOrDefault(name => IsSolution(name, os)) ?? names.FirstOrDefault(IsProject);

        // A solution's name only in another letter case, which MSBuild there reads as a project's: said, never seeded.
        IReadOnlyList<string> misread =
        [
            .. names
                .Where(name => SolutionFile.Renamed(name, os) is { } renamed && IsSolution(renamed, os))
                .Select(name => SolutionFile.Misread(name, os, "the legs init seeds run"))
                .OfType<string>(),
        ];

        if (dotnet is not null)
        {
            // The one the SDK reads: the nearest at the root or above it, whose own words alone count.
            var settings = DotnetTestPlatform.SettingsFrom(_fileSystem, treeRoot);

            detected.Add(new DetectedProject("dotnet", dotnet, dotnet, settings is not null && DotnetTestPlatform.IsTestingPlatformIn(_fileSystem, Path.GetDirectoryName(settings)!))
            {
                TestSettings = settings,
                BuildOutputs = DotnetBuildOutputs.Of(_fileSystem, treeRoot, dotnet),
            });
        }

        return new(detected, misread);
    }

    /// <summary>
    /// Whether <paramref name="name"/> is a solution's to MSBuild on <paramref name="os"/>, and no filter's: a filter names
    /// part of a build, never the whole of it.
    /// </summary>
    private static bool IsSolution(string name, string os) => SolutionFile.IsSolutionOn(name, os) && !SolutionFile.IsFilterOn(name, os);

    private static bool IsProject(string name)
        => name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);
}
