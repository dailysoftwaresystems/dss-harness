using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// What keeps two legs from writing into one build directory, and what refuses a directory that
/// belongs to another build.
/// </summary>
public sealed class BuildVariantTests
{
    [Fact]
    public void AnEmptySanitizer_IsTheSameVariantAsNoneAtAll()
    {
        // "sanitizer": "" is reachable from a hand-edited configuration. Left as two values they
        // are one build directory and two keys, which surfaces later as a shared-build-directory
        // refusal naming two legs their author believes are different.
        var declared = new VariantKey("x86_64", "msvc", "release", string.Empty);
        var absent = new VariantKey("x86_64", "msvc", "release", null);

        Assert.Equal(absent, declared);
        Assert.Equal(absent.GetHashCode(), declared.GetHashCode());
        Assert.Equal(absent.DirectoryName, declared.DirectoryName);
        Assert.Null(declared.Sanitizer);
    }

    [Fact]
    public void AVariantKey_NamesEveryThingThatChangesWhatIsCompiled()
    {
        Assert.Equal("x86_64-msvc-release", new VariantKey("x86_64", "msvc", "release", null).DirectoryName);
        Assert.Equal("arm64-gcc-debug-asan", new VariantKey("arm64", "gcc", "debug", "asan").DirectoryName);
    }

    [Fact]
    public void TwoToolchainsOverOneProject_NeverShareADirectory()
    {
        // CMake refuses a compiler change on an existing cache, so a shared directory is not a
        // performance question: one of the two legs simply cannot build.
        var msvc = new VariantKey("x86_64", "msvc", "release", null);
        var gcc = new VariantKey("x86_64", "gcc", "release", null);

        Assert.NotEqual(msvc.DirectoryName, gcc.DirectoryName);
    }

    [Fact]
    public void ABuildDirectory_IsAlwaysDerivedFromTheLegsOwnTreeRoot()
    {
        // A worktree's build output landing in the main checkout's build directory is how two legs
        // quietly read each other's objects.
        var variant = new VariantKey("x86_64", "gcc", "debug", null);

        PathAssert.Same(
            Path.Combine("/repo/.worktrees/feature", "build", "x86_64-gcc-debug"),
            variant.DirectoryUnder("/repo/.worktrees/feature"));
    }

    [Fact]
    public void ALegWithoutAToolchain_TakesTheProjectsDefaultForItsPlatform()
    {
        var config = new HarnessConfig
        {
            Projects =
            [
                new ProjectConfig
                {
                    Name = "main",
                    Type = "cmake",
                    DefaultToolchain = { ["windows"] = "msvc", ["linux"] = "gcc" },
                },
            ],
            Defaults = new HarnessDefaults { Project = "main" },
        };

        var leg = new LegConfig { Os = "linux", Processor = "x86_64", Config = "release" };

        Assert.Equal("gcc", VariantKey.For(config, leg, PlatformNames.Linux)?.Toolchain);
        Assert.Equal("msvc", VariantKey.For(config, leg, PlatformNames.Windows)?.Toolchain);
    }

    /// <summary>
    /// A leg naming no toolchain, of a project declaring none for its system, builds where the project's build system
    /// picks its own compiler - as the project type, the toolchain part of its directory - and cannot where it does not:
    /// init writes a .NET project with no toolchain, and its every leg was refused as one that cannot be built.
    /// </summary>
    [Theory]
    [InlineData("dotnet", true, "x86_64-dotnet-debug")]
    [InlineData("DotNet", true, "x86_64-dotnet-debug")]
    [InlineData("dart", true, "x86_64-dart-debug")]
    [InlineData("cmake", false, "x86_64-none-debug")]
    public void ALegNamingNoToolchain_BuildsAsItsProjectTypeWhereItsBuildPicksItsOwnCompiler(string type, bool buildable, string directory)
    {
        var config = new HarnessConfig { Projects = [new ProjectConfig { Name = "main", Type = type }] };
        var leg = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug" };
        var variant = VariantKey.For(config, leg, PlatformNames.Linux);

        Assert.Equal(directory, variant.DirectoryName);
        Assert.Equal(buildable, variant.CanBuild("bare", config.Projects[0], PlatformNames.Linux, out var why));
        Assert.Equal(
            buildable
                ? null
                : "Leg 'bare' cannot be built: it names no toolchain, and project 'main' declares no default toolchain for linux, "
                    + "nor is of a type whose build picks its own compiler (dotnet, dart).",
            why);
    }

