using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;

namespace DssHarness.Tests;

/// <summary>
/// The built CLI's <c>test</c> over a .NET project, end to end through a real <c>dotnet build</c> and a real
/// <c>dotnet test</c> by the SDK on this machine, with no package and so no network: on VSTest, the project's own target
/// of that name, which <c>dotnet test</c> runs, says which build it was given, having called the SDK's own target that the
/// SDK's VSTest calls just before its task starts the tests; on Microsoft.Testing.Platform, the application
/// <c>dotnet test</c> starts says which it is.
/// </summary>
public sealed class DotnetTestEndToEndTests
{
    /// <summary>The system the legs of these tests run on: this machine's, as each leg declares it.</summary>
    private static readonly string LegsSystem = new HostPlatform().PlatformKey;

    /// <summary>
    /// A project: its tests pass where the assembly of the configuration and directory <c>dotnet test</c> chose is there,
    /// saying which it is and whether the leg's own MSBuild property and environment reached it too, and each build of it
    /// says so. Where the variable OWN names a project, its tests build that one themselves, as a test of a tool that
    /// builds can; where WITHIN names one that was restored before, they build it with the task that does so in their
    /// own MSBuild, where that project itself says; and where RUNSOWN names a test project, they run dotnet test on that
    /// one themselves, as a test of a tool that tests can. It stands at the tree's root, over what every leg builds.
    /// The SDK's targets are imported by hand, ahead of its own VSTest target, which then stands in the SDK's place,
    /// building first unless it is told not to, as that one does, and calling the SDK's own target that the SDK's VSTest
    /// calls just before its task starts the tests: no task of the SDK's can run tests here, as none runs without a test
    /// adapter, which only a package brings. Where the variable STANDSIN says to, it calls none, as a target of a
    /// project's own in the SDK's place would not.
    /// </summary>
    private const string Project = """
        <Project>
          <Import Project="Sdk.props" Sdk="Microsoft.NET.Sdk" />
          <PropertyGroup>
            <TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework>
            <UseAppHost>false</UseAppHost>
            <NuGetAudit>false</NuGetAudit>
            <IsTestProject>true</IsTestProject>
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
            <Exec Condition="'$(OWN)' != ''" Command="dotnet build &quot;$(OWN)&quot;" />
            <Exec Condition="'$(RUNSOWN)' != ''" Command="dotnet test &quot;$(RUNSOWN)&quot;" />
            <MSBuild Condition="'$(WITHIN)' != ''" Projects="$(WITHIN)" Targets="Rebuild" RemoveProperties="ArtifactsPath;Configuration" />
            <CallTarget Condition="'$(STANDSIN)' != 'true'" Targets="ShowCallOfVSTestTaskWithParameter" />
            <Message Importance="high" Text="Passed! Total: 1 of $(Configuration) marked '$(Marked)' in '$(Flavor)' at $(TargetPath)" />
          </Target>
        </Project>
        """;

    /// <summary>
    /// A test project of the tests' own, which they run with dotnet test for themselves where the variable RUNSOWN names
    /// it: its target of that name builds it first, as the leg's project does, and says that one test of its own passed,
    /// for no task of the SDK's can run tests here. It stands in a directory of its own, apart from the tree, where nothing
    /// the leg builds is, and it calls none of the SDK's targets of the tests.
    /// </summary>
    private const string OwnTests = """
        <Project>
          <Import Project="Sdk.props" Sdk="Microsoft.NET.Sdk" />
          <PropertyGroup>
            <TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework>
            <UseAppHost>false</UseAppHost>
            <NuGetAudit>false</NuGetAudit>
            <IsTestProject>true</IsTestProject>
          </PropertyGroup>
          <Import Project="Sdk.targets" Sdk="Microsoft.NET.Sdk" />
          <Target Name="BuildFirst" Condition="'$(VSTestNoBuild)' != 'true'">
            <CallTarget Targets="Build" />
          </Target>
          <Target Name="VSTest" DependsOnTargets="BuildFirst">
            <Error Condition="!Exists('$(TargetPath)')" Text="nothing is built at $(TargetPath)" />
            <Message Importance="high" Text="One test of the tests' own passed, at $(TargetPath)" />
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

    /// <summary>
    /// A test project that names its frameworks as a list, of one: dotnet test runs each by the target that version 1
    /// of Microsoft.Testing.Platform has VSTest's outer build run in place of VSTest's own, which calls the SDK's own target
    /// that marks the start of the tests, as that one does.
    /// </summary>
    private const string Outer = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFrameworks>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFrameworks>
            <UseAppHost>false</UseAppHost>
            <NuGetAudit>false</NuGetAudit>
            <IsTestingPlatformApplication>true</IsTestingPlatformApplication>
            <TestingPlatformDotnetTestSupport>true</TestingPlatformDotnetTestSupport>
          </PropertyGroup>
          <Target Name="SetInner" BeforeTargets="VSTest">
            <PropertyGroup>
              <InnerVSTestTargets>InvokeTestingPlatform</InnerVSTestTargets>
            </PropertyGroup>
          </Target>
          <Target Name="InvokeTestingPlatform">
            <Error Condition="!Exists('$(TargetPath)')" Text="nothing is built at $(TargetPath)" />
            <CallTarget Targets="_TestRunStart" />
            <Message Importance="high" Text="Passed! Total: 1 at $(TargetPath)" />
          </Target>
        </Project>
        """;

    /// <summary>What an invocation nothing holds to its leg's build is warned with, as its leg's line says it.</summary>
    private const string Warned = "nothing holds its dotnet test to the build this leg made";

    /// <summary>
    /// With the args init seeds, each leg's tests run on the build that leg made - its configuration, its MSBuild
    /// properties and its environment - and build nothing, whether this run built the leg or one before it did; a leg
    /// nothing built fails, and one whose tree says something else of which tests there are than when it was built comes
    /// out unwitnessed. Each leg builds beside what the others built, which the project at the root takes none of, in a
    /// directory whose name MSBuild would end a property in; and built again with nothing changed, it compiles nothing.
    /// A dotnet test nothing holds to the leg's build runs as it is written, given nothing by the leg: it builds the
    /// project's default configuration where the project puts it, and a warning says so.
    /// </summary>
    [Fact]
    public async Task EachLegsTests_RunOnTheBuildItMade_WhereTheSettingsNameIt()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a real .NET build", "dotnet");

