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
    /// default project. Empty when nothing recognisable is present. A solution is told by its name as
    /// MSBuild on <paramref name="os"/>, the system the seeded legs run on, tells one; a file whose name is
    /// a solution's only in another letter case there is no solution, and is said.
    /// </summary>
    /// <param name="treeRoot">The tree's root.</param>
    /// <param name="os">The operating system the legs it seeds run on, as a leg names it.</param>
    ProjectDetection Detect(string treeRoot, string os);
}

/// <summary>What <see cref="IProjectDetector.Detect"/> found.</summary>
/// <param name="Projects">The projects, in priority order; the first seeds the default project.</param>
/// <param name="Misread">
/// Why each file at the root whose name is a solution's only in another letter case was not taken for one, a sentence
/// each (<see cref="SolutionFile.Misread"/>): MSBuild on the legs' system reads it as a project's.
/// </param>
public sealed record ProjectDetection(IReadOnlyList<DetectedProject> Projects, IReadOnlyList<string> Misread);

/// <summary>One recognised project.</summary>
/// <param name="Type">Adapter name: <c>cmake</c>, <c>dotnet</c> or <c>dart</c>.</param>
/// <param name="Path">
/// Path relative to the tree root: a directory for cmake and dart, the solution or project
/// file itself for dotnet.
/// </param>
/// <param name="Marker">The file that identified it, reported so the guess is auditable.</param>
/// <param name="TestingPlatform">
/// For dotnet, whether <c>dotnet test</c> runs the tree's tests on Microsoft.Testing.Platform rather than VSTest: the
/// <c>global.json</c> the .NET SDK reads, the nearest at the tree's root or above it, names it as <c>test.runner</c>, the
/// one switch it chooses by. The two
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

    /// <summary>For dotnet, the <c>global.json</c> that decided <see cref="TestingPlatform"/>, whole, so the choice is auditable; null where there is none, and VSTest is the SDK's own.</summary>
    public string? TestSettings { get; init; }

    /// <summary>For dart, whether its <c>pubspec.yaml</c> takes the Flutter SDK (<see cref="Pubspec.TakesFlutter"/>), so <c>flutter test</c> runs its tests, which <c>dart test</c> cannot.</summary>
    public bool Flutter { get; init; }
}