    /// <summary>A toolchain the leg or its project names still wins over the project type's own.</summary>
    [Fact]
    public void ANamedToolchain_WinsOverTheProjectTypesOwn()
    {
        var config = new HarnessConfig
        {
            Projects = [new ProjectConfig { Name = "main", Type = "dotnet", DefaultToolchain = { ["linux"] = "sdk" } }],
        };

        Assert.Equal("sdk", VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug" }, PlatformNames.Linux).Toolchain);
        Assert.Equal("pinned", VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Toolchain = "pinned" }, PlatformNames.Linux).Toolchain);
    }

    /// <summary>
    /// A .NET project's build outputs name {configDir} as the leg builds them: its configuration in lower case - Debug where
    /// none is given - in every path and every platform's, and the project otherwise as declared; one naming none is the
    /// project itself.
    /// </summary>
    [Theory]
    [InlineData("release", "Release", "bin/App/release/App.dll", "bin/App/release_net10.0/App.exe")]
    [InlineData("debug", null, "bin/App/debug/App.dll", "bin/App/debug_net10.0/App.exe")]
    public void ADotnetLegsOutputs_NameItsConfigurationsDirectory(string buildConfig, string? configuration, string plain, string keyed)
    {
        var project = new ProjectConfig
        {
            Name = "main",
            Type = "dotnet",
            BuildOutputs = ["bin/App/{configDir}/App.dll", BuildOutput.Keyed([new("windows", "bin/App/{configDir}_net10.0/App.exe"), new("all", "x")])],
        };
        var config = new HarnessConfig { Projects = [project], BuildConfigs = { [buildConfig] = new BuildConfiguration { DotnetConfiguration = configuration } } };
        var variant = VariantKey.For(config, new LegConfig { Os = "windows", Processor = "x86_64", Config = buildConfig }, PlatformNames.Windows);

        var built = variant.BuiltProject(config, project);

        Assert.Equal(plain, built.BuildOutputs[0].For(PlatformNames.Windows));
        Assert.Equal(plain, built.BuildOutputs[0].Plain);
        Assert.Equal(keyed, built.BuildOutputs[1].For(PlatformNames.Windows));
        Assert.Equal("x", built.BuildOutputs[1].For(PlatformNames.Linux));
        Assert.Null(built.BuildOutputs[1].Plain);
        Assert.Equal("main", built.Name);

        var plainProject = new ProjectConfig { Name = "main", Type = "dotnet", BuildOutputs = ["app.dll"] };

        Assert.Same(plainProject, variant.BuiltProject(config, plainProject));
    }

    /// <summary>
    /// A .NET leg's tests are given what its build is: the file it builds, its directory, its configuration where the
    /// configuration names one, its MSBuild properties and its environment; where it names none, something else can choose
    /// one for the build and not for its tests, which is said. ctest and dart test are given none of it: ctest needs its
    /// directory alone, and dart test runs the tree's sources.
    /// </summary>
    [Theory]
    [InlineData("dotnet", "Release", new[] { "-p:ArtifactsPath=out", "--configuration", "Release", "-p:Marked=yes" })]
    [InlineData("dotnet", null, new[] { "-p:ArtifactsPath=out", "-p:Marked=yes" })]
    [InlineData("cmake", "Release", null)]
    [InlineData("dart", "Release", null)]
    public void ALegsTests_AreGivenWhatItsBuildIs(string type, string? configuration, string[]? expected)
    {
        var project = new ProjectConfig { Name = "main", Type = type, Path = "App.slnx", CacheVars = { ["Marked"] = "yes" }, Env = { ["Flavor"] = "x" } };
        var config = new HarnessConfig { Projects = [project], BuildConfigs = { ["shipped"] = new BuildConfiguration { DotnetConfiguration = configuration } } };
        var variant = VariantKey.For(config, new LegConfig { Os = "windows", Processor = "x86_64", Config = "shipped", Toolchain = "any" }, PlatformNames.Windows);

        var given = BuildAdapters.Find(type)!.BuildGivenTests(config, project, variant, "tree", "out");

        Assert.Equal(expected, given?.Arguments);
        Assert.Equal(expected is null ? null : Path.Combine("tree", "App.slnx"), given?.Project);
        Assert.Equal(expected is null ? null : "x", given?.Environment["Flavor"]);
        Assert.Equal(type == "dotnet" && configuration is null, given?.Unsettled is not null);
        Assert.True(given?.Unsettled?.StartsWith("build configuration 'shipped' names no dotnetConfiguration, so ", StringComparison.Ordinal) ?? true, given?.Unsettled);
    }

    /// <summary>
    /// What MSBuild keeps nothing of is what chooses a .NET build, every variable the configuration sets - a project's
    /// over its host's, and none the developer environment set beneath it - and the response file it reads unasked: the
    /// nearest, from the directory of what is built up, and what it holds wherever its own text says it all. CMake and
    /// Dart tell what changed themselves.
    /// </summary>
    [Fact]
    public void WhatABuildSystemKeepsNothingOf_IsWhatADotnetBuildIsGiven()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var project = new ProjectConfig { Name = "main", Type = "dotnet", Path = Path.Combine("src", "app", "App.slnx"), CacheVars = { ["Marked"] = "yes" }, Env = { ["Flavor"] = "x", ["LIB"] = "own" } };
        var config = new HarnessConfig { Projects = [project], BuildConfigs = { ["shipped"] = new BuildConfiguration { DotnetConfiguration = "Release" } } };
        var variant = VariantKey.For(config, new LegConfig { Os = "windows", Processor = "x86_64", Config = "shipped", Toolchain = "any" }, PlatformNames.Windows);
        var setUp = new Dictionary<string, string> { ["PATH"] = "where it was started", ["LIB"] = "there" };
        var request = new BuildRequest("a", temp.Path, project, variant, "windows", 1, temp.Path)
        {
            HostEnvironment = new Dictionary<string, string>(setUp) { ["Region"] = "north" },
            DeveloperEnvironment = setUp,
        };

        IReadOnlyDictionary<string, string?> Given(string type) => BuildAdapters.Find(type)!.GivenUnkept(
            config, request, "out", BuildAdapters.EnvironmentFor(variant.Overlay(config, project), request), fileSystem);

        var expected = new Dictionary<string, string?>
        {
            ["what its arguments choose"] = string.Join('\n', temp.Combine("src", "app", "App.slnx"), "out", "--configuration", "Release", "-p:Marked=yes"),
            ["the variable 'Flavor'"] = "x",
            ["the variable 'LIB'"] = "own",
            ["the variable 'Region'"] = "north",
        };

        Assert.Equal(expected.OrderBy(pair => pair.Key), Given("dotnet").OrderBy(pair => pair.Key));
        Assert.Empty(Given("cmake"));
        Assert.Empty(Given("dart"));

        temp.WriteFile(MSBuildResponseFile.FileName, "-p:Far=1");

        Assert.Equal("-p:Far=1", Given("dotnet")[$"'{temp.Combine(MSBuildResponseFile.FileName)}'"]);

        foreach (var (text, whole) in new[]
        {
            ("-p:Near=1\n# one@example and 50%\n-p:List=a%3Bb -v:m", true),
            ("-p:Here=%MSBuildThisFileDirectory%x", true),
            ("-v:m @more.rsp", false),
            ("\"@more.rsp\"", false),
            ("-p:Configuration=%CHOSEN%", false),
        })
        {
            temp.WriteFile(Path.Combine("src", MSBuildResponseFile.FileName), text);

            Assert.Equal(whole ? text : null, Given("dotnet")[$"'{temp.Combine("src", MSBuildResponseFile.FileName)}'"]);
            Assert.DoesNotContain($"'{temp.Combine(MSBuildResponseFile.FileName)}'", Given("dotnet").Keys);
        }
    }

    /// <summary>
    /// A .NET build leaves what every leg's build holds out of what a project takes by itself, beside what its
    /// configuration leaves out.
    /// </summary>
    [Theory]
    [InlineData(null, "build/*/bin/**;build/*/obj/**")]
    [InlineData("mine/**", "mine/**;build/*/bin/**;build/*/obj/**")]
    public void ADotnetBuild_LeavesOutWhatTheLegsBuildsHold(string? own, string expected)
    {
        var project = new ProjectConfig { Name = "main", Type = "dotnet", Path = "App.csproj" };
        var config = new HarnessConfig { Projects = [project], BuildConfigs = { ["shipped"] = new BuildConfiguration() } };
        var variant = VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "shipped" }, PlatformNames.Linux);
        var request = new BuildRequest("a", "tree", project, variant, "linux", 1, "run");

        if (own is not null)
        {
            project.Env["defaultitemexcludes"] = own;
        }

        var overlay = variant.Overlay(config, project);
        var phase = Assert.Single(BuildAdapters.Find("dotnet")!.Phases(config, request, "out", overlay, BuildAdapters.EnvironmentFor(overlay, request)));

        Assert.Equal(expected, Assert.Single(phase.Environment, variable => string.Equals(variable.Key, "DefaultItemExcludes", StringComparison.OrdinalIgnoreCase)).Value);
    }

    /// <summary>
    /// {configDir} is the one placeholder a build output reads, and only on a leg whose build system names a directory for
    /// its configuration: CMake's outputs go where the project's own files say, so the placeholder there names nothing, and
    /// a misspelt one would be a file of that literal name no build makes.
    /// </summary>
    [Fact]
    public void AnOutputsPlaceholder_IsRefusedWhereNothingFillsIt()
    {
        var config = new HarnessConfig
        {
            Toolchains = { ["gcc"] = new ToolchainConfig { Env = { ["CC"] = "gcc" } } },
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects =
            [
                new ProjectConfig { Name = "engine", Type = "cmake", DefaultToolchain = { ["linux"] = "gcc" }, BuildOutputs = ["bin/{configDir}/engine"] },
                new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = ["bin/App/{configdir}/App.dll", "bin/App/{configDir}/App.dll"] },
            ],
            Legs =
            {
                ["native"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Project = "engine" },
                ["sdk"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Project = "app" },
            },
        };

        var problems = HarnessConfigValidator.Validate(config);

        Assert.Contains("project 'engine' buildOutputs names {configDir}, which a 'cmake' build that leg 'native' makes names no directory for; name the path its build leaves as written", problems);
        Assert.Contains("project 'app' buildOutputs entry 'bin/App/{configdir}/App.dll' names {configdir}, which a build output does not read; the one it reads is {configDir}", problems);
        Assert.DoesNotContain(problems, problem => problem.Contains("'sdk'", StringComparison.Ordinal));
    }

    [Fact]
    public void ADirectoryConfiguredFromAnotherTree_IsRefused()
    {
        // Watching the wrong tree produced both a false refusal and a silent wrong answer: a build
        // that reported success having compiled a tree the caller had not touched.
        using var temp = new TempDirectory();
        var guard = Guard();
        var buildDirectory = WriteCache(temp, "CMAKE_HOME_DIRECTORY:INTERNAL=/repo/other");

        var refusal = Assert.Throws<HarnessException>(
            () => guard.Check(buildDirectory, "/repo/mine", expectedCompiler: null, expectedCxxCompiler: null, expectedBuildType: null, Nowhere));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("/repo/other", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ADirectoryConfiguredForAnotherBuildType_IsRefusedRatherThanReconfigured()
    {
        // Reconfiguring leaves objects from two configurations in one directory, and nothing
        // afterwards says which one a binary came from.
        using var temp = new TempDirectory();
        var buildDirectory = WriteCache(temp, $"CMAKE_HOME_DIRECTORY:INTERNAL={temp.Path.Replace('\\', '/')}\nCMAKE_BUILD_TYPE:STRING=Debug");

        var refusal = Assert.Throws<HarnessException>(
            () => Guard().Check(buildDirectory, temp.Path, expectedCompiler: null, expectedCxxCompiler: null, expectedBuildType: "Release", Nowhere));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("fixed once per directory", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ADirectoryConfiguredWithAnotherCompiler_IsRefused()
    {
        using var temp = new TempDirectory();
        var buildDirectory = WriteCache(
            temp,
            $"CMAKE_HOME_DIRECTORY:INTERNAL={temp.Path.Replace('\\', '/')}\nCMAKE_C_COMPILER:FILEPATH=/usr/bin/gcc");

        var refusal = Assert.Throws<HarnessException>(
            () => Guard().Check(buildDirectory, temp.Path, expectedCompiler: CompilerValue.Read("clang"), expectedCxxCompiler: null, expectedBuildType: null, Nowhere));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
    }

    [Fact]
    public void TheSameCompilerSpeltAsAPathAndAsAName_IsNotARefusal()
    {
        // A cache records an absolute path and a leg names a program. Comparing them literally
        // would refuse every directory the harness itself configured.
        using var temp = new TempDirectory();
        var gcc = temp.WriteProgram("toolchain", "gcc");
        var buildDirectory = WriteCache(
            temp,
            $"CMAKE_HOME_DIRECTORY:INTERNAL={temp.Path.Replace('\\', '/')}\nCMAKE_C_COMPILER:FILEPATH={gcc.Replace('\\', '/')}");

        Guard().Check(buildDirectory, temp.Path, CompilerValue.Read("gcc"), null, null, OnPath(temp.Combine("toolchain")));
    }

    /// <summary>
    /// A second compiler of the same name, earlier on the PATH the build is given, is another
    /// compiler: a name compared with a name let a directory configured with one gcc be rebuilt with
    /// another, and the leg reported on objects from both. Refused, naming the file it starts now.
    /// </summary>
    [Fact]
    public void ASecondCompilerOfTheSameName_EarlierOnThePath_IsRefused()
    {
        using var temp = new TempDirectory();
        var configured = temp.WriteProgram("old", "gcc");
        var shadowing = temp.WriteProgram("new", "gcc");
        var buildDirectory = WriteCache(
            temp,
            $"CMAKE_HOME_DIRECTORY:INTERNAL={temp.Path.Replace('\\', '/')}\nCMAKE_C_COMPILER:FILEPATH={configured.Replace('\\', '/')}");

        Guard().Check(buildDirectory, temp.Path, CompilerValue.Read("gcc"), null, null, OnPath(temp.Combine("old"), temp.Combine("new")));

        var refusal = Assert.Throws<HarnessException>(() => Guard().Check(
            buildDirectory,
            temp.Path,
            CompilerValue.Read("gcc"),
            null,
            null,
            OnPath(temp.Combine("new"), temp.Combine("old"))));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains($"this leg builds with 'gcc', which starts '{shadowing}' now", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A compiler a survey found off the PATH starts from the directory appended to it, so that is
    /// where it is resolved: the same file as the cache's passes, and another is refused.
    /// </summary>
    [Fact]
    public void ACompilerFoundOffThePath_IsResolvedWhereTheBuildWillStartIt()
    {
        using var temp = new TempDirectory();
        var configured = temp.WriteProgram("found", "gcc");
        temp.WriteProgram("other", "gcc");
        var buildDirectory = WriteCache(
            temp,
            $"CMAKE_HOME_DIRECTORY:INTERNAL={temp.Path.Replace('\\', '/')}\nCMAKE_C_COMPILER:FILEPATH={configured.Replace('\\', '/')}");

        Guard().Check(buildDirectory, temp.Path, CompilerValue.Read("gcc"), null, null, new PathSearch(null, ProgramDirectories.After([temp.Combine("found")])));

        Assert.Throws<HarnessException>(() => Guard().Check(
            buildDirectory,
            temp.Path,
            CompilerValue.Read("gcc"),
            null,
            null,
            new PathSearch(null, ProgramDirectories.After([temp.Combine("other")]))));
    }

    /// <summary>
    /// A compiler the search finds nowhere cannot start, and the build says so when it tries; until
    /// then only its name can be compared, and the same name is not a refusal.
    /// </summary>
    [Fact]
    public void ACompilerFoundNowhere_IsComparedByName()
    {
        using var temp = new TempDirectory();
        var buildDirectory = WriteCache(
            temp,
            $"CMAKE_HOME_DIRECTORY:INTERNAL={temp.Path.Replace('\\', '/')}\nCMAKE_C_COMPILER:FILEPATH=/usr/bin/gcc");

        Guard().Check(buildDirectory, temp.Path, CompilerValue.Read("gcc"), null, null, OnPath(temp.Combine("empty")));

        Assert.Throws<HarnessException>(
            () => Guard().Check(buildDirectory, temp.Path, CompilerValue.Read("clang"), null, null, OnPath(temp.Combine("empty"))));
    }

    /// <summary>
    /// The PATH a build's phases are given is the one their environment sets, whatever its spelling,
    /// and this process's own where it sets none.
    /// </summary>
    [Fact]
    public void TheSearch_IsThePathTheBuildsEnvironmentSets_OrThisProcesss()
    {
        var declared = PathSearch.For(
            new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["Path"] = "/opt/arm/bin" },
            ProgramDirectories.After(["/opt/found"]));

        Assert.Equal("/opt/arm/bin", declared.Path);
        Assert.Equal(["/opt/found"], declared.ProgramDirectories.Appended);
        Assert.Equal(Environment.GetEnvironmentVariable("PATH"), PathSearch.For(new Dictionary<string, string?>(), ProgramDirectories.None).Path);
    }

    /// <summary>
    /// A compiler value that carries words after its program is compared as CMake recorded it: the
    /// program as CMAKE_C_COMPILER, the words as CMAKE_C_COMPILER_ARG1. The same value rebuilds, and a
    /// change in the words alone - ccache over clang, then over gcc - is refused, which CMake itself
    /// never notices.
    /// </summary>
    [Fact]
    public void ACompilerWithWordsAfterIt_IsComparedAsCMakeRecordedIt()
    {
        using var temp = new TempDirectory();
        var buildDirectory = WriteCache(
            temp,
            $"CMAKE_HOME_DIRECTORY:INTERNAL={temp.Path.Replace('\\', '/')}\nCMAKE_C_COMPILER:FILEPATH=/usr/bin/ccache\nCMAKE_C_COMPILER_ARG1:STRING= clang");

        Guard().Check(buildDirectory, temp.Path, CompilerValue.Read("ccache clang"), null, null, Nowhere);

        var refusal = Assert.Throws<HarnessException>(
            () => Guard().Check(buildDirectory, temp.Path, CompilerValue.Read("ccache gcc"), null, null, Nowhere));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("configured with '/usr/bin/ccache clang', and this leg builds with 'ccache gcc'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ADirectoryWithNoRecord_IsNotRefused()
    {
        // A first build has nothing to disagree with, and refusing here would make a clean tree
        // impossible to build.
        using var temp = new TempDirectory();

        Guard().Check(Path.Combine(temp.Path, "build", "x86_64-gcc-debug"), temp.Path, CompilerValue.Read("gcc"), CompilerValue.Read("g++"), "Debug", Nowhere);
    }

    /// <summary>
    /// A build directory records the program that builds it - the ninja the build ran - and the
    /// record is read back, so the dependency records are read by that same program.
    /// </summary>
    [Fact]
    public void ARecord_NamesTheProgramThatBuildsTheDirectory()
    {
        using var temp = new TempDirectory();
        var directory = WriteCache(temp, "CMAKE_MAKE_PROGRAM:FILEPATH=/opt/arm/bin/ninja\nCMAKE_BUILD_TYPE:STRING=Debug\n");

        Assert.Equal("/opt/arm/bin/ninja", Guard().Read(directory)?.MakeProgram);
    }

    private static BuildDirectoryGuard Guard()
        => new(new HarnessFactory().FileSystem, new HostPlatform(), FilePermissionsFactory.Create());

    /// <summary>A search that finds no program at all, so only names can be compared.</summary>
    private static PathSearch Nowhere => new(null, ProgramDirectories.None);

    /// <summary>A search whose PATH is <paramref name="directories"/>, in order, and nothing else.</summary>
    private static PathSearch OnPath(params string[] directories) => new(string.Join(Path.PathSeparator, directories), ProgramDirectories.None);

    private static string WriteCache(TempDirectory temp, string contents)
    {
        var buildDirectory = Path.Combine(temp.Path, "build", "x86_64-gcc-debug");
        Directory.CreateDirectory(buildDirectory);
        File.WriteAllText(Path.Combine(buildDirectory, BuildDirectoryGuard.CMakeCacheFileName), contents);

        return buildDirectory;
    }
}
