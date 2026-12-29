using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Testing;

namespace DssHarness.Core.Legs;

/// <summary>
/// What the work of a leg starts that Windows' process container may not serve, for the leg alone to be refused by name before
/// anything of it starts - or, under <c>preferred</c>, to run outside, saying so - and no leg for what another starts: each
/// program the configuration names (<see cref="LegPrograms"/>), which the container is asked about, and the two kinds of
/// work whose programs reach each other in a way it is known to close: MSVC with a program database, and <c>dotnet test</c>
/// on Microsoft.Testing.Platform.
/// </summary>
internal static class ContainedLeg
{
    /// <summary>The cache variable that says how MSVC keeps debug information, and its value that keeps it in each object file.</summary>
    internal const string DebugInformation = "CMAKE_MSVC_DEBUG_INFORMATION_FORMAT", Embedded = "Embedded";

    /// <summary>What the container does not do for a leg that runs <c>dotnet test</c> on Microsoft.Testing.Platform: measured, each test program ending as it opens the pipe.</summary>
    internal const string TestingPlatform =
        "lets no program inside it open a named pipe that is kept to its user, and 'dotnet test' runs each test program of Microsoft.Testing.Platform through one";

    /// <summary>What the container does not do for a leg that builds with MSVC: measured, the compiler ending with C1902 where the same build outside does not.</summary>
    internal const string Msvc =
        "does not let MSVC's compiler reach the server that writes its program database, so each compile ends with fatal error C1902";

    /// <summary>What a leg of a .NET repository whose tests run on Microsoft.Testing.Platform is told would let them run.</summary>
    internal const string TestingPlatformRemedy =
        "have the test runner start the test program itself, as 'dotnet {buildDir}/bin/<project>/{configDir}/<project>.dll', or run the agents from WSL 2, where bubblewrap isolates them";

    /// <summary>What a leg that builds with MSVC is told would let it build.</summary>
    internal const string MsvcRemedy =
        $"set {DebugInformation} to {Embedded} and CMAKE_POLICY_DEFAULT_CMP0141 to NEW in the toolchain's cacheVars, with Ninja as its generator, or run the agents from WSL 2, where bubblewrap isolates them";

    /// <summary>What <paramref name="leg"/> starts for <paramref name="workload"/>, in the order it is asked about; none on any other system than Windows.</summary>
    /// <param name="config">The configuration.</param>
    /// <param name="leg">The leg.</param>
    /// <param name="workload">What the command has the leg do.</param>
    /// <param name="host">What this machine declares for itself.</param>
    /// <param name="fileSystem">Reads the tree's <c>global.json</c>.</param>
    /// <param name="tree">The tree the leg works in.</param>
    public static IReadOnlyList<IsolatedStart> Starts(HarnessConfig config, LegConfig leg, LegWorkload workload, HostSettings host, IFileSystem fileSystem, string tree)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(leg);
        ArgumentNullException.ThrowIfNull(workload);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        if (!PlatformScope.Applies([PlatformNames.Windows], leg.Os))
        {
            return [];
        }

        workload = workload.On(leg.Os);

        var starts = new List<IsolatedStart>();
        var project = VariantKey.ProjectFor(config, leg);

        if (workload.Build && project is not null && MsvcKeepsDatabases(config, leg, project, host))
        {
            starts.Add(IsolatedStart.Unserved(Msvc, MsvcRemedy));
        }

        if (workload.Test
            && TestInvocationResolver.SettingsFor(config, leg, project) is { } settings
            && DotnetTest.IsOnTheTestingPlatform(TestInvocationResolver.InvocationFor(settings, leg.Os), fileSystem, tree))
        {
            starts.Add(IsolatedStart.Unserved(TestingPlatform, TestingPlatformRemedy));
        }

        starts.AddRange(LegPrograms.Inside(config, leg, workload, host).Select(program => new IsolatedStart(program, $"the leg starts '{program}'")));

        return starts;
    }

    /// <summary>
    /// Whether <paramref name="leg"/> builds with MSVC keeping debug information in a program database, which each compiler
    /// hands to one server - CMake's own trial of the compiler among them, whatever the
    /// build type: a CMake project whose generator is Visual Studio's, or whose toolchain sets up Visual Studio's environment
    /// and names no other compiler, with <see cref="DebugInformation"/> not <see cref="Embedded"/>. Visual Studio's
    /// generator starts MSBuild's own nodes besides, which reach each other through pipes kept to the user, so no format helps it.
    /// </summary>
    private static bool MsvcKeepsDatabases(HarnessConfig config, LegConfig leg, ProjectConfig project, HostSettings host)
    {
        var variant = VariantKey.For(config, leg, leg.Os);

        if (!variant.Buildable
            || BuildAdapters.Find(project.Type) is not CMakeAdapter
            || !config.Toolchains.TryGetValue(variant.Toolchain, out var toolchain))
        {
            return false;
        }

        if (toolchain.Generator is { } generator && generator.StartsWith("Visual Studio", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var overlay = variant.Overlay(config, project);
        var environment = PhaseEnvironment.Layered(host.Env, overlay.Env);

        var compilers = CompilerValue.Variables.Select(variable => CompilerValue.For(variable, overlay.CacheVars, environment)?.Program).ToList();

        return toolchain.DeveloperEnvironment is { Length: > 0 }
            && compilers.All(compiler => compiler is null || Path.GetFileNameWithoutExtension(compiler).Equals("cl", StringComparison.OrdinalIgnoreCase))
            && !(overlay.CacheVars.TryGetValue(DebugInformation, out var format) && format.Equals(Embedded, StringComparison.Ordinal));
    }
}
