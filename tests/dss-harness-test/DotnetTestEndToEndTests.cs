using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;

namespace DssHarness.Tests;

/// <summary>
/// The built CLI's <c>test</c> over a .NET project, end to end through a real <c>dotnet build</c> and a real
/// <c>dotnet test</c> by the SDK on this machine, with no package and so no network: the project's own VSTest target,
/// which <c>dotnet test</c> runs, says which build it was given.
/// </summary>
public sealed class DotnetTestEndToEndTests
{
    /// <summary>
    /// A project: its tests pass where the assembly of the configuration and directory <c>dotnet test</c> chose is there,
    /// saying which it is and whether the leg's own MSBuild property and environment reached it too, and each build of it
    /// says so. The SDK's targets are imported by hand, ahead of its own VSTest target, which then stands in the SDK's
    /// place, building first unless it is told not to, as that one does.
    /// </summary>
    private const string Project = """
        <Project>
          <Import Project="Sdk.props" Sdk="Microsoft.NET.Sdk" />
          <PropertyGroup>
            <TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework>
            <UseAppHost>false</UseAppHost>
            <NuGetAudit>false</NuGetAudit>
          </PropertyGroup>
          <ItemGroup>
            <Compile Remove="build/**" />
          </ItemGroup>
          <Import Project="Sdk.targets" Sdk="Microsoft.NET.Sdk" />
          <Target Name="SayBuilt" AfterTargets="Build">
            <Message Importance="high" Text="Building $(MSBuildProjectName)" />
          </Target>
          <Target Name="BuildFirst" Condition="'$(VSTestNoBuild)' != 'true'">
            <CallTarget Targets="Build" />
          </Target>
          <Target Name="VSTest" DependsOnTargets="BuildFirst">
            <Error Condition="!Exists('$(TargetPath)')" Text="nothing is built at $(TargetPath)" />
            <Message Importance="high" Text="Passed! Total: 1 of $(Configuration) marked '$(Marked)' in '$(Flavor)' at $(TargetPath)" />
          </Target>
        </Project>
        """;

    /// <summary>What an invocation that names no build is warned with, as its leg's line says it.</summary>
    private const string Warned = "its dotnet test does not say it runs on the build this leg made";

    /// <summary>
    /// With the args init seeds, each leg's tests run on the build that leg made - its configuration, its MSBuild
    /// properties and its environment - and build nothing, whether this run built the leg or one before it did; a leg
    /// nothing built fails. A dotnet test that names no build runs as it is written, given nothing by the leg: it builds
    /// the project's default configuration where the project puts it, and a warning says so.
    /// </summary>
    [Fact]
    public async Task EachLegsTests_RunOnTheBuildItMade_WhereTheSettingsNameIt()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a real .NET build", "dotnet");

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;

        // A real build, ordered by the times of the files it writes: on a clock that steps, it proves nothing.
        using var clock = new ClockWatch();

        var config = new HarnessConfig
        {
            BuildConfigs =
            {
                ["debug"] = new BuildConfiguration { DotnetConfiguration = "Debug" },
                ["shipped"] = new BuildConfiguration { DotnetConfiguration = "Release" },
                ["unbuilt"] = new BuildConfiguration { DotnetConfiguration = "Release" },
                ["plain"] = new BuildConfiguration { DotnetConfiguration = "Release" },
            },
            Projects =
            {
                new ProjectConfig
                {
                    Name = "main",
                    Type = "dotnet",
                    Path = "App.csproj",
                    CacheVars = { ["Marked"] = "yes" },
                    Env = { ["Flavor"] = "built" },
                    BuildOutputs = [$"bin/App/{BuildOutput.ConfigDirectoryPlaceholder}/App.dll"],
                    Test = Testing(["test", .. DotnetTest.OnTheLegsBuild("App.csproj", testingPlatform: false), "--results-directory", "{resultsDir}"]),
                },
            },
        };

        foreach (var name in config.BuildConfigs.Keys)
        {
            config.Legs[name] = new LegConfig
            {
                Os = harness.Platform.PlatformKey,
                Processor = harness.Platform.Processor,
                Project = "main",
                Config = name,
                Test = name == "plain" ? Testing(["test", "App.csproj"]) : null,
            };
        }

        await harness.InitializeHarnessAsync(temp.Path, token, config);

        temp.WriteFile("App.csproj", Project);
        temp.WriteFile("App.cs", "public static class App { public static void Main() { } }\n");

