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

    /// <summary>
    /// The option that names the solution tested on Microsoft.Testing.Platform, which the .NET SDK 10.0.115 takes none
    /// without; 11.0.100 takes one either way.
    /// </summary>
    public const string SolutionOption = "--solution";

    /// <summary>The option that names the project tested on Microsoft.Testing.Platform.</summary>
    public const string ProjectOption = "--project";

    /// <summary>The option that names assemblies to test on Microsoft.Testing.Platform, whatever project made them.</summary>
    private const string ModulesOption = "--test-modules";

    /// <summary>What the property that has <c>dotnet test</c> build, or not, ends with, whatever it is written as.</summary>
    private const string NoBuildProperty = "NoBuild=";

    /// <summary>The files that hold projects rather than being one.</summary>
    private static readonly string[] Solutions = [".sln", ".slnx", ".slnf"];

    /// <summary>The kinds of file a build makes that <c>dotnet test</c> tests as it is.</summary>
    private static readonly string[] Assemblies = [".dll", ".exe"];

    /// <summary>MSBuild's switch that says what to do, by each name it has.</summary>
    private static readonly string[] TargetSwitches = ["target", "t"];

    /// <summary>What says that nothing holds an invocation to the leg's build, and how its args do.</summary>
    public static string NotHeld { get; } =
        "nothing holds its dotnet test to the build this leg made: its args do not name "
        + $"'{{{LegPathNames.BuildArgs}}}', so what it tests may be built again, or be what another build left; to test the "
        + "leg's own build - every test of the file it builds, fewer by a filter - its args after 'test' name "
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
    /// nothing here would know. With what chooses the build, it must build nothing: what it built would be in the leg's
    /// directory, where no record of the leg's build knows of it. And it must test the file the leg builds: told to build
    /// nothing, <c>dotnet test</c> of another solution passes over a test project never restored in the directory and
    /// passes on the rest - measured with the .NET SDKs 10.0.115 and 11.0.100, on VSTest and on
    /// Microsoft.Testing.Platform. Fewer tests are chosen by a filter. What stands after <c>--</c> is the test
    /// application's, and names nothing to <c>dotnet test</c>.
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

        // Where the core count's arguments go, after the rest and so after any --.
        var own = invocation.Args.Concat(invocation.CoresArgs).TakeWhile(argument => argument != "--").ToList();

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

        foreach (var builds in Building(own))
        {
            yield return $"its args name '{{{LegPathNames.BuildArgs}}}' and hold {builds}, with which dotnet test could build "
                + "in the leg's own directory all the same, where no record knows of what it makes; take it out, and say "
                + $"{NoBuild} alone";
        }

        if (!own.Contains($"{{{LegPathNames.BuildProject}}}", StringComparer.Ordinal))
        {
            yield return $"its args name '{{{LegPathNames.BuildArgs}}}' and do not name '{{{LegPathNames.BuildProject}}}' as an "
                + "argument of its own before any --, so dotnet test could be of a project the leg never built, which it "
                + $"passes over under {NoBuild} while the rest pass; name it as what is tested - on Microsoft.Testing.Platform, "
                + $"after {SolutionOption} or {ProjectOption} - and choose fewer tests with a filter";
        }
    }

    /// <summary>
    /// What <paramref name="own"/> holds that has <c>dotnet test</c> build beside <see cref="NoBuild"/>, each as a sentence
    /// names it. Measured with the .NET SDKs 10.0.115 and 11.0.100: it is a switch that takes a value, after a space on
    /// Microsoft.Testing.Platform and, with 11.0.100 there, after <c>:</c> or <c>=</c>; on VSTest the property it sets is
    /// given again by a later one, and MSBuild's own switch for what to do takes its place; and a response file, which
    /// dotnet reads the arguments of on each, can hold any of them.
    /// </summary>
    /// <param name="own">What stands before any <c>--</c>.</param>
    private static IEnumerable<string> Building(List<string> own)
    {
        for (var index = 0; index < own.Count; index++)
        {
            var argument = own[index];

            if (argument == NoBuild)
            {
                if (index + 1 < own.Count && bool.TryParse(own[index + 1], out _))
                {
                    yield return $"'{NoBuild}' '{own[index + 1]}'";
                }
            }
            else if (argument.StartsWith(NoBuild + ":", StringComparison.Ordinal)
                || argument.StartsWith(NoBuild + "=", StringComparison.Ordinal)
                || argument.Replace(" ", "", StringComparison.Ordinal).Contains(NoBuildProperty, StringComparison.OrdinalIgnoreCase)
                || argument.StartsWith('@')
                || IsATargetSwitch(argument))
            {
                yield return $"'{argument}'";
            }
        }
    }

    /// <summary>Whether <paramref name="argument"/> is MSBuild's switch that says what to do, with what to: <c>-target:Build</c>, <c>/t:Build</c>.</summary>
    private static bool IsATargetSwitch(string argument)
        => argument.IndexOf(':', StringComparison.Ordinal) is var end and > 0
            && argument[0] is '-' or '/'
            && TargetSwitches.Contains(argument[..end].TrimStart('-', '/'), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether <paramref name="invocation"/> names what is tested as a file the leg's build makes: an assembly of it, its
    /// one product, or what <see cref="ModulesOption"/> is given.
    /// </summary>
    private static bool TestsAFileItsLegBuilt(ResolvedTestInvocation invocation)
    {
        var own = invocation.Args.TakeWhile(argument => argument != "--").ToList();

        return own.Where((argument, index) =>
                argument == $"{{{LegPathNames.Product}}}"
                || Assemblies.Contains(Path.GetExtension(argument), StringComparer.OrdinalIgnoreCase)
                || argument.StartsWith(ModulesOption, StringComparison.Ordinal)
                || (index > 0 && own[index - 1] == ModulesOption))
            .Any(argument => LegPathNames.BuiltNamesIn([argument, invocation.WorkingDirectory]).Count > 0);
    }
}