        using var outer = new TempDirectory();
        using var temp = new TempDirectory(outer.Path, "a, b (50%) ");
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
                    Test = Testing(["test", .. DotnetTest.OnTheLegsBuild("App.csproj", testingPlatform: false, LegsSystem), "--results-directory", "{resultsDir}"]),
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

            var made = Path.Combine(DirectoryOf("debug"), "bin", "App", "debug", "App.dll");
            var written = File.GetLastWriteTimeUtc(made);

            await TestedAsync(HarnessExit.Success, "--legs", "debug");
            Assert.Equal(written, File.GetLastWriteTimeUtc(made));

            var added = temp.WriteFile("Added.props", "<Project />");
            var (since, why) = await TestedAsync(LegExit.Unwitnessed, "--legs", "debug", "--no-build");

            Expect(since, "debug", "Debug", "debug");
            Assert.Contains("a test added since is in no build: Added.props; build the leg", why, StringComparison.Ordinal);
            File.Delete(added);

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
    /// Tests whose args send dotnet test to another leg's build pass, and come out unwitnessed, naming what they ran; ones
    /// that would have it compile or clean their leg's own build fail before it does either, and say so. What a test
    /// builds for itself is none of it, though it starts with everything its leg's tests do, or builds in their own MSBuild.
    /// Tests that a target of their project's own runs in place of the SDK's test task pass, and come out unwitnessed,
    /// naming the project.
    /// </summary>
    [Fact]
    public async Task TestsThatDoNotRunTheirLegsOwnBuild_NeverPass_AndOnesThatBuildForThemselvesDo()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a real .NET build", "dotnet");

        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var clock = new ClockWatch();

        var config = new HarnessConfig
        {
            BuildConfigs =
            {
                ["debug"] = new BuildConfiguration { DotnetConfiguration = "Debug" },
                ["shipped"] = new BuildConfiguration { DotnetConfiguration = "Release" },
            },
            Projects =
            {
                new ProjectConfig
                {
                    Name = "main",
                    Type = "dotnet",
                    Path = "App.csproj",
                    BuildOutputs = [$"bin/App/{BuildOutput.ConfigDirectoryPlaceholder}/App.dll"],
                },
            },
        };

        void Leg(string name, string build, string[] more, params (string Name, string Value)[] variables) => config.Legs[name] = new LegConfig
        {
            Os = harness.Platform.PlatformKey,
            Processor = harness.Platform.Processor,
            Project = "main",
            Config = build,
            Test = Testing(["test", .. DotnetTest.OnTheLegsBuild("App.csproj", testingPlatform: false, LegsSystem), .. more], variables),
        };

        string Made(string leg, string directory)
            => Path.Combine(VariantKey.For(config, config.Legs[leg], harness.Platform.PlatformKey).DirectoryUnder(temp.Path), "bin", "App", directory, "App.dll");

