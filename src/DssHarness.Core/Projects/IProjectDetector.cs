namespace DssHarness.Core.Projects;

/// <summary>
/// Recognises what kind of project a directory holds, so <c>init</c> can seed a
/// configuration that already matches the repository instead of an empty one.
/// </summary>
public interface IProjectDetector
{
    /// <summary>
    /// Returns the projects detected at <paramref name="treeRoot"/> in a fixed
    /// priority order (cmake, dart, then a solution or project file). The first entry seeds the
    /// default project. Empty when nothing recognisable is present.
    /// </summary>
    IReadOnlyList<DetectedProject> Detect(string treeRoot);
}

/// <summary>One recognised project.</summary>
/// <param name="Type">Adapter name: <c>cmake</c>, <c>dotnet</c> or <c>dart</c>.</param>
/// <param name="Path">
/// Path relative to the tree root: a directory for cmake and dart, the solution or project
/// file itself for dotnet.
/// </param>
/// <param name="Marker">The file that identified it, reported so the guess is auditable.</param>
/// <param name="TestingPlatform">
/// For dotnet, whether <c>dotnet test</c> runs the tree's tests on Microsoft.Testing.Platform rather than VSTest: the
/// tree root's <c>global.json</c> names it as <c>test.runner</c>, the one switch the .NET SDK reads to choose. The two
/// read different command lines - VSTest's <c>--logger trx</c> is refused by the other as an argument it cannot read -
/// so the test invocation init seeds is the one its platform takes.
/// </param>
public sealed record DetectedProject(string Type, string Path, string Marker, bool TestingPlatform = false)
{
    /// <summary>
    /// The files its build leaves, relative to the build directory, as a build output names them - for dotnet, each
    /// project's assembly (<see cref="DotnetBuildOutputs"/>) - so the build init seeds is witnessed; none where they
    /// cannot be read from the tree.
    /// </summary>
    public IReadOnlyList<string> BuildOutputs { get; init; } = [];
}
