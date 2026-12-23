using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;

namespace DssHarness.Tests;

/// <summary>
/// The names of what a leg's build is given, <c>{buildProject}</c> and <c>{buildArgs}</c>: known in a test invocation's
/// args alone, refused there where nothing fills them in - saying why - and how <c>dotnet test</c> is run by them on the
/// build its leg made.
/// </summary>
public sealed class LegBuildNamesTests
{
    private static readonly LegBuild Build = new("/tree/App.slnx", ["-p:ArtifactsPath=/tree/{odd}/v", "--configuration", "Release"], new Dictionary<string, string>());

    /// <summary>
    /// {buildArgs} becomes every argument that chooses the leg's build, where it stands and as often as it does, each
    /// whole already - a brace in its path names nothing - and everything beside it is filled in as any argument is.
    /// </summary>
    [Fact]
    public void BuildArgs_BecomesEveryArgumentItStandsFor_WholeAsTheyAre()
    {
        Assert.Equal(
            [
                "test", "/tree/App.slnx", "-p:ArtifactsPath=/tree/{odd}/v", "--configuration", "Release", "{x}", "--of=/tree/App.slnx",
                "-p:ArtifactsPath=/tree/{odd}/v", "--configuration", "Release",
            ],
            LegPathNames.ExpandArguments(["test", "{buildProject}", "{buildArgs}", "{{x}}", "--of={buildProject}", "{buildArgs}"], Paths(Build), "test.args").Select(word => word.Text));
    }

    /// <summary>
    /// Either name is refused where nothing fills it in, saying which case it is - its leg's tests are given no build, and
    /// why, or nobody says - and so is {buildArgs} beside other text, for it stands for several arguments.
    /// </summary>
    [Theory]
    [InlineData(false, null, "{buildProject}", "test.args names '{buildProject}', and nothing says what the leg's build is given.")]
    [InlineData(false, "leg 'a' builds nothing", "{buildArgs}", "test.args names '{buildArgs}', and leg 'a' builds nothing.")]
    [InlineData(true, null, "x{buildArgs}", "test.args holds 'x{buildArgs}', and '{buildArgs}' stands for several arguments; write it as an argument of its own.")]
    public void AName_NothingFillsIn_IsRefusedSayingWhy(bool built, string? problem, string argument, string message)
    {
        var paths = built ? Paths(Build) : Paths(null, problem);

        var refused = Assert.Throws<HarnessException>(() => LegPathNames.ExpandArguments(["{buildDir}", argument], paths, "test.args"));

        Assert.Equal((message, HarnessExit.ConfigInvalid), (refused.Message, refused.ExitCode));
    }

    /// <summary>
    /// Neither name is one of this tool's own, so a repository's input, value or run line that spells one means what it
    /// did before they were names: refused or left as written as any other name is, and filled in with what it was
    /// declared as. The build makes neither.
    /// </summary>
    [Fact]
    public void TheNames_AreKnownToATestInvocationsArgsAlone()
    {
        Assert.Equal(["buildProject", "buildArgs"], LegPathNames.Given);

        foreach (var name in LegPathNames.Given)
        {
            var paths = Paths(Build);

            Assert.False(LegPathNames.IsOwned(name));
            Assert.Equal($"say {{{name}}}", LegPathNames.Expand($"say {{{name}}}", paths, "run", PlaceholderPolicy.LeaveAsWritten));
            Assert.Equal("say mine", LegPathNames.Expand($"say {{{name}}}", paths, "run", extra: new Dictionary<string, string> { [name] = "mine" }));
            Assert.StartsWith(
                $"workingDirectory names '{{{name}}}', which nothing",
                Assert.Throws<HarnessException>(() => LegPathNames.Expand($"{{{name}}}", paths, "workingDirectory")).Message,
                StringComparison.Ordinal);
        }

        Assert.Empty(LegPathNames.BuiltNamesIn(["{buildProject} {buildArgs}"]));

        Assert.True(LegPathNames.IsBuildArgs("{buildArgs}"));
        Assert.All(new[] { null, "", "buildArgs", "{buildargs}", "x{buildArgs}", "{{buildArgs}}", "{buildProject}" }, argument => Assert.False(LegPathNames.IsBuildArgs(argument)));
    }

