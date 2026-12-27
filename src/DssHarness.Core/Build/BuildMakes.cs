namespace DssHarness.Core.Build;

/// <summary>
/// The files a build tool itself names for what a build makes, which a project that declares no <c>buildOutputs</c> is held
/// to: CMake's for its targets (<see cref="CMakeToolchainReader.Makes"/>), MSBuild's for its projects
/// (<see cref="MSBuildWitness.Makes"/>), the one Dart's command is given (<see cref="DartAdapter.Makes(BuildRequest)"/>).
/// </summary>
/// <param name="Files">Each file, relative to the build directory or whole, in order; empty where <paramref name="Why"/> says why none is told.</param>
/// <param name="Why">Why the files the build makes are not told, as a clause that follows another; null where they are.</param>
/// <param name="By">What names them, as a sentence names it; empty where nothing does.</param>
public sealed record BuildMakes(IReadOnlyList<string> Files, string? Why, string By)
{
    /// <summary>What a build that had nothing to compile says of it, to follow <c>its build</c>, so its pass reads as no program's; null of every other.</summary>
    public string? Uncompiled { get; init; }

    /// <summary>Nothing told, for <paramref name="why"/>.</summary>
    /// <param name="why">Why, as a clause that follows another.</param>
    public static BuildMakes Untold(string why) => new([], why, string.Empty);
}
