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
/// The names of what a leg's build is given, <c>{buildProject}</c> and <c>{buildArgs}</c>: filled in for a test
/// invocation's args alone, refused wherever nothing fills them in - saying why - and how <c>dotnet test</c> is run by
/// them on the build its leg made.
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
            LegPathNames.ExpandArguments(["test", "{buildProject}", "{buildArgs}", "{{x}}", "--of={buildProject}", "{buildArgs}"], Paths(Build), "test.args"));
    }

    /// <summary>
    /// Either name is refused where nothing fills it in, saying which case it is - it is no test invocation's argument, or
    /// its leg's tests are given no build and why - and {buildArgs} beside other text, for it stands for several arguments.
    /// </summary>
    [Theory]
    [InlineData(false, null, "{buildProject}", "test.args names '{buildProject}', and only a test invocation's args may name what the leg's build is given.")]
    [InlineData(false, null, "{buildArgs}", "test.args names '{buildArgs}', and only a test invocation's args may name what the leg's build is given.")]
    [InlineData(false, "leg 'a' builds nothing", "{buildArgs}", "test.args names '{buildArgs}', and leg 'a' builds nothing.")]
    [InlineData(true, null, "x{buildArgs}", "test.args names '{buildArgs}' beside other text, and it stands for several arguments: write it as an argument of its own.")]
    public void AName_NothingFillsIn_IsRefusedSayingWhy(bool built, string? problem, string argument, string message)
    {
        foreach (var policy in new[] { PlaceholderPolicy.Refuse, PlaceholderPolicy.LeaveAsWritten })
        {
            Assert.Equal(message, Assert.Throws<HarnessException>(() => LegPathNames.Expand(argument, Paths(built ? Build : null, problem), "test.args", policy)).Message);
        }

        var refused = Assert.Throws<HarnessException>(() => LegPathNames.ExpandArguments([argument], Paths(built ? Build : null, problem), "test.args"));

        Assert.Equal((message, HarnessExit.ConfigInvalid), (refused.Message, refused.ExitCode));
    }

    /// <summary>The names are this tool's, so a runner's input of either is refused where it is declared, and the build makes neither.</summary>
    [Fact]
    public void TheNames_AreThisToolsOwn_AndAreGivenToTheBuild_NotMadeByIt()
    {
        Assert.Equal(["buildProject", "buildArgs"], LegPathNames.Given);
        Assert.All(LegPathNames.Given, name => Assert.True(LegPathNames.IsOwned(name)));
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
    /// Microsoft.Testing.Platform takes a solution and a project each by an option of its own.
    /// </summary>
    [Theory]
    [InlineData("App.slnx", false, null)]
    [InlineData("src/App.csproj", false, null)]
    [InlineData("App.slnx", true, "--solution")]
    [InlineData("src/App.SLN", true, "--solution")]
    [InlineData("App.slnf", true, "--solution")]
    [InlineData("src/App.csproj", true, "--project")]
    [InlineData("src/App.fsproj", true, "--project")]
    public void DotnetTest_IsRunOnTheLegsBuild_ByTheFileItBuilds(string project, bool testingPlatform, string? option)
        => Assert.Equal(
            [.. option is null ? Array.Empty<string>() : [option], "{buildProject}", "--no-build", "{buildArgs}"],
            DotnetTest.OnTheLegsBuild(project, testingPlatform));

    /// <summary>
    /// A dotnet test says it runs on the leg's build by what chooses it, or by something that build makes, in its args or
    /// as where it starts; the file the leg builds says nothing of which build, nor does a configuration of its own. No
    /// other program's tests are asked.
    /// </summary>
    [Theory]
    [InlineData("dotnet", new[] { "test" }, null, true)]
    [InlineData("C:/Program Files/dotnet/dotnet.exe", new[] { "test", "--no-build", "-c", "{config}" }, null, true)]
    [InlineData("dotnet", new[] { "test", "{buildProject}" }, "{treeDir}/tests", true)]
    [InlineData("dotnet", new[] { "test", "{buildProject}", "--no-build", "{buildArgs}" }, null, false)]
    [InlineData("dotnet", new[] { "test", "-p:ArtifactsPath={buildDir}" }, null, false)]
    [InlineData("dotnet", new[] { "test", "{product}" }, null, false)]
    [InlineData("dotnet", new[] { "test" }, "{buildDir}", false)]
    [InlineData("dotnet", new[] { "run", "--project", "tests" }, null, false)]
    [InlineData("run-suite", new[] { "test" }, null, false)]
    public void ADotnetTest_NamesTheLegsBuild_OrNone(string runner, string[] args, string? workingDirectory, bool none)
    {
        var settings = new TestConfig { All = new TestInvocation { Runner = runner, Args = [.. args], WorkingDirectory = workingDirectory, SuccessPattern = "ok" } };

        Assert.Equal(none, DotnetTest.NamesNoBuild(TestInvocationResolver.Resolve(settings, PlatformNames.Linux)));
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
