using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;

namespace DssHarness.Core.Projects;

/// <summary>
/// Which platform <c>dotnet test</c> runs tests on: Microsoft.Testing.Platform where the <c>global.json</c> the .NET SDK
/// reads sets <c>test.runner</c> to it - its name matched without regard to case, as the SDK matches it - and VSTest, the
/// SDK's own default, for any other runner, a file that does not read as JSON, or none. The one reader of it.
/// </summary>
internal static class DotnetTestPlatform
{
    /// <summary>The <c>test.runner</c> that puts <c>dotnet test</c> on Microsoft.Testing.Platform.</summary>
    private const string TestingPlatform = "Microsoft.Testing.Platform";

    /// <summary>Whether the file of <paramref name="directory"/> itself puts <c>dotnet test</c> on Microsoft.Testing.Platform.</summary>
    /// <param name="fileSystem">What the file is read through.</param>
    /// <param name="directory">The directory.</param>
    public static bool IsTestingPlatformIn(IFileSystem fileSystem, string directory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var path = Path.Combine(directory, UpwardLookups.GlobalJson);

        if (!fileSystem.IsFileOrUnlooked(path))
        {
            return false;
        }

        try
        {
            // Read as the SDK reads it: comments and trailing commas allowed.
            using var document = JsonDepth.ParseDocument(fileSystem.ReadAllText(path), JsonDepth.Document with { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("test", out var test)
                && test.ValueKind == JsonValueKind.Object
                && test.TryGetProperty("runner", out var runner)
                && runner.ValueKind == JsonValueKind.String
                && string.Equals(runner.GetString(), TestingPlatform, StringComparison.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            // A global.json the SDK could not read either: dotnet refuses to start over it, whatever is made of it here.
            return false;
        }
    }

    /// <summary>
    /// Whether a <c>dotnet test</c> that starts in <paramref name="directory"/> runs on Microsoft.Testing.Platform: as the
    /// nearest file at or above it says, which is the only one the SDK reads.
    /// </summary>
    /// <param name="fileSystem">What the file is read through.</param>
    /// <param name="directory">Where <c>dotnet test</c> starts.</param>
    public static bool IsTestingPlatformFrom(IFileSystem fileSystem, string directory)
        => SettingsFrom(fileSystem, directory) is { } settings && IsTestingPlatformIn(fileSystem, Path.GetDirectoryName(settings)!);

    /// <summary>
    /// The <c>global.json</c> a <c>dotnet</c> that starts in <paramref name="directory"/> reads: the nearest at or above the
    /// folder it finds itself in (<see cref="LinkPaths.StartedIn(IFileSystem, string)"/>, <see cref="UpwardLookups.FoldersFrom"/>),
    /// the only one the SDK does; none where there is none. One that cannot be looked at is the one named, never taken for none
    /// there (<see cref="LookedFiles.IsFileOrUnlooked"/>): its read raises what kept it.
    /// </summary>
    /// <param name="fileSystem">What is asked whether it is there, and where a link on the way leads.</param>
    /// <param name="directory">Where <c>dotnet</c> starts.</param>
    public static string? SettingsFrom(IFileSystem fileSystem, string directory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        return UpwardLookups.FoldersFrom(LinkPaths.StartedIn(fileSystem, directory))
            .Select(at => Path.Combine(at, UpwardLookups.GlobalJson))
            .FirstOrDefault(fileSystem.IsFileOrUnlooked);
    }
}
