using DssHarness.Core.Build;
using DssHarness.Core.Execution;

namespace DssHarness.Core.Testing;

/// <summary>
/// How <c>dotnet test</c> runs on the build its leg made. Given nothing that names that build, it builds again - in its
/// default configuration, beside the leg's - and tests that, so a release leg's tests ran a debug build. Its args name it:
/// the file the leg builds (<see cref="LegPathNames.BuildProject"/>), everything that chooses the leg's build
/// (<see cref="LegPathNames.BuildArgs"/>), and that nothing more is built. Whether it then ran that build, and all of it,
/// is never worked out from its args: MSBuild says it (<see cref="MSBuildWitness"/>). What a <c>dotnet test</c> that names
/// none of them tests is not worked out either: which project or solution it takes, and what it builds of it, differ by
/// SDK, by test platform and by option.
/// </summary>
internal static class DotnetTest
{
    /// <summary>The option that has <c>dotnet test</c> build nothing.</summary>
    public const string NoBuild = "--no-build";

    /// <summary>
    /// The option that names the solution tested on Microsoft.Testing.Platform, which the .NET SDK 10.0.115 takes none
    /// without; 11.0.100 takes one either way.
    /// </summary>
    public const string SolutionOption = "--solution";

    /// <summary>The option that names the project tested on Microsoft.Testing.Platform.</summary>
    public const string ProjectOption = "--project";

    /// <summary>The option that names assemblies to test on Microsoft.Testing.Platform, whatever project made them.</summary>
    private const string ModulesOption = "--test-modules";

    /// <summary>The files that hold projects rather than being one.</summary>
    private static readonly string[] Solutions = [".sln", ".slnx", ".slnf"];

    /// <summary>The kinds of file a build makes that <c>dotnet test</c> tests as it is.</summary>
    private static readonly string[] Assemblies = [".dll", ".exe"];

    /// <summary>What says that nothing holds an invocation to the leg's build, and how its args do.</summary>
    public static string NotHeld { get; } =
        "nothing holds its dotnet test to the build this leg made: its args do not name "
        + $"'{{{LegPathNames.BuildArgs}}}', so what it tests may be built again, or be what another build left; to test the "
        + "leg's own build - every test of the file it builds, fewer by a filter - its args after 'test' name "
        + $"'{string.Join("', '", OnTheLegsBuild("", testingPlatform: false))}' - on Microsoft.Testing.Platform, "
        + $"'{SolutionOption}' or '{ProjectOption}' ahead of them and '{MSBuildWitness.NoLaunchProfile}' after ('dssharness help config')";

    /// <summary>The args after <c>test</c> that have <c>dotnet test</c> run on the build the leg made, whole, and build nothing.</summary>
    /// <param name="project">The file the leg builds.</param>
    /// <param name="testingPlatform">Whether it runs on Microsoft.Testing.Platform rather than on VSTest.</param>
    public static IReadOnlyList<string> OnTheLegsBuild(string project, bool testingPlatform)
    {
        ArgumentNullException.ThrowIfNull(project);

        IReadOnlyList<string> named = !testingPlatform ? []
            : Solutions.Contains(Path.GetExtension(project), StringComparer.OrdinalIgnoreCase) ? [SolutionOption]
            : [ProjectOption];

        return [.. named, $"{{{LegPathNames.BuildProject}}}", NoBuild, $"{{{LegPathNames.BuildArgs}}}", .. testingPlatform ? [MSBuildWitness.NoLaunchProfile] : Array.Empty<string>()];
    }

    /// <summary>
    /// Whether <paramref name="invocation"/> runs <c>dotnet test</c> and nothing holds it to the leg's build: its args name
    /// neither what chooses that build nor a file it makes as what is tested. A directory of the build says nothing of it:
    /// where results go, where it starts, or the build's own directory with no configuration, in which it builds another.
    /// </summary>
    /// <param name="invocation">A merged test invocation, as its settings write it.</param>
    public static bool IsNotHeld(ResolvedTestInvocation invocation)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        return invocation.RunsTestsOf(DotnetAdapter.ProgramName)
            && !invocation.Args.Any(LegPathNames.IsBuildArgs)
            && !TestsAFileItsLegBuilt(invocation);
    }

    /// <summary>
    /// What is wrong with how <paramref name="invocation"/> names what the leg's build is given. Only <c>dotnet test</c>
    /// is given it: another program, or another of dotnet's commands, could build what it runs, or run anything, and
    /// nothing here would know. With what chooses the build, it must build nothing, and test the file the leg builds, of
    /// which a filter chooses fewer tests: said of the settings as they are read, before the leg is built for tests that
    /// its build could never pass. What else its args, a variable or a file have it do is told as it runs. What stands
    /// after <c>--</c> is the test application's, and names nothing to <c>dotnet test</c>.
    /// </summary>
    /// <param name="invocation">The invocation, merged for one operating system.</param>
    public static IEnumerable<string> Misread(ResolvedTestInvocation invocation)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        var named = invocation.Args
            .SelectMany(LegPathNames.NamesIn)
            .Where(name => LegPathNames.Given.Contains(name, StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (named.Count == 0)
        {
            yield break;
        }

        if (!invocation.RunsTestsOf(DotnetAdapter.ProgramName))
        {
            yield return $"its args name '{{{string.Join("}' and '{", named)}}}', which are for '{DotnetAdapter.ProgramName} "
                + $"{ResolvedTestInvocation.TestCommandName}' alone: nothing says what another command would build, and test";

            yield break;
        }

        if (!invocation.Args.Any(LegPathNames.IsBuildArgs))
        {
            yield break;
        }

        // Where the core count's arguments go, after the rest and so after any --, and only where a run is given them.
        var own = invocation.Args
            .Concat(CoreCounts.Arguments(invocation.CoresArgs, cores: 1, invocation.Args))
            .TakeWhile(argument => argument != "--")
            .ToList();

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
                + "argument of its own before any --, so dotnet test could be of another project than the leg builds; name "
                + "it as what is tested - on Microsoft.Testing.Platform, "
                + $"after {SolutionOption} or {ProjectOption} - and choose fewer tests with a filter";
        }
    }

    /// <summary>
    /// Whether <paramref name="invocation"/> names what is tested as a file the leg's build makes: an assembly of it or its
    /// one product, straight after <c>test</c> or another such, or what <see cref="ModulesOption"/> is given. One that
    /// stands anywhere else, as what an option is given - after a space, or glued to its option by <c>=</c> or <c>:</c>,
    /// whatever that option is called - says nothing of what is tested.
    /// </summary>
    private static bool TestsAFileItsLegBuilt(ResolvedTestInvocation invocation)
    {
        var own = invocation.Args.TakeWhile(argument => argument != "--").ToList();
        var tested = own
            .SkipWhile(argument => argument != ResolvedTestInvocation.TestCommandName)
            .Skip(1)
            .TakeWhile(argument => argument == $"{{{LegPathNames.Product}}}"
                || (!argument.StartsWith('-') && Assemblies.Contains(Path.GetExtension(argument), StringComparer.OrdinalIgnoreCase)));
        var modules = own.Where((argument, index) =>
            (index > 0 && own[index - 1] == ModulesOption) || MSBuildWitness.HoldsValueOf(ModulesOption, argument));

        return tested.Concat(modules).Any(argument => LegPathNames.BuiltNamesIn([argument, invocation.WorkingDirectory]).Count > 0);
    }
}