        var own = elsewhere.WriteFile("Own.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework>
                <NuGetAudit>false</NuGetAudit>
              </PropertyGroup>
            </Project>
            """);

        Leg("debug", "debug", []);
        Leg("builds", "shipped", [], ("OWN", own));
        Leg("within", "shipped", [], ("WITHIN", own));
        Leg("rebuilds", "shipped", ["-target:Rebuild"]);
        Leg("standing", "shipped", [], ("STANDSIN", "true"));
        Leg("moved", "shipped", [$"-p:ArtifactsPath={Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Made("debug", "debug")))))}", "-p:Configuration=Debug"]);

        await harness.InitializeHarnessAsync(temp.Path, token, config);

        temp.WriteFile("App.csproj", Project);
        temp.WriteFile("App.cs", "public static class App { public static void Main() { } }\n");
        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "a project whose tests say which build they are of", token);

        async Task<(JsonElement Leg, string Log)> TestedAsync(string leg, int exit, params string[] args)
        {
            var tested = await CliRunner.RunAsync(["test", "--legs", leg, .. args, "--json", "-C", temp.Path], token);

            Assert.True(tested.ExitCode == exit, tested.StandardError + tested.StandardOutput);

            using var document = JsonDocument.Parse(tested.StandardOutput);

            return (
                Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray()).Clone(),
                await File.ReadAllTextAsync(Path.Combine(document.RootElement.GetProperty("runDirectory").GetString()!, leg, "test.log"), token));
        }

        try
        {
            Assert.Equal("passed", (await TestedAsync("debug", HarnessExit.Success)).Leg.GetProperty("verdict").GetString());
            Assert.Equal("passed", (await TestedAsync("builds", HarnessExit.Success)).Leg.GetProperty("verdict").GetString());
            Assert.True(Directory.Exists(elsewhere.Combine("bin")), "The tests built nothing of their own, so this says nothing.");

            Directory.Delete(elsewhere.Combine("bin"), recursive: true);
            Assert.Equal("passed", (await TestedAsync("within", HarnessExit.Success)).Leg.GetProperty("verdict").GetString());
            Assert.True(Directory.Exists(elsewhere.Combine("bin")), "The tests built nothing in their own MSBuild, so this says nothing.");

            var (moved, ran) = await TestedAsync("moved", LegExit.Unwitnessed);

            Assert.Contains($"Passed! Total: 1 of Debug marked '' in '' at {Made("debug", "debug")}", ran, StringComparison.Ordinal);
            Assert.Equal("unwitnessed", moved.GetProperty("verdict").GetString());
            Assert.StartsWith(
                $"its tests passed, and prove nothing of this leg: dotnet test ran {Made("debug", "debug")}, which the leg's build did not make",
                moved.GetProperty("detail").GetString(),
                StringComparison.Ordinal);

            var (standing, stood) = await TestedAsync("standing", LegExit.Unwitnessed);

            Assert.Contains($"Passed! Total: 1 of Release marked '' in '' at {Made("standing", "release")}", stood, StringComparison.Ordinal);
            Assert.Equal(
                $"its tests passed, and prove nothing of this leg: dotnet test ran a target of {temp.Combine("App.csproj")} that is no "
                + "test task of the SDK's or of Microsoft.Testing.Platform's: a project or a file it imports defines VSTest or "
                + "InvokeTestingPlatform, or names another in InnerVSTestTargets, so nothing says which tests it ran; remove it there",
                standing.GetProperty("detail").GetString());

            var made = Made("rebuilds", "release");

            // As the leg's build left it, which anything that cleaned or compiled it again would not leave.
            File.SetLastWriteTimeUtc(made, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));

            var (rebuilt, why) = await TestedAsync("rebuilds", HarnessExit.CommandFailed, "--no-build");

            Assert.Equal("failed", rebuilt.GetProperty("verdict").GetString());
            Assert.Contains("dssharness: dotnet test would build or clean App in its leg's own build", why, StringComparison.Ordinal);
            Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), File.GetLastWriteTimeUtc(made));
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// A leg whose tests stand in for the SDK's test task and run dotnet test on a test project of their own comes out as
    /// one whose tests only stand in does: unwitnessed, naming the project of the leg's alone, though the tests' own run
    /// built its project and passed. What the tests run for themselves is none of the leg's, though it starts with every
    /// variable its tests do, for the property that turns the targets on is given on the command line of the leg's own
    /// builds and never as a variable: so the tests' own run writes nothing into the leg's tested directory. Were it a
    /// variable, that run would enter the leg's tests as a project of its own, and the leg's reason would name it beside
    /// the leg's project.
    /// </summary>
    [Fact]
    public async Task ATestsOwnDotnetTest_SaysNothingOfTheLeg_ThoughItStartsWithEverythingItsTestsDo()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a real .NET build", "dotnet");

        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var clock = new ClockWatch();

        // A test project of the tests' own, apart from the tree, where nothing the leg builds is.
        var own = elsewhere.WriteFile(Path.Combine("own", "OwnTests.csproj"), OwnTests);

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
                    BuildOutputs = [$"bin/App/{BuildOutput.ConfigDirectoryPlaceholder}/App.dll"],
                },
            },
        };

        // As the tests of a leg whose tests only stand in do, and besides that they run dotnet test on the project of their own.
        config.Legs["itsown"] = new LegConfig
        {
            Os = harness.Platform.PlatformKey,
            Processor = harness.Platform.Processor,
            Project = "main",
            Config = "shipped",
            Test = Testing(
                ["test", .. DotnetTest.OnTheLegsBuild("App.csproj", testingPlatform: false, LegsSystem)],
                ("STANDSIN", "true"),
                ("RUNSOWN", own)),
        };

        await harness.InitializeHarnessAsync(temp.Path, token, config);

        temp.WriteFile("App.csproj", Project);
        temp.WriteFile("App.cs", "public static class App { public static void Main() { } }\n");
        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "a project whose tests stand in and run tests of their own", token);

        var tested = await CliRunner.RunAsync(["test", "--legs", "itsown", "--json", "-C", temp.Path], token);

        try
        {
            Assert.True(tested.ExitCode == LegExit.Unwitnessed, tested.StandardError + tested.StandardOutput);

            using var document = JsonDocument.Parse(tested.StandardOutput);
            var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray()).Clone();
            var ran = await File.ReadAllTextAsync(
                Path.Combine(document.RootElement.GetProperty("runDirectory").GetString()!, "itsown", "test.log"), token);

            var made = Path.Combine(
                VariantKey.For(config, config.Legs["itsown"], harness.Platform.PlatformKey).DirectoryUnder(temp.Path), "bin", "App", "release", "App.dll");

            Assert.Contains($"Passed! Total: 1 of Release marked '' in '' at {made}", ran, StringComparison.Ordinal);
            Assert.True(Directory.Exists(elsewhere.Combine("own", "bin")), "The tests ran no dotnet test of their own, so this says nothing.");
            Assert.Equal("unwitnessed", leg.GetProperty("verdict").GetString());
            Assert.Equal(
                $"its tests passed, and prove nothing of this leg: dotnet test ran a target of {temp.Combine("App.csproj")} that is no "
                + "test task of the SDK's or of Microsoft.Testing.Platform's: a project or a file it imports defines VSTest or "
                + "InvokeTestingPlatform, or names another in InnerVSTestTargets, so nothing says which tests it ran; remove it there",
                leg.GetProperty("detail").GetString());
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// A solution that declares no buildOutputs is held to the assembly the SDK itself says each of its projects' builds put in
    /// place, asked of no project again: one with a list of frameworks, one whose assembly has another name than its file, on a
    /// debug and a release leg alike; and one that puts none in place, whose path the SDK names all the same, is not missed.
    /// </summary>
    [Fact]
    public async Task ASolutionThatDeclaresNoOutputs_IsHeldToWhatTheSdkSaysItsBuildMade()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a real .NET build", "dotnet");

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var clock = new ClockWatch();
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration { DotnetConfiguration = "Debug" }, ["shipped"] = new BuildConfiguration { DotnetConfiguration = "Release" } },
            Projects = { new ProjectConfig { Name = "main", Type = "dotnet", Path = "App.slnx" } },
        };

        foreach (var name in new[] { "debug", "shipped" })
        {
            config.Legs[name] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = name };
        }

        await harness.InitializeHarnessAsync(temp.Path, token, config);
        temp.WriteFile("App.slnx", "<Solution><Project Path=\"src/A/A.csproj\" /><Project Path=\"src/Each/Each.csproj\" /><Project Path=\"src/None/None.csproj\" /></Solution>\n");

        foreach (var (name, project) in new[]
        {
            ("A", Project.Replace("<UseAppHost>", "<AssemblyName>Other.Name</AssemblyName><UseAppHost>", StringComparison.Ordinal)),
            ("Each", Outer),
            ("None", Project.Replace("<UseAppHost>", "<CopyBuildOutputToOutputDirectory>false</CopyBuildOutputToOutputDirectory><UseAppHost>", StringComparison.Ordinal)),
        })
        {
            temp.WriteFile(Path.Combine("src", name, $"{name}.csproj"), project);
            temp.WriteFile(Path.Combine("src", name, $"{name}.cs"), $"public static class {name} {{ }}\n");
        }

        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "a solution that declares nothing", token);

        try
        {
            var built = await CliRunner.RunAsync(["build", "--json", "-C", temp.Path], token);

            Assert.True(built.ExitCode == HarnessExit.Success, built.StandardError + built.StandardOutput);

            using var document = JsonDocument.Parse(built.StandardOutput);
            Assert.All(
                document.RootElement.GetProperty("legs").EnumerateArray().ToList(),
                leg => Assert.Contains("witnessed by 2 file(s) MSBuild names for what it builds", leg.GetProperty("detail").GetString(), StringComparison.Ordinal));
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// A solution's tests are held to every test project it builds, of either kind VSTest runs, and pass where they ran
    /// each, whichever target runs them, though one of them uses another that the solution does not hold, which none is
    /// asked to test; ones that leave one out are unwitnessed, naming what they did not run. A file that
    /// CustomAfterDirectoryBuildTargets names already is imported all the same, as the solution is built and as its tests
    /// run, and so is one that CustomAfterMicrosoftCommonTargets names. A project that puts what it makes outside its leg's
    /// directory leaves its tests unwitnessed, and its build says so.
    /// </summary>
    [Fact]
    public async Task ASolutionsTests_AreHeldToEachTestProjectItsBuildMade_InItsOwnDirectory()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a real .NET build", "dotnet");

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var clock = new ClockWatch();

        ProjectConfig Of(string name, string built, params string[] outputs) => new()
        {
            Name = name,
            Type = "dotnet",
            Path = built,
            Env = { [MSBuildWitness.Imports] = temp.Combine("mine.targets"), [MSBuildWitness.CommonImports] = temp.Combine("mine.common.targets") },
            BuildOutputs = [.. outputs.Select(output => (BuildOutput)output)],
        };

        var config = new HarnessConfig
        {
            BuildConfigs = { ["shipped"] = new BuildConfiguration { DotnetConfiguration = "Release" } },
            Projects =
            {
                Of("main", "App.slnx", "bin/A/release/A.dll", "bin/B/release/B.dll", "bin/Lib/release/Lib.dll"),
                Of("away", "Away/Away.csproj", "obj/Away/project.assets.json"),
            },
        };

        void Leg(string name, string project, params string[] more) => config.Legs[name] = new LegConfig
        {
            Os = harness.Platform.PlatformKey,
            Processor = harness.Platform.Processor,
            Project = project,
            Config = "shipped",
            Test = Testing(["test", .. DotnetTest.OnTheLegsBuild(config.Projects.Single(of => of.Name == project).Path, testingPlatform: false, LegsSystem), .. more]),
        };

        Leg("all", "main");
        Leg("some", "main", "-p:LeftOut=B");
        Leg("away", "away");

        await harness.InitializeHarnessAsync(temp.Path, token, config);

        temp.WriteFile("mine.targets", """
            <Project>
              <Target Name="SayMine" BeforeTargets="Build;VSTest">
                <Message Importance="high" Text="mine reaches $(MSBuildProjectName)" />
              </Target>
            </Project>
            """);
        temp.WriteFile("mine.common.targets", """
            <Project>
              <Target Name="SayMineToo" BeforeTargets="Build;VSTest">
                <Message Importance="high" Text="mine too reaches $(MSBuildProjectName)" />
              </Target>
            </Project>
            """);
        temp.WriteFile("App.slnx", """
            <Solution>
              <Project Path="A/A.csproj" />
              <Project Path="B/B.csproj" />
              <Project Path="Each/Each.csproj" />
              <Project Path="Lib/Lib.csproj" />
            </Solution>
            """);

        // B is a test project only as an application of Microsoft.Testing.Platform that VSTest's target runs.
        foreach (var (name, project) in new[]
        {
            ("A", Project.Replace("<Import Project=\"Sdk.targets\"", "<ItemGroup><ProjectReference Include=\"../Used/Used.csproj\" /></ItemGroup><Import Project=\"Sdk.targets\"", StringComparison.Ordinal)),
            ("Used", Project),
            ("B", Project.Replace(
                "<IsTestProject>true</IsTestProject>",
                "<IsTestingPlatformApplication Condition=\"'$(LeftOut)' != 'B'\">true</IsTestingPlatformApplication>"
                + "<TestingPlatformDotnetTestSupport>true</TestingPlatformDotnetTestSupport>",
                StringComparison.Ordinal)),
            ("Each", Outer),
            ("Lib", Project.Replace("<IsTestProject>true</IsTestProject>", "<IsTestProject>false</IsTestProject>", StringComparison.Ordinal)),
            ("Away", Project.Replace("<IsTestProject>", "<OutputPath>../out/</OutputPath><IsTestProject>", StringComparison.Ordinal)),
        })
        {
            temp.WriteFile(Path.Combine(name, $"{name}.csproj"), project);
            temp.WriteFile(Path.Combine(name, $"{name}.cs"), $"public static class {name} {{ }}\n");
        }

        File.AppendAllText(temp.Combine(".gitignore"), "build/\nout/\n");
        await harness.CommitAllAsync(temp.Path, "a solution of two test projects, and one beside it", token);

        var bin = Path.Combine(VariantKey.For(config, config.Legs["all"], harness.Platform.PlatformKey).DirectoryUnder(temp.Path), "bin");

        async Task<(string? Detail, string Build, string Test, string Said)> TestedAsync(string leg, int exit)
        {
            var tested = await CliRunner.RunAsync(["test", "--legs", leg, "--json", "-C", temp.Path], token);

            Assert.True(tested.ExitCode == exit, tested.StandardError + tested.StandardOutput);

            using var document = JsonDocument.Parse(tested.StandardOutput);
            var run = document.RootElement.GetProperty("runDirectory").GetString()!;

            return (
                Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("detail").GetString(),
                await File.ReadAllTextAsync(Path.Combine(run, leg, "build.log"), token),
                await File.ReadAllTextAsync(Path.Combine(run, leg, "test.log"), token),
                tested.StandardError);
        }

        try
        {
            var all = await TestedAsync("all", HarnessExit.Success);

            Assert.All(new[] { "A", "B" }, name => Assert.Contains($"at {Path.Combine(bin, name, "release", name + ".dll")}", all.Test, StringComparison.Ordinal));
            Assert.Contains($"at {Path.Combine(bin, "Each", "release_net")}", all.Test, StringComparison.Ordinal);
            Assert.All(
                new[] { "mine reaches", "mine too reaches" },
                mine =>
                {
                    Assert.All(new[] { "A", "B", "Lib", "Used" }, name => Assert.Contains($"{mine} {name}", all.Build, StringComparison.Ordinal));
                    Assert.Contains($"{mine} A", all.Test, StringComparison.Ordinal);
                });
            Assert.DoesNotContain("outside the leg's build directory", all.Said, StringComparison.Ordinal);

            Assert.StartsWith(
                $"its tests passed, and prove nothing of this leg: dotnet test ran nothing of {Path.Combine(bin, "B", "release", "B.dll")}, which the leg's build made",
                (await TestedAsync("some", LegExit.Unwitnessed)).Detail,
                StringComparison.Ordinal);

            var away = await TestedAsync("away", LegExit.Unwitnessed);
            var outside = $"its build makes {temp.Combine("out")}";

            Assert.StartsWith($"its tests passed, and prove nothing of this leg: {outside}", away.Detail, StringComparison.Ordinal);
            Assert.Contains($"away: {outside}", away.Said, StringComparison.Ordinal);
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// On Microsoft.Testing.Platform, dotnet test starts the application the leg's build made, whether this run built it
    /// or one before it did, and starts none where a response file it does not read moved what the build makes: what the
    /// build before left where it looks is gone, for what this one was given is not what that one was. Where an option has
    /// it start something else, its leg says what. Its build's record says its entry point is its project's own: no package
    /// of the platform's is there to generate one, whatever the project says it is - and the run's record, written as the
    /// tests started, says of it what the build said.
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
                    Test = Testing(["test", .. DotnetTest.OnTheLegsBuild("App.csproj", testingPlatform: true, LegsSystem)], ("SAID", said)),
                },
            },
        };

        // What an option says to start in place of what was built, which MSBuild says before dotnet test starts it.
        var other = temp.Combine("other", "App");

        foreach (var (name, more) in new[] { ("shipped", Array.Empty<string>()), ("elsewhere", new[] { $"-p:RunCommand={other}" }) })
        {
            config.Legs[name] = new LegConfig
            {
                Os = harness.Platform.PlatformKey,
                Processor = harness.Platform.Processor,
                Project = "main",
                Config = "shipped",
                Test = more.Length == 0 ? null : Testing(["test", .. DotnetTest.OnTheLegsBuild("App.csproj", testingPlatform: true, LegsSystem), .. more], ("SAID", said)),
            };
        }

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

        var built = VariantKey.For(config, config.Legs["shipped"], harness.Platform.PlatformKey).DirectoryUnder(temp.Path);
        var made = Path.Combine(built, "bin", "App");

        async Task<string[]> StartedAsync(string leg = "shipped", string? instead = null, params string[] args)
        {
            var tested = await CliRunner.RunAsync(["test", "--legs", leg, .. args, "-C", temp.Path], token);

            Assert.True(tested.ExitCode == HarnessExit.CommandFailed, tested.StandardError + tested.StandardOutput);

            // Why the leg failed is on the line a run of one leg ends on, which a failure says on standard error.
            Assert.True(
                instead is not null == tested.StandardError.Contains($"; and dotnet test started {instead}", StringComparison.Ordinal),
                tested.StandardError + tested.StandardOutput);
            Assert.DoesNotContain("0 test(s) reported red", tested.StandardOutput, StringComparison.Ordinal);

            return File.Exists(said) ? await File.ReadAllLinesAsync(said, token) : [];
        }

        try
        {
            var its = Path.Combine(made, "release", "App.dll");

            Assert.Equal([its], await StartedAsync());

            // Read as a run reads it: what the build said, as a process of the tests is readied - here one of a phase of its
            // own, which leaves the run's record as it is - and the run's record saying the same of the application.
            var witness = new MSBuildWitness(harness.FileSystem, temp.Path, built, temp.Combine("App.csproj"));

            witness.BeginTests("read");
            Assert.Equal(
                [(its, true, (string?)null)],
                witness.Applications(TestService.DefaultPhaseName)!.Select(application => (application.Key, application.Value is { Extensions: null }, application.Value?.Differs)));
            Assert.Equal([its, its], await StartedAsync(args: "--no-build"));
            Assert.Equal([its, its], await StartedAsync("elsewhere", other, "--no-build"));

            temp.WriteFile(MSBuildResponseFiles.AboveName, "-p:Edition=pro");

            Assert.Equal([its, its], await StartedAsync());
            Assert.True(File.Exists(Path.Combine(made, "release_pro", "App.dll")), "The response file moved nothing, so this says nothing.");
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// What a leg is told where the Windows isolation does not serve its dotnet test is a command this tool reads and starts:
    /// the advice's own words, in a configuration's test invocation, start the test program the leg's build made, whose
    /// directory is the build's own for the configuration - release for one named shipped.
    /// </summary>
    [Fact]
    public async Task TheTestProgramItself_AsTheIsolationsAdviceWritesIt_IsStarted()
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a real .NET build", "dotnet");

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var clock = new ClockWatch();
        var advised = System.Text.RegularExpressions.Regex.Match(Core.Legs.ContainedLeg.TestingPlatformRemedy, "'dotnet ([^']+)'").Groups[1].Value;

        Assert.Equal("{buildDir}/bin/<project>/{configDir}/<project>.dll", advised);

        var config = new HarnessConfig
        {
            BuildConfigs = { ["shipped"] = new BuildConfiguration { DotnetConfiguration = "Release" } },
            Projects = { new ProjectConfig { Name = "main", Type = "dotnet", Path = "App.csproj", Test = Testing([advised.Replace("<project>", "App", StringComparison.Ordinal), "{configDir}"]) } },
            Legs = { ["shipped"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "shipped" } },
        };

        await harness.InitializeHarnessAsync(temp.Path, token, config);
        temp.WriteFile("App.csproj", Application);
        temp.WriteFile("App.cs", """
            public static class App
            {
                public static void Main(string[] args) => System.Console.WriteLine($"Passed! total: 1 as {args[0]} at {typeof(App).Assembly.Location}");
            }
            """);
        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "a test program started by its path", token);

        try
        {
            var tested = await CliRunner.RunAsync(["test", "-v", "-C", temp.Path], token);
            var made = Path.Combine(VariantKey.For(config, config.Legs["shipped"], harness.Platform.PlatformKey).DirectoryUnder(temp.Path), "bin", "App", "release", "App.dll");
            var log = Assert.Single(Directory.GetFiles(temp.Path, "test.log", SearchOption.AllDirectories));

            Assert.True(tested.ExitCode == HarnessExit.Success, tested.StandardError + tested.StandardOutput);
            Assert.Contains($"Passed! total: 1 as release at {made}", await File.ReadAllTextAsync(log, token), StringComparison.Ordinal);
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }

    /// <summary>
    /// Tests that a property can leave some of out are unwitnessed, or fail as they would, and each such property is named,
    /// and never what it says: one that a file the project imports sets, before the SDK's own targets or as a target runs,
    /// where it is one that the platform it runs on is given, whatever it holds. One that the leg's args give outranks that
    /// file and is theirs, as a part of what the tests are started with too, but for what a target adds to that. On VSTest,
    /// a run settings file a project names - in its own file, in one at the tree's root it imports, or below the NuGet
    /// package root, each shown by its path, and nowhere else, where it is read nowhere and said so, as every value given
    /// at run time is said by a digest alone and never shows in a record - is named by each element of it that leaves
    /// tests out, and leaves nothing out where none does, a console program or a task of another path is named, as is a listing of the tests in place of a
    /// run, and what a response file gives that MSBuild reads by itself is named too, unless the args give it; the run
    /// settings file the args give is theirs. The run settings VSTest is given on its command line are named by each that
    /// leaves tests out, test targets by those the SDK imported, which a value set after that changes nothing of, and a
    /// listing only where it lists. On Microsoft.Testing.Platform, what a test application is started with is named by each
    /// option of it that can leave tests out, and leaves nothing out where none does, with what a response file and a
    /// configuration file it names hold, and each response file one names in turn, read once however many name it, but for
    /// one that names itself, a cycle, which is never read - a name that holds a quote, <c>$(</c>, <c>@(</c>, <c>%</c> or
    /// <c>;</c> read as it is, and two names that differ only in case, where the file system tells them apart, each read as
    /// itself; a variable the project gives its tests, or the leg's
    /// environment does, is named where it can leave tests out or pass tests that failed, and the configuration file beside
    /// the test application by what it holds, unless what the application is started with names another. A response file
    /// MSBuild reads by itself is named with the property it gives, and one among the args excuses nothing by itself.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TestsThatAPropertyCanLeaveOut_ProveNothing_NamingIt(bool testingPlatform)
    {
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a real .NET build", "dotnet");

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var clock = new ClockWatch();

        var config = new HarnessConfig
        {
            BuildConfigs = { ["shipped"] = new BuildConfiguration { DotnetConfiguration = "Release" } },
            Projects = { new ProjectConfig { Name = "main", Type = "dotnet", Path = "App.csproj", BuildOutputs = ["bin/App/release/App.dll"] } },
        };

        // A package root of the leg's own, and a place in neither it nor the tree.
        using var packages = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var outside = elsewhere.WriteFile("outside.runsettings", "<RunSettings><NUnit><Where>cat == s3cret</Where></NUnit></RunSettings>\n");

        packages.WriteFile("pkg/1.0.0/build/pkg.runsettings", "<RunSettings><NUnit><Where>cat == s3cret</Where></NUnit></RunSettings>\n");

        string[] giving = testingPlatform
            ? ["-p:StartArguments=--filter one", "-p:TestingPlatformCommandLineArguments=--filter two"]
            : ["--filter", "Name=two", "--", "RunConfiguration.MaxCpuCount=2"];

        // Where the file system tells apart two names that differ only in case.
        var cased = harness.Platform.PathComparison == StringComparison.Ordinal;

        var legs = new List<(string Name, string Chooses, string[] More, (string Name, string Value)[] Variables)>
        {
            ("set", "set", [], []),
            ("plain", "plain", [], []),
            ("given", "set", giving, []),
            ("theirs", "plain", giving, []),
            // A response file among the args, which by itself excuses nothing.
            ("typed", "plain", ["@cli.rsp"], []),
            // Exit codes no run of these exits with, so the variable alone tells the leg apart.
            ("ignoring", "plain", giving, [("TESTINGPLATFORM_EXITCODE_IGNORE", "98;99")]),
        };

        // The run settings file dotnet test is given is VSTest's alone, as is one the project names - in its own file, in a
        // file it imports at the tree's root, below the NuGet package root (the leg's own, which nothing of the user's is),
        // or anywhere else, which is read nowhere; a response file that names itself is read by the platform alone.
        if (!testingPlatform)
        {
            legs.Add(("settled", "set", ["--settings", "given.runsettings", .. giving], []));
            legs.Add(("csproj", "csproj", [], []));
            legs.Add(("props", "props", [], []));
            legs.Add(("nuget", "nuget", [], [("NuGetPackageRoot", packages.Path + Path.DirectorySeparatorChar)]));
            legs.Add(("outside", "outside", [], [("OUTSIDE", outside)]));
        }
        else
        {
            legs.Add(("cycle", "cycle", [], []));

            if (cased)
            {
                legs.Add(("case", "case", [], []));
            }
        }

        foreach (var (name, chooses, more, variables) in legs)
        {
            config.Legs[name] = new LegConfig
            {
                Os = harness.Platform.PlatformKey,
                Processor = harness.Platform.Processor,
                Project = "main",
                Config = "shipped",
                Test = Testing(["test", .. DotnetTest.OnTheLegsBuild("App.csproj", testingPlatform, LegsSystem), .. more], [("CHOOSES", chooses), .. variables]),
            };
        }

        await harness.InitializeHarnessAsync(temp.Path, token, config);

        if (testingPlatform)
        {
            temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");
        }

        temp.WriteFile(
            "App.csproj",
            testingPlatform
                ? Application
                : Project.Replace(
                    "<IsTestProject>true</IsTestProject>",
                    "<IsTestProject>true</IsTestProject>\n    <RunSettingsFilePath Condition=\"'$(CHOOSES)' == 'csproj'\">settings/csproj.runsettings</RunSettingsFilePath>",
                    StringComparison.Ordinal));
        temp.WriteFile("settings/csproj.runsettings", "<RunSettings><RunConfiguration><TestCaseFilter>Name=s3cret</TestCaseFilter></RunConfiguration></RunSettings>\n");
        temp.WriteFile("props.runsettings", "<RunSettings><NUnit><Where>cat == s3cret</Where></NUnit></RunSettings>\n");
        temp.WriteFile("App.cs", "public static class App { public static void Main() { } }\n");
        temp.WriteFile("chosen.runsettings", "<RunSettings><NUnit><Where>cat == s3cret</Where></NUnit><RunConfiguration><MaxCpuCount>1</MaxCpuCount></RunConfiguration></RunSettings>\n");
        temp.WriteFile("plain.runsettings", "<RunSettings><RunConfiguration><MaxCpuCount>1</MaxCpuCount><ResultsDirectory>s3cret</ResultsDirectory></RunConfiguration></RunSettings>\n");
        temp.WriteFile("given.runsettings", "<RunSettings><RunConfiguration><TestCaseFilter>Name=s3cret</TestCaseFilter></RunConfiguration></RunSettings>\n");

        // Read from where dotnet test starts the application: the tree's root, where the leg runs it. Each value given at
        // run time is named s3cret, so that it would show in a record: the targets file says each by a digest alone. A file
        // of the tree is the repository's content, shown by its path from the tree's root, and named otherwise. The
        // response file names two in turn that each name a third, read once however many name it, which names a fourth by
        // a name that holds a quote, $(, @(, %, ; and an escape of MSBuild's, each the name's own, after a comment that
        // holds them too; and one names itself, a cycle, which the platform refuses and the project that reads them never
        // calls itself for.
        temp.WriteFile("named.rsp", "--no-progress\n@named-a.rsp\n@named-b.rsp\n");
        temp.WriteFile("named-a.rsp", "--timeout 1h\n@named-c.rsp\n");
        temp.WriteFile("named-b.rsp", "@named-c.rsp\n");
        temp.WriteFile("named-c.rsp", "# it's $(Odd) @(Odd) 50% a;b %3B @named-a.rsp\n@odd'$(x)@(y)%41;%3B.rsp\n");
        temp.WriteFile("odd'$(x)@(y)%41;%3B.rsp", "# nothing\n");
        temp.WriteFile("self.rsp", "@self.rsp\n");

        // Two response files, and two each names in turn, that differ only in case, where the file system tells them
        // apart: each read as itself, so what the second gives is named, and never said as the first.
        if (cased)
        {
            temp.WriteFile("Top.rsp", "@Inner.rsp\n");
            temp.WriteFile("top.rsp", "@inner.rsp\n");
            temp.WriteFile("Inner.rsp", "# nothing\n");
            temp.WriteFile("inner.rsp", "--filter-class s3cret\n");
        }

        temp.WriteFile("named.testconfig.json", """{ "commandLineOptions": { "no-progress": true } }""");

        // Read by dotnet itself from where it starts, for the leg whose args name it.
        temp.WriteFile("cli.rsp", "--no-restore\n");

        // Test targets of a project's own, set before the SDK imports them, which import the SDK's.
        temp.WriteFile("wrapped.targets", """<Project><Import Project="$(MSBuildExtensionsPath)/Microsoft.TestPlatform.targets" /></Project>""");
        temp.WriteFile("Directory.Build.props", """
            <Project>
              <PropertyGroup Condition="'$(CHOOSES)' == 'set'">
                <VSTestTargets>$(MSBuildThisFileDirectory)wrapped.targets</VSTestTargets>
              </PropertyGroup>
              <PropertyGroup Condition="'$(CHOOSES)' == 'props'">
                <RunSettingsFilePath>$(MSBuildThisFileDirectory)props.runsettings</RunSettingsFilePath>
              </PropertyGroup>
            </Project>
            """);
        temp.WriteFile("Directory.Build.targets", """
            <Project>
              <PropertyGroup Condition="'$(CHOOSES)' == 'set'">
                <StartArguments>--one s3cret</StartArguments>
                <TestingPlatformCommandLineArguments>--filter s3cret</TestingPlatformCommandLineArguments>
                <VSTestTestCaseFilter>Name=s3cret</VSTestTestCaseFilter>
                <VSTestCLIRunSettings>RunConfiguration.TestCaseFilter=Name=s3cret</VSTestCLIRunSettings>
                <RunSettingsFilePath>$(MSBuildThisFileDirectory)chosen.runsettings</RunSettingsFilePath>
                <VSTestConsolePath>$(MSBuildThisFileDirectory)other/vstest.console.dll</VSTestConsolePath>
                <VSTestTaskAssemblyFile>$(MSBuildThisFileDirectory)other/Tasks.dll</VSTestTaskAssemblyFile>
                <VSTestListTests>true</VSTestListTests>
              </PropertyGroup>
              <ItemGroup Condition="'$(CHOOSES)' == 'set'">
                <RuntimeEnvironmentVariable Include="xUnit__explicit" Value="only" />
              </ItemGroup>
              <PropertyGroup Condition="'$(CHOOSES)' == 'plain'">
                <TestingPlatformCommandLineArguments>--results-directory s3cret --report-trx --Report-Trx-Filename:s3cret.trx @named.rsp --config-file named.testconfig.json</TestingPlatformCommandLineArguments>
                <VSTestCLIRunSettings>RunConfiguration.MaxCpuCount=1</VSTestCLIRunSettings>
                <RunSettingsFilePath>plain.runsettings</RunSettingsFilePath>
                <VSTestTargets>$(MSBuildThisFileDirectory)nothing.targets</VSTestTargets>
                <VSTestListTests>false</VSTestListTests>
              </PropertyGroup>
              <PropertyGroup Condition="'$(CHOOSES)' == 'nuget'">
                <RunSettingsFilePath>$(NuGetPackageRoot)pkg/1.0.0/build/pkg.runsettings</RunSettingsFilePath>
              </PropertyGroup>
              <PropertyGroup Condition="'$(CHOOSES)' == 'outside'">
                <RunSettingsFilePath>$(OUTSIDE)</RunSettingsFilePath>
              </PropertyGroup>
              <PropertyGroup Condition="'$(CHOOSES)' == 'cycle'">
                <TestingPlatformCommandLineArguments>@self.rsp</TestingPlatformCommandLineArguments>
              </PropertyGroup>
              <PropertyGroup Condition="'$(CHOOSES)' == 'case'">
                <TestingPlatformCommandLineArguments>@Top.rsp @top.rsp</TestingPlatformCommandLineArguments>
              </PropertyGroup>
              <Target Name="AddArguments" BeforeTargets="ComputeRunArguments">
                <PropertyGroup>
                  <RunArguments Condition="'$(CHOOSES)' == 'set'">$(RunArguments) --filter-class s3cret</RunArguments>
                  <RunArguments Condition="'$(CHOOSES)' == 'plain'">$(RunArguments) $(TestingPlatformCommandLineArguments)</RunArguments>
                </PropertyGroup>
              </Target>
            </Project>
            """);

        File.AppendAllText(temp.Combine(".gitignore"), "build/\n");
        await harness.CommitAllAsync(temp.Path, "tests that a property can leave out", token);

        // Why the leg's tests prove nothing: after its verdict on a run that passed, and after why it failed on one that did not.
        async Task ExpectAsync(string leg, string? why, params string[] args)
        {
            const string Passed = "its tests passed, and prove nothing of this leg: ";
            const string Failed = "; and ";

            var tested = await CliRunner.RunAsync(["test", "--legs", leg, .. args, "--json", "-C", temp.Path], token);

            Assert.True(
                tested.ExitCode == (testingPlatform ? HarnessExit.CommandFailed : why is null ? HarnessExit.Success : LegExit.Unwitnessed),
                tested.StandardError + tested.StandardOutput);

            using var document = JsonDocument.Parse(tested.StandardOutput);

            var detail = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("detail").GetString() ?? string.Empty;
            var at = testingPlatform ? detail.IndexOf(Failed, StringComparison.Ordinal) : detail.StartsWith(Passed, StringComparison.Ordinal) ? 0 : -1;

            var got = at < 0 ? null : detail[(at + (testingPlatform ? Failed.Length : Passed.Length))..];

            // Whole, as xunit cuts a long text in what Assert.Equal says.
            Assert.True(string.Equals(why, got, StringComparison.Ordinal), $"expected: {why}\nactual: {got}\nthe whole detail: {detail}");
        }

        static string Leaving(string named)
            => $"dotnet test gives its tests the value of {named}, which can leave tests out or pass tests that failed, and the "
                + "leg's args do not say it: a project, a file it imports or that stands beside the tests, a variable or a response "
                + "file does; remove it there, and say it with the leg's args";

        try
        {
            await ExpectAsync(
                "set",
                Leaving(
                    testingPlatform
                        ? "RunArguments (--filter-class), StartArguments (--one), TestingPlatformCommandLineArguments (--filter), xUnit__explicit"
                        : "RunSettingsFilePath (NUnit/Where), VSTestCLIRunSettings (RunConfiguration/TestCaseFilter), VSTestConsolePath, VSTestListTests, VSTestTargets, VSTestTaskAssemblyFile, VSTestTestCaseFilter"));
            await ExpectAsync("plain", null, "--no-build");
            await ExpectAsync(
                "given",
                Leaving(testingPlatform ? "RunArguments (--filter-class), xUnit__explicit" : "RunSettingsFilePath (NUnit/Where), VSTestConsolePath, VSTestListTests, VSTestTargets, VSTestTaskAssemblyFile"),
                "--no-build");
            await ExpectAsync("theirs", null, "--no-build");
            await ExpectAsync("ignoring", testingPlatform ? Leaving("TESTINGPLATFORM_EXITCODE_IGNORE") : null, "--no-build");

            if (!testingPlatform)
            {
                await ExpectAsync("settled", Leaving("VSTestConsolePath, VSTestListTests, VSTestTargets, VSTestTaskAssemblyFile"), "--no-build");

                // A run settings file the project names, in its own file or in one at the tree's root it imports, and below
                // the package root: each shown by its path, and read; one in neither place is read nowhere, saying why.
                await ExpectAsync("csproj", Leaving("RunSettingsFilePath (RunConfiguration/TestCaseFilter)"), "--no-build");
                await ExpectAsync("props", Leaving("RunSettingsFilePath (NUnit/Where)"), "--no-build");
                await ExpectAsync("nuget", Leaving("RunSettingsFilePath (NUnit/Where)"), "--no-build");
                await ExpectAsync(
                    "outside",
                    "what RunSettingsFilePath gives its tests could not be read through no link as it was when dotnet test began "
                        + $"({MSBuildWitness.Unshown}), so nothing says it leaves no test out; remove it there, or give it with the "
                        + "leg's args",
                    "--no-build");

                temp.WriteFile(MSBuildResponseFiles.AboveName, "-p:VSTestTestCaseFilter=Name=s3cret");
                var above = Path.Combine(temp.Path, MSBuildResponseFiles.AboveName);

                await ExpectAsync("plain", Leaving($"VSTestTestCaseFilter in '{above}'"));

                // A response file among the args excuses nothing by itself: the file MSBuild read by itself is named.
                await ExpectAsync("typed", Leaving($"VSTestTestCaseFilter in '{above}'"), "--no-build");
                await ExpectAsync("given", Leaving("RunSettingsFilePath (NUnit/Where), VSTestConsolePath, VSTestListTests, VSTestTargets, VSTestTaskAssemblyFile"), "--no-build");
            }
            else
            {
                // What the SDK copies beside the application from a project's testconfig.json, written there by hand.
                var beside = Path.Combine(VariantKey.For(config, config.Legs["theirs"], harness.Platform.PlatformKey).DirectoryUnder(temp.Path), "bin", "App", "release", "App.testconfig.json");

                // A response file among the args that names nothing is the leg's own.
                await ExpectAsync("typed", null, "--no-build");

                // A response file that names itself is a cycle, which the platform refuses: read through no link, as no
                // file a reader cannot finish is, and never a fault of the build.
                await ExpectAsync(
                    "cycle",
                    "what TestingPlatformCommandLineArguments gives its tests could not be read through no link as it was when "
                        + "dotnet test began, so nothing says it leaves no test out; remove it there, or give it with the leg's args",
                    "--no-build");

                if (cased)
                {
                    await ExpectAsync("case", Leaving("TestingPlatformCommandLineArguments (--filter-class)"), "--no-build");
                }

                File.WriteAllText(beside, """{ "commandLineOptions": { "filter-uid": ["s3cret"] } }""");
                await ExpectAsync("theirs", Leaving($"commandLineOptions/filter-uid in '{beside}'"), "--no-build");

                File.WriteAllText(beside, """{ "commandLineOptions": { "results-directory": "s3cret" } }""");
                await ExpectAsync("theirs", null, "--no-build");

                // Read in place of the one beside it, which what the application is started with names.
                File.WriteAllText(
                    Path.Combine(VariantKey.For(config, config.Legs["plain"], harness.Platform.PlatformKey).DirectoryUnder(temp.Path), "bin", "App", "release", "App.testconfig.json"),
                    """{ "commandLineOptions": { "filter-uid": ["s3cret"] } }""");
                await ExpectAsync("plain", null, "--no-build");
            }

            var words = Directory.GetFiles(
                Path.Combine(VariantKey.For(config, config.Legs["set"], harness.Platform.PlatformKey).DirectoryUnder(temp.Path), MSBuildWitness.DirectoryName),
                "*.txt",
                SearchOption.AllDirectories);

            Assert.NotEmpty(words);
            Assert.All(words, file => Assert.DoesNotContain("s3cret", File.ReadAllText(file), StringComparison.Ordinal));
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
                    Test = new TestConfig { All = new TestInvocation { Runner = "dotnet", Args = ["test", .. DotnetTest.OnTheLegsBuild(".", testingPlatform: false, LegsSystem)], SuccessPattern = "." } },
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
            Env = new EnvironmentVariables(variables.Append(("DOTNET_CLI_UI_LANGUAGE", "en")).Select(variable => KeyValuePair.Create(variable.Item1, variable.Item2))),
            SuccessPattern = "Passed!",
            CountPattern = @"[Tt]otal:\s+(?<total>\d+)",
        },
    };
}
