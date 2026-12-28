using DssHarness.Core.Configuration;
using DssHarness.Core.Legs;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>What a leg's work is asked about before Windows' container is given it: what it starts, and nothing another leg starts.</summary>
public sealed class ContainedLegTests
{
    private static LegConfig On(string os) => new() { Os = os, Processor = "x86_64", Project = "main", Config = "debug", Toolchain = "msvc" };

    /// <summary>
    /// A .NET leg starts dotnet alone, for its build and its tests - and a step's program where its runner names one, which a
    /// set-up's is not: the tool starts that outside. A leg of another system is asked about nothing.
    /// </summary>
    [Fact]
    public void ADotnetLeg_StartsDotnetAlone_AndItsStepsPrograms()
    {
        using var temp = new TempDirectory();
        var config = Dotnet();

        Assert.Equal([new IsolatedStart("dotnet", "the leg starts 'dotnet'")], Starts(config, LegWorkload.BuildAndTest, temp.Path));
        Assert.Equal(
            [new IsolatedStart("dotnet", "the leg starts 'dotnet'"), new IsolatedStart("sh", "the leg starts 'sh'")],
            Starts(config, LegWorkload.BuildAndTest with { Programs = ["sh"] }, temp.Path));
        Assert.Empty(Starts(config, LegWorkload.BuildAndTest, temp.Path, "linux"));
    }

    /// <summary>
    /// A leg whose dotnet test runs on Microsoft.Testing.Platform, as the tree's global.json says, needs a pipe the container
    /// opens to no program, so its tests are said before anything starts, with the way that works; a build of it is not.
    /// </summary>
    [Fact]
    public void TestsOnMicrosoftTestingPlatform_AreSaidBeforeTheyStart_AndABuildOfThemIsNot()
    {
        using var temp = new TempDirectory();
        var config = Dotnet();
        File.WriteAllText(Path.Combine(temp.Path, "global.json"), """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");

        var started = new IsolatedStart("dotnet", "the leg starts 'dotnet'");

        Assert.Equal(
            [
                new IsolatedStart(null, "lets no program inside it open a named pipe that is kept to its user, and 'dotnet test' runs each test program of Microsoft.Testing.Platform through one")
                {
                    Remedy = "have the test runner start the test program itself, as 'dotnet {buildDir}/bin/<project>/{configDir}/<project>.dll', or run the agents from WSL 2, where bubblewrap isolates them",
                },
                started,
            ],
            Starts(config, LegWorkload.BuildAndTest, temp.Path));
        Assert.Equal([started], Starts(config, LegWorkload.BuildAndTest with { Test = false }, temp.Path));
    }

    /// <summary>
    /// A leg that builds with MSVC is said where it keeps a program database: under Visual Studio's environment with no other
    /// compiler named, and with Visual Studio's own generator whatever the format; not where the debug information stays in the
    /// object files, nor where the toolchain names another compiler or sets up no such environment.
    /// </summary>
    [Theory]
    [InlineData("Ninja", "vs", null, null, true)]
    [InlineData("Ninja", "vs", "cl.exe", null, true)]
    [InlineData("Ninja", "vs", null, "Embedded", false)]
    [InlineData("Ninja", "vs", "clang-cl", null, false)]
    [InlineData("Ninja", null, null, null, false)]
    [InlineData("Visual Studio 18 2026", null, null, "Embedded", true)]
    public void AnMsvcBuild_IsSaid_WhereItKeepsAProgramDatabase(string generator, string? environment, string? compiler, string? format, bool said)
    {
        using var temp = new TempDirectory();
        var toolchain = new ToolchainConfig { Generator = generator, DeveloperEnvironment = environment };

        if (compiler is not null)
        {
            toolchain.Env["CXX"] = compiler;
        }

        if (format is not null)
        {
            toolchain.CacheVars["CMAKE_MSVC_DEBUG_INFORMATION_FORMAT"] = format;
        }

        var config = new HarnessConfig { Projects = [new ProjectConfig { Name = "main", Type = "cmake", Path = "." }], Toolchains = { ["msvc"] = toolchain } };
        var unserved = Starts(config, LegWorkload.BuildAndTest with { Test = false }, temp.Path).Where(start => start.Program is null);

        Assert.Equal(
            said
                ?
                [
                    new IsolatedStart(null, "does not let MSVC's compiler reach the server that writes its program database, so each compile ends with fatal error C1902")
                    {
                        Remedy = "set CMAKE_MSVC_DEBUG_INFORMATION_FORMAT to Embedded and CMAKE_POLICY_DEFAULT_CMP0141 to NEW in the toolchain's cacheVars, with Ninja as its generator, or run the agents from WSL 2, where bubblewrap isolates them",
                    },
                ]
                : [],
            unserved);
    }

    private static IReadOnlyList<IsolatedStart> Starts(HarnessConfig config, LegWorkload workload, string tree, string os = "windows")
        => ContainedLeg.Starts(config, On(os), workload, config.Hosts.Local, new HarnessFactory().FileSystem, tree);

    private static HarnessConfig Dotnet() => new()
    {
        Projects =
        [
            new ProjectConfig
            {
                Name = "main",
                Type = "dotnet",
                Path = "App.slnx",
                Test = new TestConfig { All = new TestInvocation { Runner = "dotnet", Args = ["test", "{buildProject}", "--no-build"] } },
            },
        ],
    };
}