    /// <summary>
    /// A leg's tests are given what its build is, in the tree it works in on its host and below that tree's build directory,
    /// where its build system's tests need it. A leg that builds nothing has none, nor has one whose tests need none, and
    /// each says so.
    /// </summary>
    [Fact]
    public void ALeg_SaysWhatItsTestsAreGiven_OrWhyTheyAreGivenNothing()
    {
        var net = new ProjectConfig { Name = "net", Type = "dotnet", Path = "App.slnx", Env = { ["Flavor"] = "x" } };
        var native = new ProjectConfig { Name = "native", Type = "cmake" };
        var config = new HarnessConfig { Projects = [net, native] };

        var (build, problem) = Placed(config, net, "gcc").BuildGivenTests(config);

        Assert.Null(problem);
        Assert.Equal(Path.Combine("/there", "App.slnx"), build!.Project);
        Assert.Equal(["-p:ArtifactsPath=/there/build/v"], build.Arguments);
        Assert.Equal("x", build.Environment["Flavor"]);

        Assert.Equal((null, "leg 'a' builds nothing, so its tests have no build of its own to run on"), Placed(config, null, "gcc").BuildGivenTests(config));
        Assert.Equal((null, "leg 'a' builds nothing, so its tests have no build of its own to run on"), Placed(config, native, VariantKey.NoToolchain).BuildGivenTests(config));
        Assert.Equal(
            (null, "project 'native' is of type cmake, whose tests need nothing its build is given but '{buildDir}', where they need that"),
            Placed(config, native, "gcc").BuildGivenTests(config));
    }

    /// <summary>
    /// dotnet test is run on the leg's build by the file it builds, with nothing more built and by what chooses that build:
    /// Microsoft.Testing.Platform takes a solution and a project each by an option of its own, and is told to read no
    /// launch profile. A solution named in capitals is one to MSBuild on Windows and macOS, which compare a path's letters
    /// in any case, and a project to MSBuild on Linux (SolutionFile.ComparisonOn): it is handed by the option of what MSBuild
    /// on the legs' system takes it for, whatever system this test runs on.
    /// </summary>
    [Theory]
    [InlineData("App.slnx", false, "linux", null)]
    [InlineData("src/App.csproj", false, "windows", null)]
    [InlineData("App.slnx", true, "linux", "--solution")]
    [InlineData("App.slnf", true, "linux", "--solution")]
    [InlineData("src/App.csproj", true, "macos", "--project")]
    [InlineData("src/App.fsproj", true, "windows", "--project")]
    [InlineData("src/App.SLN", true, "windows", "--solution")]
    [InlineData("src/App.SLN", true, "macos", "--solution")]
    [InlineData("src/App.SLN", true, "linux", "--project")]
    [InlineData("App.Slnx", true, "Linux", "--project")]
    [InlineData("App.Slnx", true, "MacOS", "--solution")]
    public void DotnetTest_IsRunOnTheLegsBuild_ByTheFileItBuilds(string project, bool testingPlatform, string os, string? option)
        => Assert.Equal(
            [
                .. option is null ? Array.Empty<string>() : [option],
                "{buildProject}", "--no-build", "{buildArgs}",
                .. testingPlatform ? ["--no-launch-profile"] : Array.Empty<string>(),
            ],
            DotnetTest.OnTheLegsBuild(project, testingPlatform, os));

