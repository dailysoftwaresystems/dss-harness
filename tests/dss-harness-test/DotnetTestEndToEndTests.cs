using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;

namespace DssHarness.Tests;

/// <summary>
/// The built CLI's <c>test</c> over a .NET project, end to end through a real <c>dotnet build</c> and a real
/// <c>dotnet test</c> by the SDK on this machine, with no package and so no network: on VSTest, the project's own target
/// of that name, which <c>dotnet test</c> runs, says which build it was given; on Microsoft.Testing.Platform, the
/// application <c>dotnet test</c> starts says which it is.
/// </summary>
public sealed class DotnetTestEndToEndTests
{
    /// <summary>
    /// A project: its tests pass where the assembly of the configuration and directory <c>dotnet test</c> chose is there,
    /// saying which it is and whether the leg's own MSBuild property and environment reached it too, and each build of it
    /// says so. It stands at the tree's root, over what every leg builds. The SDK's targets are imported by hand, ahead of
    /// its own VSTest target, which then stands in the SDK's place, building first unless it is told not to, as that one
    /// does.
    /// </summary>
    private const string Project = """
        <Project>
          <Import Project="Sdk.props" Sdk="Microsoft.NET.Sdk" />
          <PropertyGroup>
            <TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework>
            <UseAppHost>false</UseAppHost>
            <NuGetAudit>false</NuGetAudit>
          </PropertyGroup>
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

    /// <summary>
    /// A project whose test application says which it is, where the variable SAID says to, and whose build the Edition
    /// property, where it is given one, puts in a directory of its own. It answers dotnet nothing, so its tests never pass.
    /// </summary>
    private const string Application = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <OutputType>Exe</OutputType>
            <TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework>
            <UseAppHost>false</UseAppHost>
            <NuGetAudit>false</NuGetAudit>
            <IsTestingPlatformApplication>true</IsTestingPlatformApplication>
            <ArtifactsPivots Condition="'$(Edition)' != ''">release_$(Edition)</ArtifactsPivots>
          </PropertyGroup>
        </Project>
        """;

    /// <summary>What an invocation nothing holds to its leg's build is warned with, as its leg's line says it.</summary>
    private const string Warned = "nothing holds its dotnet test to the build this leg made";

    /// <summary>
    /// With the args init seeds, each leg's tests run on the build that leg made - its configuration, its MSBuild
    /// properties and its environment - and build nothing, whether this run built the leg or one before it did; a leg
    /// nothing built fails. Each leg builds beside what the others built, which the project at the root takes none of.
    /// A dotnet test nothing holds to the leg's build runs as it is written, given nothing by the leg: it builds the
    /// project's default configuration where the project puts it, and a warning says so.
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

                // It builds for itself, with nothing but its own settings leaving out what the legs built.
                Test = name == "plain" ? Testing(["test", "App.csproj"], ("DefaultItemExcludes", "build/**")) : null,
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
    /// On Microsoft.Testing.Platform, dotnet test starts the application the leg's build made, whether this run built it
    /// or one before it did, and starts none where a response file it does not read moved what the build makes: what the
    /// build before left where it looks is gone, for what this one was given is not what that one was.
    /// </summary>
    [Fact]
    public async Task OnMicrosoftTestingPlatform_OnlyWhatTheLegsOwnBuildMade_IsStarted()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a real .NET build", "dotnet");

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var clock = new ClockWatch();
        var said = temp.Combine("said.txt");

        var config = new HarnessConfig
        {
            BuildConfigs = { ["shipped"] = new BuildConfiguration { DotnetConfiguration = "Release" } },
            Projects =
            {
                new ProjectConfig
                {
                    Name = "main",
                    Type = "dotnet",
                    Path = "App.csproj",

                    // Made wherever the build puts the rest, so its tests are reached either way.
                    BuildOutputs = ["obj/App/project.assets.json"],
                    Test = Testing(["test", .. DotnetTest.OnTheLegsBuild("App.csproj", testingPlatform: true)], ("SAID", said)),
                },
            },
            Legs =
            {
                ["shipped"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Project = "main", Config = "shipped" },
            },
        };

        await harness.InitializeHarnessAsync(temp.Path, token, config);

        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");
        temp.WriteFile("App.csproj", Application);
        temp.WriteFile("App.cs", """
            public static class App
            {
                public static void Main() => System.IO.File.AppendAllText(
                    System.Environment.GetEnvironmentVariable("SAID")!, typeof(App).Assembly.Location + "\n");
            }
            """);

        File.AppendAllText(temp.Combine(".gitignore"), "build/\nsaid.txt\n");
        await harness.CommitAllAsync(temp.Path, "a test application that says which it is", token);

        var made = Path.Combine(VariantKey.For(config, config.Legs["shipped"], harness.Platform.PlatformKey).DirectoryUnder(temp.Path), "bin", "App");

        async Task<string[]> StartedAsync(params string[] args)
        {
            var tested = await CliRunner.RunAsync(["test", .. args, "-C", temp.Path], token);

            Assert.True(tested.ExitCode == HarnessExit.CommandFailed, tested.StandardError + tested.StandardOutput);

            return File.Exists(said) ? await File.ReadAllLinesAsync(said, token) : [];
        }

        try
        {
            var its = Path.Combine(made, "release", "App.dll");

            Assert.Equal([its], await StartedAsync());
            Assert.Equal([its, its], await StartedAsync("--no-build"));

            temp.WriteFile(MSBuildResponseFile.FileName, "-p:Edition=pro");

            Assert.Equal([its, its], await StartedAsync());
            Assert.True(File.Exists(Path.Combine(made, "release_pro", "App.dll")), "The response file moved nothing, so this says nothing.");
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
                    Test = new TestConfig { All = new TestInvocation { Runner = "dotnet", Args = ["test", .. DotnetTest.OnTheLegsBuild(".", testingPlatform: false)], SuccessPattern = "." } },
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
            "test.args names '{buildProject}', and project 'native' is of type cmake, whose tests need nothing its build is given "
            + "but '{buildDir}', where they need that.",
            tested.StandardError,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Test settings that run dotnet with <paramref name="args"/>, its output in the language they read and
    /// <paramref name="variables"/> set.
    /// </summary>
    private static TestConfig Testing(IEnumerable<string> args, params (string Name, string Value)[] variables) => new()
    {
        All = new TestInvocation
        {
            Runner = "dotnet",
            Args = [.. args],
            Env = new Dictionary<string, string>(
                variables.Append(("DOTNET_CLI_UI_LANGUAGE", "en")).Select(variable => KeyValuePair.Create(variable.Item1, variable.Item2)),
                StringComparer.OrdinalIgnoreCase),
            SuccessPattern = "Passed!",
            CountPattern = @"[Tt]otal:\s+(?<total>\d+)",
        },
    };
}
