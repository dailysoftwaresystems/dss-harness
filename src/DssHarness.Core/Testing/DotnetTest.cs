using DssHarness.Core.Build;
using DssHarness.Core.Execution;

namespace DssHarness.Core.Testing;

/// <summary>
/// How <c>dotnet test</c> runs on the build its leg made. Given nothing that names that build, it builds again - in its
/// default configuration, beside the leg's - and tests that, so a release leg's tests ran a debug build. Its args name it:
/// the file the leg builds (<see cref="LegPathNames.BuildProject"/>), everything that chooses the leg's build
/// (<see cref="LegPathNames.BuildArgs"/>), and that nothing more is built. What a <c>dotnet test</c> that names none of
/// them tests is never worked out: which project or solution it takes, and what it builds of it, differ by SDK, by test
/// platform and by option.
/// </summary>
internal static class DotnetTest
{
    /// <summary>The option that has <c>dotnet test</c> build nothing.</summary>
    public const string NoBuild = "--no-build";

    /// <summary>The option that names the solution tested on Microsoft.Testing.Platform, which takes none without it.</summary>
    public const string SolutionOption = "--solution";

    /// <summary>The option that names the project tested on Microsoft.Testing.Platform, which takes none without it.</summary>
    public const string ProjectOption = "--project";

    /// <summary>The files that hold projects rather than being one.</summary>
    private static readonly string[] Solutions = [".sln", ".slnx", ".slnf"];

    /// <summary>What says that an invocation names no build, and how it names the leg's.</summary>
    public static string OnAnotherBuild { get; } =
        "its dotnet test does not say it runs on the build this leg made, so it may build again, in its default "
        + "configuration, and test that; to test the leg's own build, its args after 'test' name "
        + $"'{string.Join("', '", OnTheLegsBuild("", testingPlatform: false))}' - on Microsoft.Testing.Platform, "
        + $"'{SolutionOption}' or '{ProjectOption}' ahead of them ('dssharness help config')";

    /// <summary>The args after <c>test</c> that have <c>dotnet test</c> run on the build the leg made, whole, and build nothing.</summary>
    /// <param name="project">The file the leg builds.</param>
    /// <param name="testingPlatform">Whether it runs on Microsoft.Testing.Platform rather than on VSTest.</param>
    public static IReadOnlyList<string> OnTheLegsBuild(string project, bool testingPlatform)
    {
        ArgumentNullException.ThrowIfNull(project);

        IReadOnlyList<string> named = !testingPlatform ? []
            : Solutions.Contains(Path.GetExtension(project), StringComparer.OrdinalIgnoreCase) ? [SolutionOption]
            : [ProjectOption];

        return [.. named, $"{{{LegPathNames.BuildProject}}}", NoBuild, $"{{{LegPathNames.BuildArgs}}}"];
    }

    /// <summary>
    /// Whether <paramref name="invocation"/> runs <c>dotnet test</c> and neither its args nor its working directory names
    /// the leg's build, or anything that build makes.
    /// </summary>
    /// <param name="invocation">A merged test invocation, as its settings write it.</param>
    public static bool NamesNoBuild(ResolvedTestInvocation invocation)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        return invocation.RunsTestsOf(DotnetAdapter.ProgramName)
            && LegPathNames.BuiltNamesIn([.. invocation.Args, invocation.WorkingDirectory]).Count == 0
            && !invocation.Args.Any(LegPathNames.IsBuildArgs);
    }

    /// <summary>
    /// What is wrong with how <paramref name="invocation"/> runs <c>dotnet test</c> on the leg's build, where its args name
    /// what chooses that build. It must build nothing: what it built would be in the leg's directory, where no record of
    /// the leg's build knows of it. And it must test the file the leg builds: told to build nothing, <c>dotnet test</c> of
    /// another solution passes over a test project never restored in the directory and passes on the rest - measured with
    /// the .NET SDKs 10.0.115 and 11.0.100, on VSTest and on Microsoft.Testing.Platform. Fewer tests are chosen by a filter.
    /// What stands after <c>--</c> is the test application's, and names nothing to <c>dotnet test</c>.
    /// </summary>
    /// <param name="invocation">The invocation, merged for one operating system.</param>
    public static IEnumerable<string> Misread(ResolvedTestInvocation invocation)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        if (!invocation.RunsTestsOf(DotnetAdapter.ProgramName) || !invocation.Args.Any(LegPathNames.IsBuildArgs))
        {
            yield break;
        }

        var own = invocation.Args.TakeWhile(argument => argument != "--").ToList();

        if (!own.Any(LegPathNames.IsBuildArgs))
        {
            yield return $"its args name '{{{LegPathNames.BuildArgs}}}' after --, where dotnet test hands it to the test "
                + "application and reads none of it; name it before --";
        }

        if (!own.Contains(NoBuild, StringComparer.Ordinal))
        {
            yield return $"its args name '{{{LegPathNames.BuildArgs}}}' with no {NoBuild} before any --, so dotnet test would "
                + $"build in the leg's own directory, where no record knows of what it makes; add {NoBuild}";
        }

        if (!own.Contains($"{{{LegPathNames.BuildProject}}}", StringComparer.Ordinal))
        {
            yield return $"its args name '{{{LegPathNames.BuildArgs}}}' and do not name '{{{LegPathNames.BuildProject}}}' as an "
                + "argument of its own before any --, so dotnet test could be of a project the leg never built, which it "
                + $"passes over under {NoBuild} while the rest pass; name it as what is tested - on Microsoft.Testing.Platform, "
                + $"after {SolutionOption} or {ProjectOption} - and choose fewer tests with a filter";
        }
    }
}