    /// <summary>
    /// A dotnet test is held to the leg's build by what chooses it, or by testing a file that build makes: an assembly or
    /// the leg's product straight after test, or after another of them, by its whole path or from where it starts; or what
    /// --test-modules is given, before any --. Nothing else holds it: not the file the leg builds, a configuration of its own, the
    /// build's directory - where results go, where it starts, or with no configuration to choose a build in it - an
    /// assembly of somewhere else, or one of the build's that an option is given, where what is tested is another thing.
    /// No other program's tests are asked.
    /// </summary>
    [Theory]
    [InlineData("dotnet", new[] { "test" }, null, true)]
    [InlineData("C:/Program Files/dotnet/dotnet.exe", new[] { "test", "--no-build", "-c", "{config}" }, null, true)]
    [InlineData("dotnet", new[] { "test", "{buildProject}" }, "{treeDir}/tests", true)]
    [InlineData("dotnet", new[] { "test", "-p:ArtifactsPath={buildDir}" }, null, true)]
    [InlineData("dotnet", new[] { "test", "--results-directory", "{buildDir}/results" }, null, true)]
    [InlineData("dotnet", new[] { "test" }, "{buildDir}", true)]
    [InlineData("dotnet", new[] { "test", "{treeDir}/out/T.dll" }, null, true)]
    [InlineData("dotnet", new[] { "test", "--", "{buildDir}/bin/T/release/T.dll" }, null, true)]
    [InlineData("dotnet", new[] { "test", "--", "--test-modules", "{buildDir}/bin/T/release/T.dll" }, null, true)]
    [InlineData("dotnet", new[] { "test", "App.slnx", "--test-adapter-path", "{buildDir}/bin/A/release/A.dll" }, null, true)]
    [InlineData("dotnet", new[] { "test", "App.slnx", "--collect", "{product}" }, null, true)]
    [InlineData("dotnet", new[] { "test", "--test-modules-of", "{buildDir}/bin/T/release/T.dll" }, null, true)]
    [InlineData("dotnet", new[] { "test", "--test-modules-of={buildDir}/bin/T/release/T.dll" }, null, true)]
    [InlineData("dotnet", new[] { "-d", "test", "{treeDir}/out/T.dll", "{buildDir}/bin/T/release/T.dll" }, null, false)]
    [InlineData("dotnet", new[] { "test", "{buildProject}", "--no-build", "{buildArgs}" }, null, false)]
    [InlineData("dotnet", new[] { "test", "{product}" }, null, false)]
    [InlineData("dotnet", new[] { "test", "{buildDir}/bin/T/release/T.DLL" }, null, false)]
    [InlineData("dotnet", new[] { "test", "T.exe" }, "{buildDir}/bin/T/release", false)]
    [InlineData("dotnet", new[] { "test", "--test-modules", "{buildDir}/bin/*/release/*Tests" }, null, false)]
    [InlineData("dotnet", new[] { "test", "--test-modules={buildDir}/bin/*/release/*Tests" }, null, false)]
    [InlineData("dotnet", new[] { "test", "--test-modules:{buildDir}/bin/*/release/*Tests" }, null, false)]
    [InlineData("dotnet", new[] { "run", "--project", "tests" }, null, false)]
    [InlineData("run-suite", new[] { "test" }, null, false)]
    public void ADotnetTest_IsHeldToTheLegsBuild_OrNot(string runner, string[] args, string? workingDirectory, bool notHeld)
    {
        var settings = new TestConfig { All = new TestInvocation { Runner = runner, Args = [.. args], WorkingDirectory = workingDirectory, SuccessPattern = "ok" } };

        Assert.Equal(notHeld, DotnetTest.IsNotHeld(TestInvocationResolver.Resolve(settings, PlatformNames.Linux)));
    }

    private static LegPaths Paths(LegBuild? build, string? problem = null) => new("/tree", "/tree/build/v") { Build = build, BuildProblem = problem };

    /// <summary>A leg that builds <paramref name="project"/> with <paramref name="toolchain"/>, in a copy on its host.</summary>
    private static PlacedLeg Placed(HarnessConfig config, ProjectConfig? project, string toolchain) => new(
        "a",
        new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug" },
        new HostReport { Host = HostId.Local, Os = "linux", Processor = "x86_64" },
        project,
        new VariantKey("x86_64", toolchain, "debug", null),
        "/here",
        "/there",
        "/there/build/v",
        config.Hosts.Local,
        Emulated: false);
}
