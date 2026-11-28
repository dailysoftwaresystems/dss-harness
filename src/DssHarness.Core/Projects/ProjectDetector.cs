using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;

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
        ("pubspec.yaml", "dart"),
    ];

    /// <summary>The .NET SDK's file of settings at a tree's root.</summary>
    private const string GlobalJson = "global.json";

    /// <summary>The <c>test.runner</c> of a global.json that puts <c>dotnet test</c> on Microsoft.Testing.Platform.</summary>
    private const string TestingPlatformRunner = "Microsoft.Testing.Platform";

    private readonly IFileSystem _fileSystem = fileSystem;

    public IReadOnlyList<DetectedProject> Detect(string treeRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(treeRoot);

        var detected = new List<DetectedProject>();

        if (!_fileSystem.DirectoryExists(treeRoot))
        {
            return detected;
        }

        foreach (var (marker, type) in Markers)
        {
            if (_fileSystem.FileExists(Path.Combine(treeRoot, marker)))
            {
                detected.Add(new DetectedProject(type, ".", marker));
            }
        }

        var names = _fileSystem
            .EnumerateFiles(treeRoot, recursive: false)
            .Select(file => Path.GetFileName(file))
            .OfType<string>()
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // A solution names the whole .NET build. A repository with project files but no
        // solution is still recognised, through its first project file.
        var dotnet = names.FirstOrDefault(IsSolution) ?? names.FirstOrDefault(IsProject);

        if (dotnet is not null)
        {
            detected.Add(new DetectedProject("dotnet", dotnet, dotnet, RunsOnTestingPlatform(treeRoot))
            {
                BuildOutputs = DotnetBuildOutputs.Of(_fileSystem, treeRoot, dotnet),
            });
        }

        return detected;
    }

    /// <summary>
    /// Whether the tree root's <c>global.json</c> sets <c>test.runner</c> to Microsoft.Testing.Platform, which the .NET SDK
    /// reads to run <c>dotnet test</c> on it - its name matched without regard to case, as the SDK matches it. No file, one
    /// that does not read as JSON, or any other runner leaves VSTest, the SDK's own default.
    /// </summary>
    private bool RunsOnTestingPlatform(string treeRoot)
    {
        var path = Path.Combine(treeRoot, GlobalJson);

        if (!_fileSystem.FileExists(path))
        {
            return false;
        }

        try
        {
            // Read as the SDK reads it: comments and trailing commas allowed.
            using var document = JsonDocument.Parse(_fileSystem.ReadAllText(path), JsonDepth.Document with { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("test", out var test)
                && test.ValueKind == JsonValueKind.Object
                && test.TryGetProperty("runner", out var runner)
                && runner.ValueKind == JsonValueKind.String
                && string.Equals(runner.GetString(), TestingPlatformRunner, StringComparison.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            // A global.json the SDK could not read either: dotnet refuses to start over it, whatever init seeds.
            return false;
        }
    }

    private static bool IsSolution(string name)
        => name.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase);

    private static bool IsProject(string name)
        => name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);
}