        // Ignored, as a repository ignores its builds: committed, a build's own files would be inputs it changes.
        File.AppendAllText(temp.Combine(".gitignore"), "build/\nbin/\nobj/\n");
        await harness.CommitAllAsync(temp.Path, "a project whose tests say which build they are of", token);

        string DirectoryOf(string leg) => VariantKey.For(config, config.Legs[leg], harness.Platform.PlatformKey).DirectoryUnder(temp.Path);

        async Task<(string Run, string Said)> TestedAsync(int exit, params string[] args)
        {
            var tested = await CliRunner.RunAsync(["test", .. args, "--json", "-C", temp.Path], token);

            Assert.True(tested.ExitCode == exit, tested.StandardError + tested.StandardOutput);

            using var document = JsonDocument.Parse(tested.StandardOutput);

            return (document.RootElement.GetProperty("runDirectory").GetString()!, tested.StandardError);
        }

        void Expect(string run, string leg, string configuration, string directory)
        {
            var log = File.ReadAllText(Path.Combine(run, leg, "test.log"));

            Assert.Contains(
                $"Passed! Total: 1 of {configuration} marked 'yes' in 'built' at {Path.Combine(DirectoryOf(leg), "bin", "App", directory, "App.dll")}",
                log,
                StringComparison.Ordinal);
            Assert.DoesNotContain("Building ", log, StringComparison.Ordinal);
        }

        try
        {
            foreach (var skipped in new[] { Array.Empty<string>(), ["--no-build"] })
            {
                var (run, said) = await TestedAsync(HarnessExit.Success, ["--legs", "debug,shipped", .. skipped]);

                Expect(run, "debug", "Debug", "debug");
                Expect(run, "shipped", "Release", "release");
                Assert.DoesNotContain(Warned, said, StringComparison.Ordinal);
            }

            var unbuilt = await TestedAsync(HarnessExit.CommandFailed, "--legs", "unbuilt", "--no-build");

            Assert.Contains("nothing is built at ", File.ReadAllText(Path.Combine(unbuilt.Run, "unbuilt", "test.log")), StringComparison.Ordinal);

            foreach (var stray in new[] { "bin", "obj" })
            {
                Assert.False(Directory.Exists(temp.Combine(stray)), $"dotnet test built in {stray}, beside the legs' own builds.");
            }

            var plain = await TestedAsync(HarnessExit.Success, "--legs", "plain");

            Assert.Contains(
                $"Passed! Total: 1 of Debug marked '' in '' at {temp.Combine("bin", "Debug")}",
                File.ReadAllText(Path.Combine(plain.Run, "plain", "test.log")),
                StringComparison.Ordinal);
            Assert.Contains($"plain: {Warned}", plain.Said, StringComparison.Ordinal);
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// A leg whose tests need nothing its build is given, and whose args name it all the same, is refused naming why,
    /// before anything starts.
    /// </summary>
    [Fact]
    public async Task ALegWhoseTestsAreGivenNoBuild_IsRefused_NamingWhy()
    {
        var harness = new HarnessFactory();

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects =
            {
                new ProjectConfig
                {
                    Name = "native",
                    Type = "cmake",
                    Path = ".",
                    Test = new TestConfig { All = new TestInvocation { Runner = "dotnet", Args = ["--version", "{buildArgs}"], SuccessPattern = "." } },
                },
            },
            Toolchains = { ["any"] = new ToolchainConfig { Platforms = [harness.Platform.PlatformKey], Env = { ["CC"] = "cc" } } },
            Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", Toolchain = "any" } },
        };

        await harness.InitializeHarnessAsync(temp.Path, token, config);
        await harness.CommitAllAsync(temp.Path, "a project of another kind", token);

        var tested = await CliRunner.RunAsync(["test", "--no-build", "-C", temp.Path], token);

        Assert.Equal(HarnessExit.ConfigInvalid, tested.ExitCode);
        Assert.Contains(
            "test.args names '{buildArgs}', and project 'native' is of type cmake, whose tests need nothing its build is given "
            + "but '{buildDir}', where they need that.",
            tested.StandardError,
            StringComparison.Ordinal);
    }

    /// <summary>Test settings that run dotnet with <paramref name="args"/>, its output in the language they read.</summary>
    private static TestConfig Testing(IEnumerable<string> args) => new()
    {
        All = new TestInvocation
        {
            Runner = "dotnet",
            Args = [.. args],
            Env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["DOTNET_CLI_UI_LANGUAGE"] = "en" },
            SuccessPattern = "Passed!",
            CountPattern = @"[Tt]otal:\s+(?<total>\d+)",
        },
    };
}
