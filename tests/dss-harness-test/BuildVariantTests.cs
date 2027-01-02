using DssHarness.Core.Build;
using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Processes;
using DssHarness.Core.Execution;
using DssHarness.Core.Repository;
using DssHarness.Core.Runs;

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
    /// configuration names one, its MSBuild properties and its environment. ctest and dart test are given none of it:
    /// ctest needs its directory alone, and dart test runs the tree's sources.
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
    }

    /// <summary>
    /// A .NET build and its tests are given its directory alike, as one MSBuild property: what would end the property, or
    /// be read as an escape in it, is escaped.
    /// </summary>
    [Fact]
    public void ADotnetBuildsDirectory_IsGivenEscaped_ToItsBuildAndToItsTests()
    {
        const string Directory = "/a, b;c/50% (x)/%3B";
        const string Expected = "-p:ArtifactsPath=/a%2C b%3Bc/50%25 (x)/%253B";
        var project = new ProjectConfig { Name = "main", Type = "dotnet", Path = "App.slnx" };
        var config = new HarnessConfig { Projects = [project], BuildConfigs = { ["shipped"] = new BuildConfiguration() } };
        var variant = VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "shipped" }, PlatformNames.Linux);
        var request = new BuildRequest("a", "tree", project, variant, "linux", 1, "run");
        var adapter = BuildAdapters.For("dotnet");
        var phase = Assert.Single(adapter.Phases(config, request, Directory, variant.Overlay(config, project), new Dictionary<string, string?>()));

        Assert.Equal(["build", Path.Combine("tree", "App.slnx"), Expected], phase.Arguments);
        Assert.Equal([Expected], adapter.BuildGivenTests(config, project, variant, "tree", Directory)!.Arguments);
    }

    /// <summary>
    /// A leg tool's build in its tree (BuildRequest.Committed) hands CMake a toolchain's CMAKE_TOOLCHAIN_FILE naming a file of
    /// the tree's .harness-config - relative, read from the project's source directory as CMake reads it, or whole - as the
    /// commit's copy in the run's own place holds it, at its configure and in what the build is recorded as given alike, so a
    /// build handed another file starts from clean; one naming a file elsewhere in the tree, and every build given no
    /// commit, as written. Red where a leg tool's build reads the tree's file (CMakeAdapter's Choosing, by
    /// CommittedHarness.Handed).
    /// </summary>
    [Theory]
    [InlineData(".harness-config/cmake/tc.cmake", false, true)]
    [InlineData(".harness-config/cmake/tc.cmake", true, true)]
    [InlineData("cmake/tc.cmake", false, false)]
    public void ALegToolsCMakeBuildInItsTree_IsHandedTheToolchainFileAsTheCommitHoldsIt(string written, bool whole, bool held)
    {
        using var temp = new TempDirectory();
        var file = whole ? Path.GetFullPath(written, temp.Path) : written;
        var project = new ProjectConfig { Name = "main", Type = "cmake", Path = "." };
        var config = new HarnessConfig
        {
            Projects = [project],
            BuildConfigs = { ["shipped"] = new BuildConfiguration { CmakeBuildType = "Release" } },
            Toolchains = { ["any"] = new ToolchainConfig { Generator = "Ninja", CacheVars = { [CMakeAdapter.ToolchainFile] = file } } },
        };
        var variant = VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "shipped", Toolchain = "any" }, PlatformNames.Linux);
        var committed = CommittedHarness.Of(temp.Path, "c0", temp.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared);
        var adapter = BuildAdapters.For("cmake");
        var inTree = new BuildRequest("a", temp.Path, project, variant, "linux", 1, temp.Path);
        var given = $"-D{CMakeAdapter.ToolchainFile}={file}";
        var handed = held ? $"-D{CMakeAdapter.ToolchainFile}={Path.Combine(committed.Root, ".harness-config", "cmake", "tc.cmake")}" : given;

        string Configured(BuildRequest request)
            => adapter.Phases(config, request, temp.Combine("build"), variant.Overlay(config, project), new Dictionary<string, string?>())
                .First()
                .Arguments
                .Single(argument => argument.StartsWith($"-D{CMakeAdapter.ToolchainFile}=", StringComparison.Ordinal));

        string Recorded(BuildRequest request)
            => adapter.GivenUnkept(config, request, new Dictionary<string, string?>(BuildAdapters.EnvironmentFor(variant.Overlay(config, project), request), EnvironmentVariables.ConfiguredNames), new HashSet<string>(), new MadeVariables(), new HarnessFactory().FileSystem, Unasked).Unkept["what its arguments choose"]!
                .Split('\n')
                .Single(argument => argument.StartsWith($"-D{CMakeAdapter.ToolchainFile}=", StringComparison.Ordinal));

        Assert.Equal(
            (given, given, handed, handed),
            (Configured(inTree), Recorded(inTree), Configured(inTree with { Committed = committed }), Recorded(inTree with { Committed = committed })));
    }

    /// <summary>
    /// A leg tool's build in its tree is handed what of its host's env is still as configured through the commit, as its
    /// toolchain's file is - a value naming a place in the tree's .harness-config at the copy every call reads, and recorded
    /// as handed, so the build is given otherwise only where that directory changed - and a value the developer environment
    /// set, a Visual Studio leg's PATH, is the machine's and stays, never the host's configured one laid back over it. Any
    /// other build is given its host's env as configured. Red where the build reads its host's env past the commit, records
    /// it otherwise than handed, or lays the configured PATH over the developer environment's (BuildAdapters.EnvironmentFor,
    /// BuildAdapters.HostHanded).
    /// </summary>
    /// <param name="inTheTree">Whether the build is a leg tool's in its tree, given the commit.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALegToolsBuildInItsTree_IsHandedItsHostsEnvAsTheCommitHoldsIt_ADeveloperEnvironmentsPathKept(bool inTheTree)
    {
        using var temp = new TempDirectory();
        var project = new ProjectConfig { Name = "main", Type = "cmake", Path = "." };
        var config = new HarnessConfig
        {
            Projects = [project],
            BuildConfigs = { ["shipped"] = new BuildConfiguration { CmakeBuildType = "Release" } },
            Toolchains = { ["any"] = new ToolchainConfig { Generator = "Ninja" } },
        };
        var variant = VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "shipped", Toolchain = "any" }, PlatformNames.Linux);
        var committed = CommittedHarness.Of(temp.Path, "c0", temp.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared);
        var tools = Path.Combine(temp.Path, ".harness-config", "tools");
        var request = new BuildRequest("a", temp.Path, project, variant, "linux", 1, temp.Path)
        {
            LegEnvironment = new LegEnvironment(
                new Dictionary<string, string> { ["TOOLS"] = tools, ["PATH"] = "configured" },
                new Dictionary<string, string> { ["PATH"] = "the developer environment's" }),
            Committed = inTheTree ? committed : null,
        };
        var handed = inTheTree ? Path.Combine(committed.Root, ".harness-config", "tools") : tools;

        var environment = BuildAdapters.EnvironmentFor(variant.Overlay(config, project), request);
        var given = BuildAdapters.For("cmake").GivenUnkept(
            config, request, new Dictionary<string, string?>(environment, EnvironmentVariables.ConfiguredNames), new HashSet<string>(), new MadeVariables(), new HarnessFactory().FileSystem, Unasked).Unkept;

        Assert.Equal((handed, "the developer environment's"), (environment["TOOLS"], environment["PATH"]));
        Assert.Equal(handed, given[$"the variable '{EnvironmentVariables.NameOn(new HostPlatform().Current, "TOOLS")}'"]);
    }

    /// <summary>
    /// A leg tool's build reads each relative value of its host's env from where its phases start - a Dart project's own
    /// directory, below the tree's root - so a value climbing from there into the tree's .harness-config is handed at the
    /// copy every call reads, never as written, which the build would read in the tree as it stands since. Red where the
    /// value is read from the tree's root (BuildAdapters.HostHanded, by IBuildAdapter.StartsIn).
    /// </summary>
    [Fact]
    public void ALegToolsBuildStartingBelowTheTreesRoot_IsHandedARelativeValueOfItsHostsEnvFromWhereItStarts()
    {
        using var temp = new TempDirectory();
        var project = new ProjectConfig { Name = "main", Type = "dart", Path = "app" };
        var config = new HarnessConfig { Projects = [project] };
        var variant = VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug" }, PlatformNames.Linux);
        var committed = CommittedHarness.Of(temp.Path, "c0", temp.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared);
        var request = new BuildRequest("a", temp.Path, project, variant, "linux", 1, temp.Path)
        {
            LegEnvironment = new LegEnvironment(new Dictionary<string, string> { ["TOOLS"] = "../.harness-config/tools/cc" }, []),
            Committed = committed,
        };

        var environment = BuildAdapters.EnvironmentFor(variant.Overlay(config, project), request);

        Assert.Equal(Path.Combine(committed.Root, ".harness-config", "tools", "cc"), environment["TOOLS"]);
    }

    /// <summary>
    /// A leg tool's build whose host's env names a place of the commit that is refused - a link the commit holds outside the
    /// actions directory, never followed - whole from the tree's root or relative to where its phases start, below it for a
    /// Dart project, is refused in that name's own words before it starts, naming the leg's build and the variable by its
    /// name, never its value. Red where the refusal is dropped (BuildAdapters.HostHanded, by
    /// CommittedHarness.HandedVariablesToTheBuild), or the value is read from the tree's root (by IBuildAdapter.StartsIn).
    /// </summary>
    /// <param name="type">The project's type.</param>
    /// <param name="path">The project's path in the tree.</param>
    /// <param name="value">The host's env value, as configured.</param>
    [Theory]
    [InlineData("cmake", ".", ".harness-config/tools/cc")]
    [InlineData("dart", "app", "../.harness-config/tools/cc")]
    public void ALegToolsBuildWhoseHostsEnvReachesARefusedNameOfTheCommit_IsRefusedInItsWords(string type, string path, string value)
    {
        using var temp = new TempDirectory();
        const string Refusal = "the link '.harness-config/tools' leads out of the commit's .harness-config, and is never followed";
        var project = new ProjectConfig { Name = "main", Type = type, Path = path };
        var config = new HarnessConfig { Projects = [project], Toolchains = { ["any"] = new ToolchainConfig { Generator = "Ninja" } } };
        var variant = VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "shipped", Toolchain = "any" }, PlatformNames.Linux);
        var committed = CommittedHarness.Of(
            temp.Path,
            "c0",
            temp.Combine("committed"),
            config,
            config.Worktrees.Root,
            PathCase.Compared,
            refused: new Dictionary<string, string>(StringComparer.Ordinal) { [".harness-config/tools"] = Refusal });
        var request = new BuildRequest("a", temp.Path, project, variant, "linux", 1, temp.Path)
        {
            LegEnvironment = new LegEnvironment(new Dictionary<string, string> { ["TOOLS"] = value }, []),
            Committed = committed,
        };

        var refused = Assert.Throws<HarnessException>(() => BuildAdapters.EnvironmentFor(variant.Overlay(config, project), request));

        Assert.Equal(
            (HarnessExit.ConfigInvalid, $"The build of leg 'a' reaches a refused name of the commit by the variable 'TOOLS' of its host's env: {Refusal}"),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A leg tool's CMake build whose toolchain's CMAKE_TOOLCHAIN_FILE reaches a name of the commit that is refused - a link
    /// the commit holds outside the actions directory, never followed, at which nothing was written - is refused in that
    /// name's own words as its configure is made, never handed a path that is not there, naming the leg's build and its
    /// CMAKE_TOOLCHAIN_FILE. Red where the refusal is dropped (CMakeAdapter's Choosing, by CommittedHarness.HandedToTheBuild),
    /// or names the name alone (CommittedHarness.Refusing, by Choosing's build and value).
    /// </summary>
    [Fact]
    public void ALegToolsCMakeBuildWhoseToolchainFileReachesARefusedNameOfTheCommit_IsRefusedInItsWords()
    {
        using var temp = new TempDirectory();
        const string Refusal = "the link '.harness-config/cmake' leads out of the commit's .harness-config, and is never followed";
        var project = new ProjectConfig { Name = "main", Type = "cmake", Path = "." };
        var config = new HarnessConfig
        {
            Projects = [project],
            BuildConfigs = { ["shipped"] = new BuildConfiguration { CmakeBuildType = "Release" } },
            Toolchains = { ["any"] = new ToolchainConfig { Generator = "Ninja", CacheVars = { [CMakeAdapter.ToolchainFile] = ".harness-config/cmake/tc.cmake" } } },
        };
        var variant = VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "shipped", Toolchain = "any" }, PlatformNames.Linux);
        var committed = CommittedHarness.Of(
            temp.Path,
            "c0",
            temp.Combine("committed"),
            config,
            config.Worktrees.Root,
            PathCase.Compared,
            refused: new Dictionary<string, string>(StringComparer.Ordinal) { [".harness-config/cmake"] = Refusal });
        var request = new BuildRequest("a", temp.Path, project, variant, "linux", 1, temp.Path) { Committed = committed };

        var refused = Assert.Throws<HarnessException>(() => BuildAdapters.For("cmake")
            .Phases(config, request, temp.Combine("build"), variant.Overlay(config, project), new Dictionary<string, string?>())
            .ToList());

        Assert.Equal(
            (HarnessExit.ConfigInvalid, $"The build of leg 'a' reaches a refused name of the commit by its {CMakeAdapter.ToolchainFile}: {Refusal}"),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// Every build a leg's work runs reads the tree's .harness-config where the work does: a leg tool's in its tree from the
    /// commit its context was read at (HarnessContext.Committed), and every other from the tree. Red where a leg's build is
    /// made without it (LegWork.BuildRequest).
    /// </summary>
    [Fact]
    public void ALegsBuild_ReadsTheTreesHarnessConfigWhereItsWorkDoes()
    {
        using var temp = new TempDirectory();
        var project = new ProjectConfig { Name = "main", Type = "cmake", Path = "." };
        var config = new HarnessConfig
        {
            Projects = [project],
            BuildConfigs = { ["shipped"] = new BuildConfiguration() },
            Toolchains = { ["any"] = new ToolchainConfig { Generator = "Ninja" } },
        };
        var leg = new LegConfig { Os = "linux", Processor = "x86_64", Config = "shipped", Toolchain = "any" };
        var variant = VariantKey.For(config, leg, PlatformNames.Linux);
        var host = new HostReport { Host = HostId.Local, Os = "linux", Processor = "x86_64" };
        var placed = new PlacedLeg("a", leg, host, project, variant, temp.Path, temp.Path, variant.DirectoryUnder(temp.Path), new LocalHostConfig(), Emulated: false);
        var context = new HarnessContext(new HarnessLayout(temp.Path, temp.Path), config);
        var committed = CommittedHarness.Of(temp.Path, "c0", temp.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared);

        Assert.Equal(
            ((CommittedHarness?)null, committed),
            (new LegWork(placed, context, RunId.New(), temp.Path, Time: false).BuildRequest().Committed,
                new LegWork(placed, context with { Config = committed.Config, Committed = committed }, RunId.New(), temp.Path, Time: false).BuildRequest().Committed));
    }

    /// <summary>
    /// What a build is recorded as given is what its arguments choose, every variable the configuration sets - a project's
    /// over its host's - and which developer environment it starts in; for .NET also each response file MSBuild reads
    /// unasked, as the build reads its variables. Not which project is built, nor where; and for CMake, none of the entries
    /// each configure removes before it sets its own. Dart compiles its program whole.
    /// </summary>
    [Theory]
    [InlineData("dotnet", "--configuration\nRelease\n-p:Marked=yes\n-p:FETCHED_json=here")]
    [InlineData("cmake", "-G\nNinja\n-DCMAKE_BUILD_TYPE=Release\n-DMarked=yes")]
    [InlineData("dart", null)]
    public void WhatABuildIsGiven_IsWhatItsBuildSystemDoesNotWorkOutAgain(string type, string? arguments)
    {
        using var temp = new TempDirectory();
        var project = new ProjectConfig
        {
            Name = "main",
            Type = type,
            Path = Path.Combine("src", "App.slnx"),
            CacheVars = { ["Marked"] = "yes", ["FETCHED_json"] = "here" },
            Env = { ["Flavor"] = "x", ["LIB"] = "own" },
        };
        var config = new HarnessConfig
        {
            Projects = [project],
            BuildConfigs = { ["shipped"] = new BuildConfiguration { DotnetConfiguration = "Release", CmakeBuildType = "Release" } },
            Toolchains = { ["any"] = new ToolchainConfig { Generator = "Ninja" } },
        };
        var variant = VariantKey.For(config, new LegConfig { Os = "windows", Processor = "x86_64", Config = "shipped", Toolchain = "any" }, PlatformNames.Windows);
        var setUp = new DeveloperEnvironmentFact("vs", "D:/VS", "17.1", "14.2", "amd64");
        var request = new BuildRequest("a", temp.Path, project, variant, "windows", 1, temp.Path)
        {
            LegEnvironment = new LegEnvironment(
                new Dictionary<string, string> { ["lib"] = "the host's", ["Region"] = "north" },
                new Dictionary<string, string> { ["PATH"] = "where it was started", ["LIB"] = "there" }),
            DeveloperEnvironment = setUp,
            UnsetFirst = ["FETCHED_*"],
        };

        IReadOnlyDictionary<string, string?> Given(BuildRequest asked)
            => BuildAdapters.For(type).GivenUnkept(
                config, asked, new Dictionary<string, string?>(BuildAdapters.EnvironmentFor(variant.Overlay(config, project), asked), EnvironmentVariables.ConfiguredNames), new HashSet<string>(), new MadeVariables(), new HarnessFactory().FileSystem, Unasked).Unkept;

        if (arguments is null)
        {
            Assert.Empty(Given(request));

            return;
        }

        var given = Given(request);

        Assert.Equal(
            new[] { "its developer environment", Of("Flavor"), "the variable 'LIB'", Of("Region"), "what its arguments choose" }.Order(StringComparer.Ordinal),
            given.Keys.Select(name => name.Replace("'lib'", "'LIB'", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal(arguments, given["what its arguments choose"]);
        Assert.Equal(("x", "own", "north"), (given[Of("Flavor")], given.Single(pair => pair.Key.Contains("lib", StringComparison.OrdinalIgnoreCase)).Value, given[Of("Region")]));
        Assert.Equal(setUp.ToString(), given["its developer environment"]);
        Assert.Equal(string.Empty, Given(request with { DeveloperEnvironment = null })["its developer environment"]);

        // Only .NET's reads one, with the variables of its build, and from where that starts.
        temp.WriteFile(Path.Combine("src", MSBuildResponseFiles.BesideName), "@more-%Flavor%.rsp");
        temp.WriteFile("more-x.rsp", "-p:More=%region%");

        Assert.Equal(
            type == "dotnet" ? "@more-x.rsp\n-p:More=north\n" : null,
            Given(request).GetValueOrDefault($"its {MSBuildResponseFiles.BesideName}"));
    }

    /// <summary>The name of <paramref name="variable"/> in what a build is given.</summary>
    private static string Of(string variable) => $"the variable '{EnvironmentVariables.NameOn(new HostPlatform().Current, variable)}'";

    /// <summary>
    /// A variable has one name in what a build is given wherever the system finds it by any spelling, as the shell it is
    /// started from spells it one way or another; where it does not, each spelling is another variable.
    /// </summary>
    [Fact]
    public void AVariableOfAnySpelling_HasOneName_WhereTheSystemFindsItByAny()
    {
        var found = new System.Diagnostics.ProcessStartInfo().Environment;

        var system = new HostPlatform().Current;

        found["Spelled"] = "so";

        Assert.Equal(found.ContainsKey("SPELLED"), string.Equals(EnvironmentVariables.NameOn(system, "Spelled"), EnvironmentVariables.NameOn(system, "SPELLED"), StringComparison.Ordinal));
        Assert.Equal("SPELLED", EnvironmentVariables.NameOn(system, "SPELLED"));
    }

    /// <summary>
    /// A variable set anywhere is recorded where it chooses what is built: one CMake, or a compiler or a linker it runs,
    /// reads, or one MSBuild has the SDK read; and one the tree's files name, in any case. A variable the configuration sets
    /// is recorded once, as it sets it; a list of directories without those it says twice, and any other value as it is,
    /// where what is said twice can say more than once. Any other variable is not, nor
    /// is PATH or where temporary files go, though a file names it; nor what chooses only how many steps run, or is said.
    /// </summary>
    [Theory]
    [InlineData("cmake", new[] { "CXXFLAGS", "Asm_NasmFlags", "cc", "CMAKE_PREFIX_PATH", "Boost_ROOT", "CPLUS_INCLUDE_PATH", "SDKROOT", "_CL_", "PKG_CONFIG_PATH" }, new[] { "MAKEFLAGS", "CMAKE_BUILD_PARALLEL_LEVEL", "Configuration", "VERBOSE", "CLASSPATH" })]
    [InlineData("dotnet", new[] { "configuration", "Platform" }, new[] { "CXXFLAGS", "LIB", "DOTNET_HOST_PATH", "MSBuildExtensionsPath", "Version" })]
    public void AVariableThatChoosesWhatIsBuilt_IsRecorded_WhereverItIsSet(string type, string[] read, string[] passedOver)
    {
        var project = new ProjectConfig { Name = "main", Type = type, Path = "App.slnx", Env = { ["SET"] = "by the project", [read[0].ToUpperInvariant()] = "so" } };
        var config = new HarnessConfig { Projects = [project], BuildConfigs = { ["shipped"] = new BuildConfiguration() }, Toolchains = { ["any"] = new ToolchainConfig() } };
        var variant = VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "shipped", Toolchain = "any" }, PlatformNames.Linux);
        var request = new BuildRequest("a", "tree", project, variant, "linux", 1, "run") { LegEnvironment = new LegEnvironment([], new Dictionary<string, string> { ["LIB"] = "set up" }) };
        var sees = read.Concat(passedOver).Concat(["PATH", "Temp", "Named_By", "other", "Set", "INCLUDE"]).ToDictionary(name => name, name => (string?)("what it says of " + name), StringComparer.Ordinal);

        string[] Given(IReadOnlySet<string>? named)
            => [.. BuildAdapters.For(type).GivenUnkept(config, request, sees, named, new MadeVariables(), new HarnessFactory().FileSystem, Unasked).Unkept
                .Where(given => given.Key.StartsWith("the variable ", StringComparison.Ordinal) || given.Value is null)
                .Select(given => $"{given.Key}={given.Value}")
                .Order(StringComparer.Ordinal)];

        string[] Expected(params string[] names) => [.. names.Select(name => $"{Of(name)}=what it says of {name}")
            .Append("the variable 'SET'=by the project")
            .Append($"the variable '{read[0].ToUpperInvariant()}'=so")
            .Order(StringComparer.Ordinal)];

        string[] ofCMake = type == "cmake" ? ["INCLUDE"] : [];

        Assert.Equal(Expected([.. read[1..], .. ofCMake]), Given(new HashSet<string>()));
        Assert.Equal(
            Expected([.. read[1..], .. ofCMake, "Named_By"]),
            Given(new HashSet<string>(["named_by", "PATH", "TEMP", "DOTNET_HOST_PATH", "MAKEFLAGS", "Set"], StringComparer.OrdinalIgnoreCase)));
        Assert.Equal("every variable its files name=", Assert.Single(Given(null), given => !given.StartsWith("the variable ", StringComparison.Ordinal)));

        sees["INCLUDE"] = string.Join(Path.PathSeparator, "a", "b", "a", "", "c");

        Assert.Equal(
            type == "cmake" ? $"the variable 'INCLUDE'={string.Join(Path.PathSeparator, "a", "b", "c")}" : null,
            Given(new HashSet<string>()).SingleOrDefault(given => given.StartsWith("the variable 'INCLUDE'=", StringComparison.Ordinal)));

        sees[read[1]] = sees["INCLUDE"];
        Assert.Contains($"{Of(read[1])}={sees["INCLUDE"]}", Given(new HashSet<string>()));
    }

    /// <summary>
    /// The variables a tree's file names are read from it as its build system reads one, wherever on a line: those it gets
    /// by name, and where a package it finds is said to be - of CMake, whatever its text hands a command, never a comment nor
    /// what a command writes, and of a preset's strings the name to the first brace that closes; of MSBuild, the name a <c>$(</c> reads as its expander reads it
    /// (<see cref="CSharpFunctions.PropertyName"/>): the name an index is called of right
    /// after it; none where blanks stand around a name alone, where what is no name follows it - which the expander looks up
    /// as written, finding no property -, of text no name is or begins, or in a registry's place; and the name a call gets
    /// a variable by, its own first argument, one nested in another's arguments in a task's code too; and in a condition, as
    /// MSBuild's condition scanner cuts it - a <c>$(</c> a string leaves never closed read to that string's end, a string an
    /// entity of a double quote quotes read as one - an attribute never closed read as text. Of MSBuild's, each text its
    /// expander is handed is read by the one reader of it, the function table's, alike in a value and in a condition: a
    /// function that reads a variable whatever its arguments names it in both, a call written in a property function's
    /// argument in neither, a comment hands it nothing, a <c>$(</c> never closed hides nothing of the next element's text,
    /// a <c>&lt;</c> in a CDATA section or a <c>&gt;</c> in an attribute's value no tag; each attribute's value is the
    /// text between its own quotes, each entity the character it stands for, one before a condition on the same element
    /// too, and a <c>Condition=</c> and a quote of the other kind in a value are that value's text. Red where a value is
    /// read apart from a condition, where a comment is read, where the file is read as one text, where a value is read
    /// with its entities as written, or where a value ends at a quote of another kind.
    /// </summary>
    [Theory]
    [InlineData("cmake", """
        set(A "$ENV{FIRST}/x;$ENV{Second Part}") # $ENV{COMMENTED} find_package(Commented)
        #[==[ $ENV{COMMENTED} ]] find_package(Commented)
        ]==] if(DEFINED ENV{THIRD} AND NOT DEFINED MYENV{NOT})
        find_package( Boost 1.8 REQUIRED)
        FIND_DEPENDENCY(zlib-ng)
        _find_package ([=[Bracketed]=])
        find_package(${any})
        set(ENV{WRITTEN} "a\"$ENV{FOURTH\(x86\)}")
        unset(ENV{WRITTEN})
        find_library(Z z HINTS ENV FIFTH PATHS "/a b" ENV "SIXTH")
        install(CODE [[ file(WRITE x "$ENV{SEVENTH}") ]])
        message("find_package(Quoted) ${ENV_EIGHTH}" -Da="$ENV{NINTH} b")
        $(NOT) %NOT% ${NOT}
        """, new[] { "FIRST", "Second Part", "THIRD", "Boost_DIR", "zlib-ng_DIR", "Bracketed_DIR", "FOURTH(x86)", "FIFTH", "SIXTH", "SEVENTH", "NINTH" })]
    [InlineData("cmake", """
        {
          "version": 3, "$penv{FIRST}": "$ENV{NOT} $env {NOT} ${NOT} $vendor{NOT} find_package(Not)",
          "configurePresets": [{ "name": "a", "toolchainFile": "$env{SECOND}/\u0024penv{THIRD}", "inherits": ["$env{FOURTH${NOT}}"] }],
          "never": "$env{closed"
        }
        """, new[] { "FIRST", "SECOND", "THIRD", "FOURTH${NOT" })]
    [InlineData("dotnet", """
        <A Condition="'$(First)' == '' and $( second.Contains('x') )">$([System.IO.Path]::Combine($(Third-Part), 'x'))</A>
        <B>$([System.Environment]::GetEnvironmentVariable('FOURTH'))$([System.Environment]::GetEnvironmentVariable( `FIFTH` ))</B>
        <C X="$([System.Environment]::GetEnvironmentVariable(&quot;SIXTH&quot;))" /> System.Environment.GetEnvironmentVariable("SEVENTH")
        <D>$([System.Environment]::GetEnvironmentVariable(''EIGHTH''))</D>
        @(Items) %(Not.Any) %NOT% ENV{NOT} $(1st) find_package(Not)
        <E>$( Root )$(Root )$(Foo bar)$(Registry:HKEY_LOCAL_MACHINE\Software@V)$(_u)$(Foo:Bar)$(Foo!)$(Foo'x')$(Foo+1)$(Foo [0])$(Ninth[0])</E>
        <Code>File.WriteAllText(Path, Environment.GetEnvironmentVariable("TENTH", EnvironmentVariableTarget.Process));</Code>
        """, new[] { "First", "second", "Third-Part", "FOURTH", "FIFTH", "SIXTH", "SEVENTH", "EIGHTH", "_u", "Ninth", "TENTH" })]
    [InlineData("dotnet", """
        <A Condition="'$(First' == '' and &quot;$([System.Environment]::GetEnvironmentVariable(&apos;SECOND&apos;))&quot; != ''">$(Third)</A>
        <B Condition='$(Fourth)'>x</B> <C Condition="never closed $(Fifth)
        """, new[] { "First", "SECOND", "Third", "Fourth", "Fifth" })]
    [InlineData("dotnet", """
        <A Condition="$([MSBuild]::AreFeaturesEnabled('17.10'))">$([MSBuild]::AreFeaturesEnabled('17.11'))</A>
        <B Condition="$([System.IO.Path]::Combine(GetEnvironmentVariable('NOT'), 'a')) != ''">$([System.IO.Path]::Combine(GetEnvironmentVariable('NOTE'), 'a'))</B>
        <!-- $(Commented) $([System.Environment]::GetEnvironmentVariable('COMMENTED')) -->
        <C>$(Open</C><D>$([System.Environment]::GetEnvironmentVariable('AFTER'))$(Last)</D>
        <E Text="x > y $(Quoted)" Condition = '$(Spaced)' />
        <Code><![CDATA[ var a = Environment.GetEnvironmentVariable("CODED") ?? "a < b"; ]]></Code>
        """, new[] { "MSBUILDDISABLEFEATURESFROMVERSION", "MSBUILDDISABLEFEATURESFROMVERSION", "Open", "AFTER", "Last", "Quoted", "Spaced", "CODED" })]
    [InlineData("dotnet", """
        <Exec Command="echo $([System.Environment]::GetEnvironmentVariable(&quot;STAMP&quot;))" Condition="'$(OS)' == 'Windows_NT'" />
        <D Condition="'$(Sixth)' == 'Condition='">y</D> <B Condition='$(Last)'>x</B>
        """, new[] { "STAMP", "OS", "Sixth", "Last" })]
    [InlineData("dart", "$ENV{NOT} $(NOT)", new string[0])]
    public void TheVariablesAFileNames_AreReadAsItsBuildSystemDoes(string type, string text, string[] named)
        => Assert.Equal(named, BuildAdapters.For(type).VariablesNamedIn(text, new MadeVariables()));

    /// <summary>
    /// A function that reads variables of its own whatever it is given names each, in a property and in a task's code alike:
    /// off Windows, what .NET makes a user's folder of, so another <c>HOME</c> starts a build from clean; where MSBuild is
    /// told to take its SDKs from; and what .NET makes the culture of, which a property's casing is done by. Red where a call
    /// of the machine's passes over what it reads of the environment, as it did.
    /// </summary>
    [Fact]
    public void AFunctionThatReadsItsOwnVariables_NamesEachWhateverItIsGiven()
    {
        var made = new MadeVariables();

        Assert.Equal(
            [.. CSharpProjectsTests.FolderVariables, "Given", "MSBuildSDKsPath", .. CSharpProjectsTests.FolderVariables, "AFTER", .. CSharpProjectsTests.CultureVariables, "Cased", .. CSharpProjectsTests.CultureVariables, "Cased"],
            BuildAdapters.For("dotnet").VariablesNamedIn(
                """
                <A Condition="Exists('$([System.Environment]::GetFolderPath(SpecialFolder.LocalApplicationData))/$(Given)')">$([MSBuild]::GetMSBuildSDKsPath())</A>
                <Code>var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + Environment.GetEnvironmentVariable("AFTER");</Code>
                <B>$([System.Globalization.CultureInfo]::CurrentCulture.Name)</B><C>$(Cased.ToLower())$(Cased.Trim())</C>
                """,
                made));
        Assert.Null(made.Settle(_ => [], []).Every);
    }

    /// <summary>
    /// A file of the tree that a project's file imports by another kind of name than those read by themselves is found, to be
    /// read as they are: by the name the import writes past its last separator or wildcard, by each value a property it ends
    /// in is written, in any file read before it or after, and by the argument of a function that answers a path, whatever
    /// folder it looks in; one an SDK holds, a folder's, one of a kind read already and one by a property nothing gives a value
    /// is none. Where nothing tells the name - another function's answer, a wildcard that ends it, a property a list of them
    /// assigns or a build sets, a value of the environment's that names one not read, or any - every variable is read, and the import
    /// is said. Red where such a file is passed over, as each was: what it reads, and gives a property, was then not seen.
    /// </summary>
    /// <param name="text">What the first file of the tree holds.</param>
    /// <param name="then">What the second holds.</param>
    /// <param name="found">The files found, parted by a blank.</param>
    /// <param name="untold">The import whose file nothing tells, as written; none where each is told.</param>
    [Theory]
    [InlineData("<Import Project=\"eng/common.tasks\" />", "", "eng/common.tasks other/COMMON.tasks", null)]
    [InlineData("<Import Project=\"common.tasks\" />", "", "eng/common.tasks eng/my.common.tasks other/COMMON.tasks", null)]
    [InlineData("<Import Project=\"$(Root)\\eng\\My.Common.Tasks\" />", "", "eng/my.common.tasks", null)]
    [InlineData("<Import Project=\"eng\\*.inc\" />", "", "eng/a.inc eng/b.inc", null)]
    [InlineData("<Import Project=\" eng/a.inc ; eng%2fb.inc; \" />", "", "eng/a.inc eng/b.inc", null)]
    [InlineData("<Import Project=\"$(Common)\" />", "<PropertyGroup><Common Condition=\"'$(Common)' == ''\">$(MSBuildThisFileDirectory)eng/$(Name)$(Kind)</Common><Name>a</Name><kind>.inc</kind></PropertyGroup>", "LICENSE.a eng/a eng/a.inc eng/b.inc", null)]
    [InlineData("<PropertyGroup><Common>$([MSBuild]::NormalizePath('$(MSBuildThisFileDirectory)', 'eng', 'a.inc'))</Common></PropertyGroup><Import Project=\"$(Common)\" />", "", "eng/a.inc", null)]
    [InlineData("<Import Project=\"$([MSBuild]::MakeRelative('$(MSBuildThisFileDirectory)', 'eng/a.inc'))\" />", "", "eng/a.inc", null)]
    [InlineData("<Import Project=\"$([System.IO.Path]::GetRelativePath('$(MSBuildThisFileDirectory)', 'eng/b.inc'))\" />", "", "eng/b.inc", null)]
    [InlineData("<Import Project=\"$([System.IO.Path]::Join('eng', 'a.inc'))\" />", "", "eng/a.inc", null)]
    [InlineData("<Import Project=\"$([MSBuild]::EnsureTrailingSlash('eng/a.inc'))\" />", "", "", null)]
    [InlineData("<Import Project=\"$([MSBuild]::GetDirectoryNameOfFileAbove('$(MSBuildThisFileDirectory)', 'a.inc'))\" />", "", "", null)]
    [InlineData("<Import Project=\"$([System.IO.Path]::GetDirectoryName('eng/a.inc'))\" />", "", "", null)]
    [InlineData("<Import Project=\"$([MSBuild]::GetPathOfFileAbove('a.inc', '$(MSBuildThisFileDirectory)../'))\" /><Import Project=\"$([System.IO.Path]::Combine('eng', $(Last)))\" />", "<PropertyGroup><Last>b.inc</Last></PropertyGroup>", "eng/a.inc eng/b.inc", null)]
    [InlineData("<PropertyGroup><Root>$( [MSBuild]::NormalizeDirectory('$(MSBuildThisFileDirectory)..') )</Root></PropertyGroup><Import Project=\"$(Root)$(Last)\" /><Import Project=\"$([System.IO.Path]::GetFullPath('eng/b.inc', $(Root)))\" />", "<PropertyGroup><Last>a.inc</Last></PropertyGroup>", "eng/a.inc eng/b.inc", null)]
    [InlineData("<Import Project=\"a.inc\" Sdk=\"Acme.Sdk\" /><Import Project=\"eng/\" /><Import Project=\"$(None)\" /><Import Project=\"eng/common.props\" /><Import Project=\"eng/none.inc\" />", "", "", null)]
    [InlineData("<Import Project=\"$([System.IO.File]::ReadAllText('a.txt'))\" />", "", "", "$([System.IO.File]::ReadAllText('a.txt'))")]
    [InlineData("<Import Project=\"$([System.IO.Path]::GetFullPath('eng/a.inc').Trim())\" />", "", "", "$([System.IO.Path]::GetFullPath('eng/a.inc').Trim())")]
    [InlineData("<Import Project=\"eng\\*\" />", "", "", "eng\\*")]
    [InlineData("<Import Project=\"$(Common)\" />", "<PropertyGroup><Common>eng/a.inc</Common></PropertyGroup><MSBuild Projects=\"a.proj\" Properties=\"Common=b\" />", "eng/a.inc", "$(Common)")]
    [InlineData("<Import Project=\"$(Common)\" />", "<PropertyGroup><Common>eng/a.inc</Common></PropertyGroup><Target Name=\"T\"><Find><Output TaskParameter=\"X\" PropertyName=\"common\" /><Output TaskParameter=\"X\" PropertyName=\"%(Y.Identity)\" /></Find></Target>", "eng/a.inc", null)]
    [InlineData("<Import Project=\"$(MSBuildToolsPath)\" />", "", "", "$(MSBuildToolsPath)")]
    [InlineData("<Import Project=\"eng/$(Configuration)\" />", "", "", "eng/$(Configuration)")]
    [InlineData("<Import Project=\"eng/$(SolutionName)\" />", "", "", "eng/$(SolutionName)")]
    [InlineData("<Import Project=\"$(GIVEN)\" />", "", "", "$(GIVEN)")]
    [InlineData("<Import Project=\"$(ANY)\" />", "", "", "$(ANY)")]
    public void AFileImportedByAnotherKindOfName_IsFoundByWhatItsNameEndsIn_OrTheImportIsOfEveryVariable(string text, string then, string found, string? untold)
    {
        var adapter = BuildAdapters.For("dotnet");
        var made = adapter.NoReads();
        var taken = new List<string>();

        made.Imports.Among(
            ["a.props", "eng/common.tasks", "other/COMMON.tasks", "eng/my.common.tasks", "eng/a.inc", "eng/b.inc", "eng/a", "LICENSE.a", "eng/common.props"],
            adapter.DefinitionKinds!.Names);

        foreach (var (file, holds) in new[] { ("a.props", text), ("b.props", then) })
        {
            made.In(file, Path.GetFullPath(file));
            _ = adapter.VariablesNamedIn($"<Project>{holds}</Project>", made);

            while (made.Imports.Take(out var path))
            {
                taken.Add(path);
            }
        }

        var settled = made.Settle(name => name switch { "GIVEN" => ["none.inc; eng/a.inc"], "ANY" => ["eng/*"], _ => [] }, []);

        Assert.Equal(found, string.Join(' ', taken.Order(StringComparer.Ordinal)));
        Assert.Equal(untold is null ? null : $"'<Import Project=\"{untold}\" />' in 'a.props'", settled.Every);
    }

    /// <summary>
    /// The file a task says its code is in is found among the tree's, to be read as that code: by the name <c>Source</c>
    /// writes, its own file's place among what it is made of, and by each value a property it ends in is written, as an
    /// import's is; only a task's body says one. Where no file of the tree is it, where it is of a kind read as a project's
    /// file is, and where nothing tells its name, every variable is read, and the task is said. Red where the file is passed
    /// over, as it was: its reads were neither recorded nor said.
    /// </summary>
    /// <param name="source">What the first file of the tree says each task's code is in, parted by a blank.</param>
    /// <param name="then">What the second holds.</param>
    /// <param name="found">The files found, parted by a blank.</param>
    /// <param name="untold">The one of them nothing tells, as written; none where each is told.</param>
    [Theory]
    [InlineData("eng/Stamp.cs", "", "eng/Stamp.cs", null)]
    [InlineData("$(MSBuildThisFileDirectory)eng\\stamp.vb", "", "eng/Stamp.vb", null)]
    [InlineData("eng/Stamp.cs ./eng/Stamp.cs", "", "eng/Stamp.cs", null)]
    [InlineData("$(Root)Stamp.cs eng/Stamp.cs", "", "eng/MyStamp.cs eng/Stamp.cs", null)]
    [InlineData("$(Stamps)", "<PropertyGroup><Stamps>eng/Stamp.cs</Stamps></PropertyGroup>", "eng/Stamp.cs", null)]
    [InlineData("", "<PropertyGroup><Stamps>eng/Stamp.cs</Stamps></PropertyGroup><Code Source=\"eng/Stamp.cs\" />", "", null)]
    [InlineData("eng/Stamp.cs ../Stamps/Other.cs", "", "eng/Stamp.cs", "../Stamps/Other.cs")]
    [InlineData("eng/common.props", "", "", "eng/common.props")]
    [InlineData("$([System.IO.File]::ReadAllText('a.txt'))", "", "", "$([System.IO.File]::ReadAllText('a.txt'))")]
    [InlineData("$(Stamps)", "<PropertyGroup><Stamps>eng/Stamp.cs</Stamps></PropertyGroup><MSBuild Projects=\"a.proj\" Properties=\"Stamps=b\" />", "eng/Stamp.cs", "$(Stamps)")]
    [InlineData("$(GIVEN)", "", "", "$(GIVEN)")]
    public void TheFileATasksCodeIsIn_IsFoundByItsName_OrTheTaskIsOfEveryVariable(string source, string then, string found, string? untold)
    {
        var adapter = BuildAdapters.For("dotnet");
        var made = adapter.NoReads();
        var taken = new List<string>();
        var tasks = string.Concat(source.Split(' ').Select(name => $"<UsingTask TaskName=\"Stamp\" TaskFactory=\"RoslynCodeTaskFactory\"><Task><Code Type=\"Class\" Source=\"{name}\" /></Task></UsingTask>"));

        made.Among(["a.props", "eng/Stamp.cs", "eng/Stamp.vb", "eng/MyStamp.cs", "eng/common.props"], adapter.DefinitionKinds!.Names);

        foreach (var (file, holds) in new[] { ("a.props", tasks), ("b.props", then) })
        {
            made.In(file, Path.GetFullPath(file));
            _ = adapter.VariablesNamedIn($"<Project>{holds}</Project>", made);

            while (made.Take(out var path))
            {
                taken.Add(path);
            }
        }

        var settled = made.Settle(name => name == "GIVEN" ? ["eng/Stamp.cs"] : [], []);

        Assert.Equal(found, string.Join(' ', taken.Order(StringComparer.Ordinal)));
        Assert.Equal(untold is null ? null : $"'<Code Source=\"{untold}\" />' in 'a.props'", settled.Every);
    }

    /// <summary>
    /// The file a task's code is in is read as that code whole, as the factory reads it: each call is its own wherever it
    /// stands, past what a project's file would be read by - a tag, a comment, a <c>$(</c> - and a string of its names the
    /// text it writes, no property and no escape of MSBuild's in it made. Red where it is read as a file MSBuild loads, or as
    /// code MSBuild's expander is handed.
    /// </summary>
    [Fact]
    public void TheFileATasksCodeIsIn_IsReadAsTheCodeItHolds()
    {
        var adapter = BuildAdapters.For("dotnet");
        var made = adapter.NoReads();

        made.Among(["Stamp.cs"], adapter.DefinitionKinds!.Names);
        made.In("a.props");
        Assert.Empty(adapter.VariablesNamedIn("<Project><UsingTask><Task><Code Source=\"Stamp.cs\" /></Task></UsingTask></Project>", made));
        Assert.True(made.Take(out var path));
        made.In(path);

        Assert.Equal(
            ["FIRST", "$(Prefix)%41", "SECOND", "THIRD"],
            adapter.VariablesNamedIn(
                """
                // It isn't a < b: Properties="Prefix=1", $(Unread) or <!-- an import -->.
                class Stamp : Task<string> { string First => "$(" + Environment.GetEnvironmentVariable("FIRST") + ")"; }
                string Second = Environment.GetEnvironmentVariable("$(Prefix)%41") + Environment.ExpandEnvironmentVariables("%SECOND%") + Interaction.Environ("THIRD");
                """,
                made));
        Assert.Null(made.Settle(_ => [], []).Every);

        _ = adapter.VariablesNamedIn("Environment.GetEnvironmentVariable(Name)", made);

        Assert.Equal("'GetEnvironmentVariable(Name)' in 'Stamp.cs'", made.Settle(_ => [], []).Every);
    }

    /// <summary>
    /// An import whose file nothing the toolset says tells is of every variable as it is read, whatever else reads by a made
    /// name: no <c>dotnet</c> is looked for, so none of its files is read, for what would change nothing. Red where such an
    /// import only has what its name is made of asked, as it did: the whole toolset was then read.
    /// </summary>
    /// <param name="project">What the import names.</param>
    [Theory]
    [InlineData("eng/*")]
    [InlineData("$([System.IO.File]::ReadAllText('a.txt'))")]
    [InlineData("$(MSBuildToolsPath)")]
    public void AnImportNothingTells_IsOfEveryVariable_WithNothingOfTheToolsetReadForIt(string project)
    {
        var config = new HarnessConfig { Projects = [new ProjectConfig { Name = "main", Type = "dotnet", Path = "App.slnx" }], BuildConfigs = { ["shipped"] = new BuildConfiguration() }, Toolchains = { ["any"] = new ToolchainConfig() } };
        var variant = VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "shipped", Toolchain = "any" }, PlatformNames.Linux);
        var made = new MadeVariables();

        made.In("a.props");
        _ = BuildAdapters.For("dotnet").VariablesNamedIn($"<Project><A>$([System.Environment]::GetEnvironmentVariable($(Prefix)_HOME))</A><Import Project=\"{project}\" /></Project>", made);

        var given = BuildAdapters.For("dotnet").GivenUnkept(
            config, new BuildRequest("a", "tree", config.Projects[0], variant, "linux", 1, "run"), new Dictionary<string, string?> { ["MY"] = "so" }, new HashSet<string>(), made, new HarnessFactory().FileSystem, Unasked).Unkept;

        Assert.Contains(Of("MY"), given.Keys);
        Assert.Contains($"every variable its files read by '<Import Project=\"{project}\" />' in 'a.props'", given.Keys);
    }

    /// <summary>
    /// An ordinary project - a console's, a web's, a test's, one of several frameworks, one of the old style that imports C#'s
    /// targets from the toolset's folder, a tree whose <c>Directory.Build.props</c> imports the one above it, one whose
    /// packages' versions <c>Directory.Packages.props</c> keeps, a solution of either format, and Visual Basic's, which imports
    /// namespaces by an item of that name - reads no variable by a name it makes: none is of every variable, and nothing of the
    /// toolset's or of a package's files is read or listed for it, though a <c>dotnet</c> with its SDK is on the PATH and a
    /// restore wrote what its packages give. Red where the toolset's files are read for a tree that asks nothing of them, and
    /// where an import that ends in a written name is followed into the property before it: each old-style project was then
    /// of every variable.
    /// </summary>
    /// <param name="path">The project the build is of.</param>
    /// <param name="files">Each file of the tree, its path and then its text.</param>
    [Theory]
    [MemberData(nameof(OrdinaryTrees))]
    public void AnOrdinaryProject_IsOfNoEveryVariable_WithNothingOfTheToolsetOrOfAPackageRead(string path, string[] files)
    {
        using var temp = new TempDirectory();
        var project = new ProjectConfig { Name = "main", Type = "dotnet", Path = path };
        var config = new HarnessConfig { Projects = [project], BuildConfigs = { ["shipped"] = new BuildConfiguration() }, Toolchains = { ["any"] = new ToolchainConfig() } };
        var variant = VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "shipped", Toolchain = "any" }, PlatformNames.Linux);
        var request = new BuildRequest("a", temp.Combine("tree"), project, variant, "linux", 1, "run") { BuildDirectory = temp.Combine("built") };
        var sees = new Dictionary<string, string?>(StringComparer.Ordinal) { ["MY_HOME"] = "so", ["PATH"] = Toolset(temp) };
        var adapter = BuildAdapters.For("dotnet");
        var made = adapter.NoReads();
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tree = files.Chunk(2).ToList();

        temp.WriteFile(Path.Combine("packages", "acme", "1.0.0", "build", "acme.props"), "<Project><PropertyGroup><Prefix>MY</Prefix></PropertyGroup></Project>");

        var fileSystem = new ReadsBelow(new HarnessFactory().FileSystem, [temp.Combine("dotnet"), temp.Combine("packages")]);

        made.Imports.Among(tree.Select(file => file[0]), adapter.DefinitionKinds!.Names);

        foreach (var file in tree)
        {
            var full = temp.Combine(["tree", .. file[0].Split('/')]);

            temp.WriteFile(Path.Combine(["tree", .. file[0].Split('/')]), file[1]);
            made.In(file[0], full);
            named.UnionWith(adapter.VariablesNamedIn(file[1], made));
            Restored(temp, file[0], "acme/1.0.0/build/acme.props");
        }

        var given = adapter.GivenUnkept(config, request, sees, named, made, fileSystem, Starts(sees)).Unkept;

        Assert.DoesNotContain(given.Keys, name => name.StartsWith("every variable ", StringComparison.Ordinal));
        Assert.Empty(fileSystem.Below);
    }

    /// <summary>The trees of <see cref="AnOrdinaryProject_IsOfNoEveryVariable_WithNothingOfTheToolsetOrOfAPackageRead"/>, as .NET's templates write them.</summary>
    public static TheoryData<string, string[]> OrdinaryTrees()
    {
        const string Program = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <OutputType>Exe</OutputType>\n    <TargetFramework>net10.0</TargetFramework>\n    <ImplicitUsings>enable</ImplicitUsings>\n    <Nullable>enable</Nullable>\n  </PropertyGroup>\n</Project>\n";
        const string Test = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n    <IsPackable>false</IsPackable>\n  </PropertyGroup>\n  <ItemGroup>\n    <PackageReference Include=\"coverlet.collector\" Version=\"6.0.4\" />\n    <PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"17.14.1\" />\n    <PackageReference Include=\"xunit\" Version=\"2.9.3\" />\n    <PackageReference Include=\"xunit.runner.visualstudio\" Version=\"3.1.4\" />\n  </ItemGroup>\n  <ItemGroup>\n    <Using Include=\"Xunit\" />\n  </ItemGroup>\n  <ItemGroup>\n    <ProjectReference Include=\"..\\..\\src\\App\\App.csproj\" />\n  </ItemGroup>\n</Project>\n";
        const string Solution = "\r\nMicrosoft Visual Studio Solution File, Format Version 12.00\r\n# Visual Studio Version 17\r\nVisualStudioVersion = 17.0.31903.59\r\nMinimumVisualStudioVersion = 10.0.40219.1\r\n"
            + "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"App\", \"src\\App\\App.csproj\", \"{2C2F7B1E-5B8E-4A55-9E4B-0C3A2D7F1A10}\"\r\nEndProject\r\n"
            + "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"App.Tests\", \"tests\\App.Tests\\App.Tests.csproj\", \"{6A1E0F3B-7C1D-4E2F-8A9B-1D2E3F4A5B60}\"\r\nEndProject\r\n"
            + "Global\r\n\tGlobalSection(SolutionConfigurationPlatforms) = preSolution\r\n\t\tDebug|Any CPU = Debug|Any CPU\r\n\t\tRelease|Any CPU = Release|Any CPU\r\n\tEndGlobalSection\r\n"
            + "\tGlobalSection(ProjectConfigurationPlatforms) = postSolution\r\n\t\t{2C2F7B1E-5B8E-4A55-9E4B-0C3A2D7F1A10}.Debug|Any CPU.ActiveCfg = Debug|Any CPU\r\n\t\t{2C2F7B1E-5B8E-4A55-9E4B-0C3A2D7F1A10}.Debug|Any CPU.Build.0 = Debug|Any CPU\r\n"
            + "\t\t{2C2F7B1E-5B8E-4A55-9E4B-0C3A2D7F1A10}.Release|Any CPU.ActiveCfg = Release|Any CPU\r\n\t\t{2C2F7B1E-5B8E-4A55-9E4B-0C3A2D7F1A10}.Release|Any CPU.Build.0 = Release|Any CPU\r\n"
            + "\t\t{6A1E0F3B-7C1D-4E2F-8A9B-1D2E3F4A5B60}.Debug|Any CPU.ActiveCfg = Debug|Any CPU\r\n\t\t{6A1E0F3B-7C1D-4E2F-8A9B-1D2E3F4A5B60}.Debug|Any CPU.Build.0 = Debug|Any CPU\r\n"
            + "\t\t{6A1E0F3B-7C1D-4E2F-8A9B-1D2E3F4A5B60}.Release|Any CPU.ActiveCfg = Release|Any CPU\r\n\t\t{6A1E0F3B-7C1D-4E2F-8A9B-1D2E3F4A5B60}.Release|Any CPU.Build.0 = Release|Any CPU\r\n\tEndGlobalSection\r\nEndGlobal\r\n";

        return new()
        {
            { "App.csproj", ["App.csproj", Program] },
            {
                "App.csproj",
                ["App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk.Web\">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n    <Nullable>enable</Nullable>\n    <ImplicitUsings>enable</ImplicitUsings>\n  </PropertyGroup>\n  <ItemGroup>\n    <PackageReference Include=\"Microsoft.AspNetCore.OpenApi\" Version=\"10.0.0\" />\n  </ItemGroup>\n</Project>\n"]
            },
            { "tests/App.Tests/App.Tests.csproj", ["src/App/App.csproj", Program, "tests/App.Tests/App.Tests.csproj", Test] },
            {
                "App.csproj",
                ["App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFrameworks>net8.0;net10.0</TargetFrameworks>\n  </PropertyGroup>\n  <ItemGroup Condition=\"'$(TargetFramework)' == 'net8.0'\">\n    <PackageReference Include=\"System.Text.Json\" Version=\"8.0.5\" />\n  </ItemGroup>\n</Project>\n"]
            },
            {
                "App.csproj",
                ["App.csproj", "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Project ToolsVersion=\"15.0\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">\n  <Import Project=\"$(MSBuildExtensionsPath)\\$(MSBuildToolsVersion)\\Microsoft.Common.props\" Condition=\"Exists('$(MSBuildExtensionsPath)\\$(MSBuildToolsVersion)\\Microsoft.Common.props')\" />\n  <PropertyGroup>\n    <Configuration Condition=\" '$(Configuration)' == '' \">Debug</Configuration>\n    <Platform Condition=\" '$(Platform)' == '' \">AnyCPU</Platform>\n    <OutputType>Exe</OutputType>\n    <RootNamespace>App</RootNamespace>\n    <AssemblyName>App</AssemblyName>\n    <TargetFrameworkVersion>v4.8</TargetFrameworkVersion>\n  </PropertyGroup>\n  <PropertyGroup Condition=\" '$(Configuration)|$(Platform)' == 'Debug|AnyCPU' \">\n    <OutputPath>bin\\Debug\\</OutputPath>\n  </PropertyGroup>\n  <ItemGroup>\n    <Reference Include=\"System\" />\n    <Compile Include=\"Program.cs\" />\n  </ItemGroup>\n  <Import Project=\"$(MSBuildToolsPath)\\Microsoft.CSharp.targets\" />\n</Project>\n"]
            },
            {
                "src/App/App.csproj",
                [
                    "Directory.Build.props", "<Project>\n  <PropertyGroup>\n    <LangVersion>latest</LangVersion>\n  </PropertyGroup>\n</Project>\n",
                    "src/Directory.Build.props", "<Project>\n  <Import Project=\"$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))\" />\n  <PropertyGroup>\n    <Nullable>enable</Nullable>\n  </PropertyGroup>\n</Project>\n",
                    "src/App/App.csproj", Program,
                ]
            },
            {
                "tests/App.Tests/App.Tests.csproj",
                [
                    "Directory.Packages.props", "<Project>\n  <PropertyGroup>\n    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>\n  </PropertyGroup>\n  <ItemGroup>\n    <PackageVersion Include=\"xunit\" Version=\"2.9.3\" />\n  </ItemGroup>\n</Project>\n",
                    "src/App/App.csproj", Program,
                    "tests/App.Tests/App.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n  </PropertyGroup>\n  <ItemGroup>\n    <PackageReference Include=\"xunit\" />\n  </ItemGroup>\n</Project>\n",
                ]
            },
            { "App.sln", ["App.sln", Solution, "src/App/App.csproj", Program, "tests/App.Tests/App.Tests.csproj", Test] },
            {
                "App.slnx",
                ["App.slnx", "<Solution>\n  <Folder Name=\"/src/\">\n    <Project Path=\"src/App/App.csproj\" />\n  </Folder>\n  <Folder Name=\"/tests/\">\n    <Project Path=\"tests/App.Tests/App.Tests.csproj\" />\n  </Folder>\n</Solution>\n", "src/App/App.csproj", Program, "tests/App.Tests/App.Tests.csproj", Test]
            },
            {
                "App.vbproj",
                ["App.vbproj", "<Project Sdk=\"Microsoft.NET.Sdk\">\n\n  <PropertyGroup>\n    <OutputType>Exe</OutputType>\n    <RootNamespace>App</RootNamespace>\n    <TargetFramework>net10.0</TargetFramework>\n  </PropertyGroup>\n\n  <ItemGroup>\n    <Import Include=\"System.Data\" />\n  </ItemGroup>\n\n</Project>\n"]
            },
        };
    }

    /// <summary>A file system that keeps each path below one of some folders that is read or listed, those folders as written and as their links lead.</summary>
    private sealed class ReadsBelow : PassThroughFileSystem
    {
        /// <summary>The folders, each with the separator that ends it.</summary>
        private readonly List<string> _folders = [];

        /// <summary>Keeps what is read below <paramref name="folders"/> of <paramref name="inner"/>.</summary>
        public ReadsBelow(IFileSystem inner, IEnumerable<string> folders)
            : base(inner)
        {
            foreach (var folder in folders)
            {
                _folders.Add(Path.GetFullPath(folder) + Path.DirectorySeparatorChar);
                _folders.Add(Path.GetFullPath(inner.ResolveLinks(folder)) + Path.DirectorySeparatorChar);
            }
        }

        /// <summary>Each path read or listed below one of the folders, in order.</summary>
        public List<string> Below { get; } = [];

        public override Stream OpenRead(string path) => base.OpenRead(Seen(path));

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive) => base.EnumerateFiles(Seen(path), recursive);

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive, Action<string> hidden) => base.EnumerateFiles(Seen(path), recursive, hidden);

        public override IEnumerable<string> EnumerateReachableFiles(string path, Action<string, Exception> unread) => base.EnumerateReachableFiles(Seen(path), unread);

        public override IEnumerable<string> EnumerateDirectories(string path) => base.EnumerateDirectories(Seen(path));

        /// <summary>Keeps <paramref name="path"/> where it is below one of the folders; answers it.</summary>
        private string Seen(string path)
        {
            var full = Path.GetFullPath(path);

            if (_folders.Exists(folder => full.StartsWith(folder, PathCase.Compared)))
            {
                Below.Add(path);
            }

            return path;
        }
    }

    /// <summary>
    /// The files a tree's files import by another kind of name are found in work linear in the imports and in the files of the
    /// tree, each importing the next here by the value of a property, each kept but once; and in those of a line of properties
    /// each made of the next, read before the import that ends in the first, however long it is. Red where each is looked for
    /// among all the files again, or each value gone through again for each import that ends in it, and where a line of them
    /// is followed but some of its way.
    /// </summary>
    [Fact]
    public void TheFilesImportedByAnotherKindOfName_AreFoundInWorkLinearInThem()
    {
        var found = 0;

        LinearWork.Holds(
            size => () =>
            {
                var adapter = BuildAdapters.For("dotnet");
                var made = adapter.NoReads();

                made.Imports.Among(Enumerable.Range(0, size + 1).Select(at => $"eng/a{at:D4}.inc"), adapter.DefinitionKinds!.Names);
                _ = adapter.VariablesNamedIn("<Project><PropertyGroup><Next>eng/a0000.inc</Next></PropertyGroup><Import Project=\"$(Next)\" /></Project>", made);

                for (found = 0; made.Imports.Take(out _); found++)
                {
                    _ = adapter.VariablesNamedIn($"<Project><PropertyGroup><Next>eng/a{found + 1:D4}.inc</Next></PropertyGroup><Import Project=\"$(Next)\" /></Project>", made);
                }
            },
            10,
            "finding the files imported by another kind of name");

        Assert.Equal(31, found);

        LinearWork.Holds(
            size => () =>
            {
                var adapter = BuildAdapters.For("dotnet");
                var made = adapter.NoReads();

                made.Among([.. Enumerable.Range(0, size).Select(at => $"eng/a{at:D4}.cs")], adapter.DefinitionKinds!.Names);
                _ = adapter.VariablesNamedIn($"<Project><UsingTask>{string.Concat(Enumerable.Range(0, size).Select(at => $"<Task><Code Source=\"eng/a{at:D4}.cs\" /><Code Source=\"a{at:D4}.cs\" /></Task>"))}</UsingTask></Project>", made);

                for (found = 0; made.Take(out _); found++)
                {
                }

                Assert.Equal(size, found);
                Assert.Null(made.Settle(_ => [], []).Every);
            },
            30,
            "finding the files tasks' code is in");

        string? named = null;

        LinearWork.Holds(
            size => () =>
            {
                var adapter = BuildAdapters.For("dotnet");
                var made = adapter.NoReads();

                made.Imports.Among(["eng/a.inc"], adapter.DefinitionKinds!.Names);
                _ = adapter.VariablesNamedIn(
                    $"<Project><PropertyGroup>{string.Concat(Enumerable.Range(10_000, size).Select(at => $"<P{at}>$(P{at + 1})</P{at}>"))}<P{10_000 + size}>eng/a.inc</P{10_000 + size}></PropertyGroup><Import Project=\"$(P10000)\" /></Project>",
                    made);
                made.Imports.Take(out named);
            },
            10_000,
            "following the properties an import's name ends in");

        Assert.Equal("eng/a.inc", named);
    }

    /// <summary>
    /// A read of the environment whose variable a file's text does not tell is never passed over. Its variable is named
    /// where it can be read: each a text it expands names between two <c>%</c>, and each its name can come to by the values
    /// the tree's files give the properties it is made of, in whatever file and under whatever condition, by each value the
    /// environment gives one, by its name in any letter case where the system tells two apart too, by its own value before,
    /// and by none. Where it cannot - every variable read, a property no file of the tree
    /// defines, one given a property function's answer, an element, a task's output or a value by a list of
    /// properties or the build's arguments, a task's code's own value - every variable the build is given is recorded, a
    /// secret-looking one as any other, but PATH, and the read is said; one a file names by its properties' values stays so
    /// beside a read of every variable. A task's code reads what its calls write: a string whole, by the properties MSBuild
    /// puts in it before the code is compiled, as it is written and with each <c>%XX</c> the character it escapes; any other
    /// argument, a string's escape, a call whose close cannot be told and the function handed on by its name, as in a command
    /// too, are of every variable; any other text that only names it reads none; where the body is handed on as written, a <c>$(</c> in it is the code's own; and Visual Basic's
    /// <c>Environ</c> is read so in a task's body, and in no other text, whose word it can be. Red where a read of the
    /// whole is dropped, as any of them was, and where a variable's name is why it is left out.
    /// </summary>
    /// <param name="first">What the first file of the tree holds.</param>
    /// <param name="second">What the second holds.</param>
    /// <param name="recorded">The variables recorded; all that can be where every one is.</param>
    /// <param name="every">The read that is of every variable, as it is said; none where each is named.</param>
    [Theory]
    [InlineData("<A>$([System.Environment]::ExpandEnvironmentVariables('%MY_HOME%/x;%Other%'))</A>", "", "MY_HOME|Other", null)]
    [InlineData("<A>$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME'))</A>", "<PropertyGroup><Prefix>MY</Prefix></PropertyGroup>", "MY_HOME|_HOME", null)]
    [InlineData("<A>$([System.Environment]::GetEnvironmentVariable($(Prefix)_HOME))</A>", "<PropertyGroup><Prefix Condition=\"'a' == 'b'\">my</Prefix></PropertyGroup><T><PropertyGroup><prefix><![CDATA[YOURS]]></prefix></PropertyGroup></T>", "MY_HOME|YOURS_HOME|_HOME", null)]
    [InlineData("<PropertyGroup><First>M</First><Prefix>$(First)Y</Prefix></PropertyGroup>", "<A Condition=\"$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME')) != ''\" />", "MY_HOME|_HOME", null)]
    [InlineData("<A>$([System.Environment]::ExpandEnvironmentVariables('%25%$(Prefix)_HOME%/x'))</A>", "<PropertyGroup><Prefix>MY</Prefix></PropertyGroup>", "MY_HOME|_HOME", null)]
    [InlineData("<A>$([System.Environment]::ExpandEnvironmentVariables($(Found)))</A>", "<PropertyGroup><Found>$(Root)/%Other%</Found><Root>a</Root></PropertyGroup>", "Other", null)]
    [InlineData("<A>$([System.Environment]::GetEnvironmentVariable('$(Given)_HOME'))</A>", "<PropertyGroup><Given>MY</Given></PropertyGroup>", "Given|MY_HOME|YOURS_HOME|_HOME", null)]
    [InlineData("<A>$([System.Environment]::GetEnvironmentVariable('$(OtherCase)_HOME'))</A>", "<PropertyGroup><OtherCase>MY</OtherCase></PropertyGroup>", "MY_HOME|OTHERCASE|YOURS_HOME|_HOME", null)]
    [InlineData("<A>$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME'))</A>", "<!DOCTYPE Project [ <!ENTITY unread \"OUR\"> ]><Project><PropertyGroup><Prefix>MY</Prefix></PropertyGroup></Project>", "MY_HOME|_HOME", null)]
    [InlineData("<A>$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME'))</A>", "<PropertyGroup><Bell>&#7;</Bell><Prefix>MY</Prefix></PropertyGroup>", "MY_HOME|_HOME", null)]
    [InlineData("<A>$([System.Environment]::GetEnvironmentVariable(''))$([System.Environment]::GetEnvironmentVariable(null))</A>", "<Code>Environment.ExpandEnvironmentVariables(\"%Other%\") + Environment.GetEnvironmentVariable(@\"MY_HOME\");</Code>", "MY_HOME|Other", null)]
    [InlineData("<A>$([System.Environment]::GetEnvironmentVariable('$(Prefix)_TOKEN'))</A>", "<PropertyGroup><Prefix>DEPLOY</Prefix></PropertyGroup>", "DEPLOY_TOKEN", null)]
    [InlineData("<A>$([System.Environment]::GetEnvironmentVariable('$(Prefix)_TOKEN'))</A>", "<PropertyGroup><Prefix>DEPLOY</Prefix></PropertyGroup><B>$([System.Environment]::GetEnvironmentVariables())</B>", "*", "'$([System.Environment]::GetEnvironmentVariables())' in '2.props'")]
    [InlineData("<A>$([System.Environment]::GetEnvironmentVariables())</A>", "", "*", "'$([System.Environment]::GetEnvironmentVariables())' in '1.props'")]
    [InlineData("<A Condition=\"$([System.Environment]::GetEnvironmentVariables().Count) != 1\" />", "", "*", "'$([System.Environment]::GetEnvironmentVariables().Count)' in '1.props'")]
    [InlineData("<A>$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME'))</A>", "", "*", "'$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME'))' in '1.props'")]
    [InlineData("<PropertyGroup><Prefix>MY</Prefix><Prefix>$(A.Trim())</Prefix></PropertyGroup>", "<A>$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME'))</A>", "*", "'$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME'))' in '2.props'")]
    [InlineData("<PropertyGroup><Prefix><X>MY</X></Prefix></PropertyGroup>", "<A>$([System.Environment]::GetEnvironmentVariable($(Prefix)))</A>", "*", "'$([System.Environment]::GetEnvironmentVariable($(Prefix)))' in '2.props'")]
    [InlineData("<PropertyGroup><Prefix>$(Again)</Prefix><Again>M$(Prefix)</Again><Again>$(Again)Y</Again></PropertyGroup>", "<A>$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME'))</A>", "MY_HOME|_HOME", null)]
    [InlineData("<PropertyGroup><Prefix>$(Again)</Prefix><Again>M$(Prefix)$(Unknown)</Again></PropertyGroup>", "<A>$([System.Environment]::GetEnvironmentVariable($(Prefix)))</A>", "*", "'$([System.Environment]::GetEnvironmentVariable($(Prefix)))' in '2.props'")]
    [InlineData("<PropertyGroup><Prefix>MY</Prefix></PropertyGroup><Output TaskParameter=\"X\" PropertyName=\"prefix\" />", "<Target Name=\"T\"><A>$([System.Environment]::GetEnvironmentVariable($(Prefix)))</A></Target>", "*", "'$([System.Environment]::GetEnvironmentVariable($(Prefix)))' in '2.props'")]
    [InlineData("<PropertyGroup><Prefix>MY</Prefix></PropertyGroup><MSBuild Properties=\"A=1; Prefix =2\" />", "<A>$([System.Environment]::GetEnvironmentVariable($(Prefix)))</A>", "*", "'$([System.Environment]::GetEnvironmentVariable($(Prefix)))' in '2.props'")]
    [InlineData("<PropertyGroup><Prefix>MY</Prefix></PropertyGroup><Output TaskParameter=\"X\" PropertyName=\"$(Name)\" />", "<Target Name=\"T\"><A>$([System.Environment]::GetEnvironmentVariable($(Prefix)))</A></Target>", "*", "'$([System.Environment]::GetEnvironmentVariable($(Prefix)))' in '2.props'")]
    [InlineData("<PropertyGroup><Prefix>MY</Prefix></PropertyGroup><MSBuild Properties=\"A=1;$(Which) =2\" />", "<A>$([System.Environment]::GetEnvironmentVariable($(Prefix)))</A>", "*", "'$([System.Environment]::GetEnvironmentVariable($(Prefix)))' in '2.props'")]
    [InlineData("<PropertyGroup><Prefix>MY</Prefix></PropertyGroup><MSBuild Properties=\"%(Pair.Identity)=%(Pair.Value)\" />", "<A>$([System.Environment]::GetEnvironmentVariable($(Prefix)))</A>", "*", "'$([System.Environment]::GetEnvironmentVariable($(Prefix)))' in '2.props'")]
    [InlineData("<PropertyGroup><Prefix>MY</Prefix></PropertyGroup><MSBuild Properties=\"$(Which.Replace('a=', 'b'))-fix=2\" />", "<A>$([System.Environment]::GetEnvironmentVariable($(Prefix)))</A>", "*", "'$([System.Environment]::GetEnvironmentVariable($(Prefix)))' in '2.props'")]
    [InlineData("<PropertyGroup><Prefix>MY</Prefix></PropertyGroup><MSBuild Properties=\"$(Which);A=1\" /><Code>if (Of(b)==1) { c = (a)=>$(Which); }</Code>", "<A>$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME'))</A>", "MY_HOME|_HOME", null)]
    [InlineData("<A>$([System.Environment]::GetEnvironmentVariable('%(Identity)_HOME'))</A>", "", "*", "'$([System.Environment]::GetEnvironmentVariable('%(Identity)_HOME'))' in '1.props'")]
    [InlineData("<T><PropertyGroup><Prefix>@(Names)</Prefix></PropertyGroup></T>", "<A>$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME'))</A>", "*", "'$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME'))' in '2.props'")]
    [InlineData("<PropertyGroup><Chosen>MY</Chosen></PropertyGroup>", "<A>$([System.Environment]::GetEnvironmentVariable($(Chosen)))</A>", "*", "'$([System.Environment]::GetEnvironmentVariable($(Chosen)))' in '2.props'")]
    [InlineData("<A>$([System.Environment]::GetEnvironmentVariable($([System.Environment]::GetEnvironmentVariable('Other'))))</A>", "", "*", "'$([System.Environment]::GetEnvironmentVariable($([System.Environment]::GetEnvironmentVariable('Other'))))' in '1.props'")]
    [InlineData("<Code><![CDATA[ var a = Environment.GetEnvironmentVariable(name, b); ]]></Code>", "", "*", "'GetEnvironmentVariable(name, b)' in '1.props'")]
    [InlineData("<Code>Environment.GetEnvironmentVariable(\"MY\" + \"_HOME\")</Code>", "", "*", "'GetEnvironmentVariable(\"MY\" + \"_HOME\")' in '1.props'")]
    [InlineData("<Code>Environment.GetEnvironmentVariables()</Code>", "", "*", "'GetEnvironmentVariables()' in '1.props'")]
    [InlineData("<Code>Environment.GetEnvironmentVariable(\"$(Prefix)_HOME\")</Code>", "<PropertyGroup><Prefix>MY</Prefix></PropertyGroup>", "MY_HOME|_HOME", null)]
    [InlineData("<Exec Command=\"pwsh -c [Environment]::GetEnvironmentVariable('$(Prefix)_HOME')\" />", "<PropertyGroup><Prefix>MY</Prefix></PropertyGroup>", "MY_HOME|_HOME", null)]
    [InlineData("<Code>Environment.GetEnvironmentVariable(@\"$(Prefix)_HOME\")</Code>", "<PropertyGroup><Prefix>YOURS</Prefix></PropertyGroup>", "YOURS_HOME|_HOME", null)]
    [InlineData("<Code>Environment.ExpandEnvironmentVariables(\"$(Root)/%Other%\")</Code>", "<PropertyGroup><Root>%MY_HOME%</Root></PropertyGroup>", "MY_HOME|Other", null)]
    [InlineData("<Code>Environment.ExpandEnvironmentVariables(\"%DEPLOY_TOKEN%\\\\bin\")</Code>", "<Exec Command=\"pwsh -c [Environment]::ExpandEnvironmentVariables('%25Other%25')\" />", "DEPLOY_TOKEN|Other", null)]
    [InlineData("<Code>Environment.GetEnvironmentVariable(\"$(Prefix)_HOME\")</Code>", "", "*", "'GetEnvironmentVariable(\"$(Prefix)_HOME\")' in '1.props'")]
    [InlineData("<Code>Environment.GetEnvironmentVariable(\"MY\\x5fHOME\")</Code>", "", "*", "'GetEnvironmentVariable(\"MY\\x5fHOME\")' in '1.props'")]
    [InlineData("<Code>Environment.ExpandEnvironmentVariables(\"%MY\\x5fHOME%\")</Code>", "", "*", "'ExpandEnvironmentVariables(\"%MY\\x5fHOME%\")' in '1.props'")]
    [InlineData("<Code>Environment.GetEnvironmentVariable(Name.Replace(\"\\\"\", \"\"))</Code>", "", "*", "'GetEnvironmentVariable' in '1.props'")]
    [InlineData("<Task><Code>names.Select(Environment.GetEnvironmentVariable).ToList()</Code></Task>", "", "*", "'GetEnvironmentVariable' in '1.props'")]
    [InlineData("<Description>Wraps GetEnvironmentVariable with defaults, GetEnvironmentVariables too.</Description><Message Text=\"ExpandEnvironmentVariables is asked; GetEnvironmentVariable('Other')\" />", "<A>$([System.Environment]::GetEnvironmentVariable('MY_HOME'))</A>", "MY_HOME|Other", null)]
    [InlineData("<Exec Command=\"pwsh -c &quot;'a' | % ([Environment]::GetEnvironmentVariable)&quot;\" />", "", "*", "'GetEnvironmentVariable' in '1.props'")]
    [InlineData("<PostBuildEvent>pwsh -c [Environment]::GetEnvironmentVariable.Invoke('Other')</PostBuildEvent>", "", "*", "'GetEnvironmentVariable' in '1.props'")]
    [InlineData("<PreBuildEvent>a GetEnvironmentVariable('Other')</PreBuildEvent><A>GetEnvironmentVariable</A>", "<PostBuildEvent Condition=\"'$(Given)' != ''\" />GetEnvironmentVariable", "Given|Other", null)]
    [InlineData("<Task Evaluate=\"false\">Write-Host $([Environment]::GetEnvironmentVariable('Other'))</Task><A>$([System.IO.Path]::Combine(GetEnvironmentVariable('Given'), 'a'))</A>", "<Task Evaluate=\"True\">$([System.IO.Path]::Combine(GetEnvironmentVariable('MY_HOME'), 'a'))</Task>", "Other", null)]
    [InlineData("<Task><Code Language=\"vb\">x = Environ(\"Other\") &amp; environ( \" MY_HOME \" )</Code></Task>", "<A>environ(\"YOURS_HOME\")</A><Task /><A>environ(1)</A>", "MY_HOME|Other", null)]
    [InlineData("<Task><Code>x = Environ(1)</Code></Task>", "", "*", "'Environ(1)' in '1.props'")]
    public void AReadWhoseVariableItsTextDoesNotTell_IsOfEachItCanBe_OrOfEveryVariable_Said(string first, string second, string recorded, string? every)
    {
        var project = new ProjectConfig { Name = "main", Type = "dotnet", Path = "App.slnx", CacheVars = { ["Chosen"] = "x" } };
        var config = new HarnessConfig { Projects = [project], BuildConfigs = { ["shipped"] = new BuildConfiguration() }, Toolchains = { ["any"] = new ToolchainConfig() } };
        var variant = VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "shipped", Toolchain = "any" }, PlatformNames.Linux);
        using var temp = new TempDirectory();
        var request = new BuildRequest("a", temp.Combine("tree"), project, variant, "linux", 1, "run");
        string[] all = ["DEPLOY_TOKEN", "Given", "MY_HOME", "OTHERCASE", "Other", "YOURS_HOME", "_HOME"];
        var sees = all.ToDictionary(name => name, name => (string?)(name is "Given" or "OTHERCASE" ? "YOURS" : "so"), StringComparer.Ordinal);
        var adapter = BuildAdapters.For("dotnet");
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var made = new MadeVariables();

        sees["PATH"] = Toolset(temp);

        foreach (var (file, holds) in new[] { ("1.props", first), ("2.props", second) })
        {
            // A row writes its file whole where it declares a document type, which stands before the project.
            made.In(file);
            named.UnionWith(adapter.VariablesNamedIn(holds.StartsWith("<!DOCTYPE", StringComparison.Ordinal) ? holds : $"<Project>{holds}</Project>", made));
        }

        var given = adapter.GivenUnkept(config, request, sees, named, made, new HarnessFactory().FileSystem, Starts(sees)).Unkept;
        string[] said = every is null ? [] : ["every variable its files read by " + every];

        Assert.Equal(
            (recorded == "*" ? all : recorded.Split('|')).Select(Of).Order(StringComparer.Ordinal),
            given.Keys.Where(name => name.StartsWith("the variable ", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal(said, given.Keys.Where(name => name.StartsWith("every variable ", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A property a task's output is given to has that value where a target runs alone, past every evaluation: a read in a
    /// target - its attributes, what it holds, a task's code - by such a property is of every variable, and one outside it is
    /// of each value the files write; where the output's own property is made of what is read, any can be it, and the same
    /// holds, of the tree's files and of the toolset's. Red where a task's output is taken for what an evaluation reads, as
    /// it was: one such output of an SDK's had every read by a made name be of every variable.
    /// </summary>
    /// <param name="given">The property the output is given to, as written.</param>
    /// <param name="toolset">Whether a file of the toolset's gives it; else one of the tree's.</param>
    /// <param name="holds">What the file that reads holds, the read at each <c>READ</c>.</param>
    /// <param name="told">Whether the read is of what the files write alone.</param>
    [Theory]
    [InlineData("prefix", false, "<A>READ</A>", true)]
    [InlineData("prefix", false, "<Target Name=\"T\"><A>READ</A></Target>", false)]
    [InlineData("%(X.Identity)", false, "<A>READ</A>", true)]
    [InlineData("%(X.Identity)", false, "<Target Name=\"T\"><A>READ</A></Target>", false)]
    [InlineData("%(X.Identity)", true, "<A>READ</A>", true)]
    [InlineData("%(X.Identity)", true, "<Target Name=\"T\"><A>READ</A></Target>", false)]
    [InlineData("Other", false, "<Target Name=\"T\"><A>READ</A></Target>", true)]
    [InlineData("prefix", false, "<Target Name=\"T\" Condition=\"READ != ''\" />", false)]
    [InlineData("prefix", false, "<Target Name=\"T\" /><A>READ</A>", true)]
    [InlineData("prefix", false, "<Target Name=\"T\"><B /></Target><A>READ</A>", true)]
    [InlineData("prefix", false, "<TargetPath>READ</TargetPath>", true)]
    [InlineData("prefix", false, "<Target Name=\"T\"><Code><![CDATA[READ]]></Code></Target>", false)]
    public void ATasksOutput_GivesAPropertyToWhatATargetReadsAlone(string given, bool toolset, string holds, bool told)
    {
        const string read = "$([System.Environment]::GetEnvironmentVariable($(Prefix)_HOME))";
        var output = $"<Target Name=\"Find\"><Find><Output TaskParameter=\"X\" PropertyName=\"{given}\" /></Find></Target>";
        var adapter = BuildAdapters.For("dotnet");
        var made = adapter.NoReads();

        foreach (var (file, text) in new[] { ("a.props", "<PropertyGroup><Prefix>MY</Prefix></PropertyGroup>" + (toolset ? string.Empty : output)), ("b.props", holds.Replace("READ", read, StringComparison.Ordinal)) })
        {
            made.In(file);
            _ = adapter.VariablesNamedIn($"<Project>{text}</Project>", made);
        }

        if (toolset)
        {
            made.Toolset("Sdk.targets", $"<Project>{output}</Project>");
        }

        var settled = made.Settle(_ => [], []);

        Assert.Equal(told ? null : $"'{read}' in 'b.props'", settled.Every);
        Assert.True(!told || (settled.Names("MY_HOME") && !settled.Names("OUR_HOME")));
    }

    /// <summary>A solution whose name is written in capitals: one on Windows and macOS, as MSBuild tells it, and on Linux a file it takes for a project's.</summary>
    public static TheoryData<bool, string[], string, string> SolutionInCapitals()
        => new() { { true, ["App.SLN", "", "Acme.slnx", "<Solution />"], "SolutionName", OperatingSystem.IsLinux() ? "Acme|" : "Acme|App|" } };

    /// <summary>
    /// A property a build gives a project beside the files of its tree is of each value it is told to be, beside those the
    /// tree writes: the configuration the build is asked for, and what a solution of either format maps it and the platform
    /// to, and where it is asked to keep what it makes; each item of <c>TargetFrameworks</c>, one by another property's value
    /// too, and one by the environment's; what a solution says of itself, and the name of each project; and what the toolset's own files write, an
    /// <c>AssemblyName</c> where a project sets none among it, with the place of a file that of the file that reads it. A read
    /// by one given what nothing tells - a property function's answer, what a target hands a project, MSBuild's own word, the
    /// name of a project where none is read - is of every variable, and said, as is each by a name made of properties where
    /// the toolset's files are not found. Red where what only the tree's files write is taken
    /// for all a property can be, as it was: the build of one project of a tree then went on from what another value of a
    /// variable it reads had made.
    /// </summary>
    /// <param name="toolset">Whether the PATH holds a <c>dotnet</c> with its SDK.</param>
    /// <param name="files">Each file of the tree, its name and then its text; a name that begins with <c>$</c> is a variable the build's environment gives, and no file.</param>
    /// <param name="read">The property a variable's name is made of, in the last file.</param>
    /// <param name="recorded">What stands before <c>_HOME</c> in each variable recorded; all that can be where every one is.</param>
    [Theory]
    [InlineData(true, new[] { "App.csproj", "<PropertyGroup><AssemblyName>Acme</AssemblyName></PropertyGroup>", "src/Tools.csproj", "" }, "AssemblyName", "Acme|App|Tools|")]
    [InlineData(true, new[] { "App.csproj", "<PropertyGroup><Platform Condition=\"'$(Platform)' == ''\">Win32</Platform></PropertyGroup>" }, "Platform", "Win32|x86|")]
    [InlineData(true, new[] { "App.csproj", "<PropertyGroup><Platform>Win32</Platform></PropertyGroup>", "App.sln", "\r\nMicrosoft Visual Studio Solution File, Format Version 12.00\r\nGlobal\r\n\t\tDebug|Mixed Platforms = Debug|Mixed Platforms\r\n\t\t{A}.Debug|Mixed Platforms.ActiveCfg = Asked|x64\r\nEndGlobal\r\n" }, "Platform", "Any CPU|AnyCPU|Mixed Platforms|Win32|x64|x86|")]
    [InlineData(true, new[] { "App.slnx", "<Solution><Configurations><Platform Name=\"x64\" /></Configurations><Project Path=\"App.csproj\"><Platform Solution=\"*|x64\" Project=\"ARM64\" /></Project></Solution>" }, "platform", "Any CPU|AnyCPU|ARM64|x64|x86|")]
    [InlineData(true, new[] { "App.csproj", "<PropertyGroup><Platforms>x64;ARM64</Platforms></PropertyGroup>" }, "Platform", "ARM64|x64|x86|")]
    [InlineData(true, new[] { "App.slnx", "<Solution><Project Path=\"App.csproj\"><BuildType Solution=\"Asked|*\" Project=\"MY\" /></Project></Solution>" }, "Configuration", "Asked|MY|")]
    [InlineData(true, new[] { "A.csproj", "<PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>", "B.csproj", "<PropertyGroup><TargetFrameworks>\n net48 ;;\n $(More);$(Mine)-x64 </TargetFrameworks><More>net9.0;net10.0</More><Mine>net8.0;net48</Mine></PropertyGroup>" }, "TargetFramework", "net10.0|net48|net48-x64|net8.0|net9.0|")]
    [InlineData(true, new[] { "B.csproj", "<PropertyGroup><TargetFrameworks>net48;$(Unknown)</TargetFrameworks></PropertyGroup>" }, "TargetFramework", "*")]
    [InlineData(true, new[] { "B.csproj", "<PropertyGroup><TargetFrameworks>$([MSBuild]::ValueOrDefault('$(X)', 'net8.0'))</TargetFrameworks></PropertyGroup>" }, "TargetFramework", "*")]
    [InlineData(true, new[] { "B.csproj", "<PropertyGroup><TargetFrameworks>net48</TargetFrameworks></PropertyGroup>", "$TargetFrameworks", "net6.0" }, "TargetFramework", "net48|net6.0|")]
    [InlineData(true, new[] { "App.sln", "", "Acme.slnx", "<Solution />" }, "SolutionName", "Acme|App|")]
    [InlineData(true, new[] { "App.csproj", "", "Acme.props", "" }, "MSBuildProjectName", "App|")]
    [InlineData(true, new[] { "App.csproj", "" }, "MSBuildThisFileName", "MY")]
    [InlineData(true, new[] { "App.csproj", "<PropertyGroup><RootNamespace>Acme</RootNamespace></PropertyGroup>" }, "RootNamespace", "*")]
    [InlineData(true, new[] { "App.csproj", "<PropertyGroup><Handed>Acme</Handed></PropertyGroup>" }, "Handed", "*")]
    [InlineData(true, new[] { "App.csproj", "<PropertyGroup><HandedToo>Acme</HandedToo></PropertyGroup>" }, "HandedToo", "*")]
    [InlineData(true, new[] { "App.csproj", "<PropertyGroup><Found>Acme</Found></PropertyGroup>" }, "Found", "Acme|")]
    [InlineData(true, new[] { "App.csproj", "<PropertyGroup><ArtifactsPath>MY</ArtifactsPath></PropertyGroup>" }, "ArtifactsPath", "BUILT|MY|")]
    [InlineData(true, new[] { "App.csproj", "<PropertyGroup><VisualStudioVersion Condition=\"'$(VisualStudioVersion)' == ''\">MY</VisualStudioVersion></PropertyGroup>" }, "VisualStudioVersion", "*")]
    [InlineData(true, new[] { "Acme.props", "" }, "AssemblyName", "*")]
    [InlineData(false, new[] { "App.csproj", "<PropertyGroup><Prefix>Acme</Prefix></PropertyGroup>" }, "Prefix", "*")]
    [MemberData(nameof(SolutionInCapitals))]
    public void APropertyABuildGivesBesideTheTreesFiles_IsEachItIsTold_OrTheReadIsOfEveryVariable(bool toolset, string[] files, string read, string recorded)
    {
        using var temp = new TempDirectory();
        var project = new ProjectConfig { Name = "main", Type = "dotnet", Path = "App.slnx" };
        var config = new HarnessConfig { Projects = [project], BuildConfigs = { ["shipped"] = new BuildConfiguration { DotnetConfiguration = "Asked" } }, Toolchains = { ["any"] = new ToolchainConfig() } };
        var variant = VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "shipped", Toolchain = "any" }, PlatformNames.Linux);
        var request = new BuildRequest("a", temp.Combine("tree"), project, variant, "linux", 1, "run") { BuildDirectory = temp.Combine("built") };
        string[] all = [temp.Combine("built"), "Acme", "Any CPU", "AnyCPU", "App", "ARM64", "Asked", "Mixed Platforms", "MY", "net10.0", "net48", "net48-x64", "net6.0", "net8.0", "net9.0", "Tools", "Win32", "x64", "x86", ""];
        var sees = all.ToDictionary(name => name + "_HOME", _ => (string?)"so", StringComparer.Ordinal);
        var adapter = BuildAdapters.For("dotnet");
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var made = adapter.NoReads();
        var reads = $"$([System.Environment]::GetEnvironmentVariable('$({read})_HOME'))";

        sees["PATH"] = toolset ? Toolset(temp) : temp.Path;

        foreach (var holds in files.Chunk(2).Append(["MY.props", $"<A>{reads}</A>"]))
        {
            if (holds[0].StartsWith('$'))
            {
                sees[holds[0][1..]] = holds[1];
                continue;
            }

            made.In(holds[0], temp.Combine("tree", holds[0]));
            named.UnionWith(adapter.VariablesNamedIn(holds[0].Contains(".sln", StringComparison.OrdinalIgnoreCase) ? holds[1] : $"<Project>{holds[1]}</Project>", made));
            Restored(temp, holds[0]);
        }

        var given = adapter.GivenUnkept(config, request, sees, named, made, new HarnessFactory().FileSystem, Starts(sees)).Unkept;

        Assert.Equal(
            (recorded == "*" ? all : recorded.Split('|').Select(name => name == "BUILT" ? request.BuildDirectory : name)).Select(name => Of(name + "_HOME")).Order(StringComparer.Ordinal),
            given.Keys.Where(name => name.StartsWith("the variable ", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal(
            recorded == "*" ? [$"every variable its files read by '{reads}' in 'MY.props'{(toolset ? string.Empty : ", as no 'dotnet' is found where the build looks for one")}"] : [],
            given.Keys.Where(name => name.StartsWith("every variable ", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A read of every variable for want of the toolset's own files says why they could not be read: that no <c>dotnet</c>
    /// is found only where the look found none, and that whether one is there could not be established where the look could
    /// not be made, or was never - never a program missing that nobody could look for.
    /// </summary>
    /// <param name="found">What the look for <c>dotnet</c> found.</param>
    /// <param name="reason">The look's own reason where it could not look, or none where the host did not answer it.</param>
    /// <param name="why">Why the toolset's files could not be read, as the read says it.</param>
    [Theory]
    [InlineData(ProgramFound.Nowhere, null, "no 'dotnet' is found where the build looks for one")]
    [InlineData(ProgramFound.Unreadable, "its directory could not be read", "whether 'dotnet' is there could not be established: its directory could not be read")]
    [InlineData(ProgramFound.Unreadable, null, "whether 'dotnet' is there could not be established: the host did not answer when asked where 'dotnet' is")]
    public void AToolsetWhoseDotnetCouldNotBeLookedFor_IsSaidUnestablished_NeverMissing(ProgramFound found, string? reason, string why)
    {
        using var temp = new TempDirectory();
        var project = new ProjectConfig { Name = "main", Type = "dotnet", Path = "App.slnx" };
        var config = new HarnessConfig { Projects = [project], BuildConfigs = { ["shipped"] = new BuildConfiguration() }, Toolchains = { ["any"] = new ToolchainConfig() } };
        var variant = VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "shipped", Toolchain = "any" }, PlatformNames.Linux);
        var request = new BuildRequest("a", temp.Combine("tree"), project, variant, "linux", 1, "run") { BuildDirectory = temp.Combine("built") };
        var sees = new Dictionary<string, string?>(StringComparer.Ordinal) { ["MY_HOME"] = "so", ["PATH"] = temp.Path };
        var adapter = BuildAdapters.For("dotnet");
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var made = adapter.NoReads();
        var reads = "$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME'))";

        foreach (var (file, holds) in new[] { ("App.csproj", "<PropertyGroup><Prefix>MY</Prefix></PropertyGroup>"), ("MY.props", $"<A>{reads}</A>") })
        {
            made.In(file, temp.Combine("tree", file));
            named.UnionWith(adapter.VariablesNamedIn($"<Project>{holds}</Project>", made));
            Restored(temp, file);
        }

        var given = adapter.GivenUnkept(config, request, sees, named, made, new HarnessFactory().FileSystem, program => new ProgramLocation(program, found, Reason: reason)).Unkept;

        Assert.Equal(
            [$"every variable its files read by '{reads}' in 'MY.props', as {why}"],
            given.Keys.Where(name => name.StartsWith("every variable ", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A <c>dotnet</c> held to a declared tool's minimum version - each copy below it, an older one raised ahead of it, or
    /// one whose version could not be read - is still the copy a leg starts, so the toolset's own files are read from it as
    /// from any found: a property they leave as the tree's files write it is told, never a read of every variable said as
    /// a program missing or unestablished. Red where only a copy found on or off the PATH is read.
    /// </summary>
    /// <param name="found">What the look for <c>dotnet</c> established of the copy.</param>
    [Theory]
    [InlineData(ProgramFound.BelowFloor)]
    [InlineData(ProgramFound.FloorShadowed)]
    [InlineData(ProgramFound.FloorUnknown)]
    public void AToolsetWhoseDotnetIsHeldToAMinimumVersion_IsReadAsAnyFound(ProgramFound found)
    {
        using var temp = new TempDirectory();
        var copy = Starts(new Dictionary<string, string?>(StringComparer.Ordinal) { ["PATH"] = Toolset(temp) })("dotnet").Path;
        var project = new ProjectConfig { Name = "main", Type = "dotnet", Path = "App.slnx" };
        var config = new HarnessConfig { Projects = [project], BuildConfigs = { ["shipped"] = new BuildConfiguration() }, Toolchains = { ["any"] = new ToolchainConfig() } };
        var variant = VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "shipped", Toolchain = "any" }, PlatformNames.Linux);
        var request = new BuildRequest("a", temp.Combine("tree"), project, variant, "linux", 1, "run") { BuildDirectory = temp.Combine("built") };
        var sees = new Dictionary<string, string?>(StringComparer.Ordinal) { ["MY_HOME"] = "so", ["PATH"] = temp.Path };
        var adapter = BuildAdapters.For("dotnet");
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var made = adapter.NoReads();

        Assert.NotNull(copy);

        foreach (var (file, holds) in new[] { ("App.csproj", "<PropertyGroup><Prefix>MY</Prefix></PropertyGroup>"), ("MY.props", "<A>$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME'))</A>") })
        {
            made.In(file, temp.Combine("tree", file));
            named.UnionWith(adapter.VariablesNamedIn($"<Project>{holds}</Project>", made));
            Restored(temp, file);
        }

        var given = adapter.GivenUnkept(
            config, request, sees, named, made, new HarnessFactory().FileSystem, program => new ProgramLocation(program, found, copy, "each copy said 1.0.0")).Unkept;

        Assert.DoesNotContain(given.Keys, name => name.StartsWith("every variable ", StringComparison.Ordinal));
        Assert.Equal([Of("MY_HOME")], given.Keys.Where(name => name.StartsWith("the variable ", StringComparison.Ordinal)));
    }

    /// <summary>
    /// An SDK in a folder the nearest global.json above the tree names is one whose files give a property its value, as the
    /// running <c>dotnet</c>'s own is; where that file does not read, which folders it names is not known, and none is told.
    /// Red where the folders it names are not looked in.
    /// </summary>
    [Fact]
    public void AnSdkTheNearestGlobalJsonNames_GivesAPropertyItsValueToo()
    {
        using var temp = new TempDirectory();
        var dotnet = Starts(new Dictionary<string, string?> { ["PATH"] = Toolset(temp) })("dotnet");

        temp.WriteFile(Path.Combine("more", "sdk", "2.0.0", "Sdk.props"), "<Project><PropertyGroup><Prefix>MY</Prefix></PropertyGroup></Project>");
        temp.WriteFile("global.json", "{ \"sdk\": { \"paths\": [ \"more\", \"$host$\" ] } }");

        Assert.Equal((true, true), Told());

        temp.WriteFile("global.json", "{ \"sdk\": ");

        Assert.False(Told().Given);

        (bool Given, bool Within) Told()
        {
            var made = new MadeVariables();

            _ = BuildAdapters.For("dotnet").VariablesNamedIn("<Project><A>$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME'))</A></Project>", made);

            var given = MSBuildGlobals.Give(made, [], _ => true, Place(temp, dotnet)) is null;
            var settled = made.Settle(_ => [], []);

            return (given, settled.Every is null && settled.Names("MY_HOME"));
        }
    }

    /// <summary>
    /// What a build gives a property beside the tree's files is told in work linear in what says it: a solution's lines, the
    /// projects of the tree, the values the toolset's own files write, and the files of a package each project takes, each
    /// file above the tree importing the next. Red where any of them is gone through again for each other.
    /// </summary>
    [Fact]
    public void WhatABuildGivesBesideTheTreesFiles_IsToldInWorkLinearInWhatSaysIt()
    {
        using var temp = new TempDirectory();
        var dotnet = Starts(new Dictionary<string, string?> { ["PATH"] = Toolset(temp) })("dotnet");
        var named = (Told: false, Within: false, Out: true, Every: (string?)string.Empty);

        LinearWork.Holds(
            size =>
            {
                temp.WriteFile(
                    Path.Combine("dotnet", "sdk", "1.0.0", "Sdks", "More.props"),
                    $"<Project><PropertyGroup><P0000>MY</P0000>{string.Concat(Enumerable.Range(1, size).Select(at => $"<P{at:D4}>$(P{at - 1:D4})</P{at:D4}>"))}</PropertyGroup></Project>");
                temp.WriteFile("Directory.Build.props", $"<Project><Import Project=\"above/{size:D4}.props\" /></Project>");

                foreach (var at in Enumerable.Range(1, size))
                {
                    temp.WriteFile(Path.Combine("packages", "acme", "1.0.0", "build", $"{at:D4}.props"), "<Project><PropertyGroup><Other>x</Other></PropertyGroup></Project>");
                    temp.WriteFile(Path.Combine("above", $"{at:D4}.props"), $"<Project><Import Project=\"{at - 1:D4}.props\" /></Project>");
                    Restored(temp, $"a{at:D4}.csproj", "acme/1.0.0/build/0001.props");
                    temp.WriteFile(Path.Combine("built", "obj", $"b{at:D4}.csproj.nuget.g.props"), "<Project />");
                }

                var solution = $"Microsoft Visual Studio Solution File, Format Version 12.00\n{string.Concat(Enumerable.Range(1, size).Select(at => $"Debug|x{at:D4} = Debug|x{at:D4}\n"))}";
                var read = $"<Project><A>$([System.Environment]::GetEnvironmentVariable('$(AssemblyName)$(Platform)$(P{size:D4})_HOME'))</A></Project>";

                return () =>
                {
                    var made = new MadeVariables();

                    foreach (var (file, holds) in Enumerable.Range(1, size).SelectMany(at => new[] { $"a{at:D4}.csproj", $"b{at:D4}.csproj" }).Select(project => (project, "<Project />")).Append(("App.sln", solution)).Append(("a.props", read)))
                    {
                        made.In(file, temp.Combine("tree", file));
                        _ = BuildAdapters.For("dotnet").VariablesNamedIn(holds, made);
                    }

                    var told = MSBuildGlobals.Give(made, [], file => Path.GetExtension(file) is ".csproj" or ".sln", Place(temp, dotnet)) is null;
                    var settled = made.Settle(_ => [], []);
                    named = (told, settled.Names("MY_HOME"), settled.Names("OUR_HOME"), settled.Every);
                };
            },
            10,
            "telling what a build gives beside the tree's files");

        Assert.Equal((true, true, false, null), named);
    }

    /// <summary>
    /// A package a restore's file names by the packages' folder is looked for below each folder it can be in, the path made
    /// of each looked for below that folder alone: work linear in how many folders there are, the package below the last.
    /// Red where each path made is looked for below every folder again.
    /// </summary>
    [Fact]
    public void APackageARestoreNames_IsFoundInWorkLinearInTheFoldersItCanBeIn()
    {
        using var temp = new TempDirectory();
        var dotnet = Starts(new Dictionary<string, string?> { ["PATH"] = Toolset(temp) })("dotnet");
        var named = (Told: false, Within: false);

        LinearWork.Holds(
            size =>
            {
                var roots = Enumerable.Range(0, size).Select(at => temp.Combine("roots", $"{size:D4}", $"{at:D4}")).ToList();

                temp.WriteFile(Path.Combine("roots", $"{size:D4}", $"{size - 1:D4}", "acme", "1.0.0", "build", "acme.props"), "<Project><PropertyGroup><Prefix>MY</Prefix></PropertyGroup></Project>");
                temp.WriteFile(
                    Path.Combine("built", "obj", "App", "App.csproj.nuget.g.props"),
                    $"<Project><PropertyGroup><NuGetPackageRoot>{roots[0]}/</NuGetPackageRoot><NuGetPackageFolders>{string.Join(';', roots)}</NuGetPackageFolders></PropertyGroup>"
                    + "<Import Project=\"$(NuGetPackageRoot)acme/1.0.0/build/acme.props\" /></Project>");

                return () =>
                {
                    var made = new MadeVariables();

                    made.In("App.csproj", temp.Combine("tree", "App.csproj"));
                    _ = BuildAdapters.For("dotnet").VariablesNamedIn("<Project><A>$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME'))</A></Project>", made);

                    var told = MSBuildGlobals.Give(made, [], file => Path.GetExtension(file) is ".csproj", Place(temp, dotnet)) is null;

                    named = (told, made.Settle(_ => [], []).Names("MY_HOME"));
                };
            },
            10,
            "finding a package a restore names");

        Assert.Equal((true, true), named);
    }

    /// <summary>
    /// The SDK whose files give a property its value is that of the <c>dotnet</c> a phase of the build starts: one in a
    /// directory a tool's minimum version raised ahead of the PATH; one off the PATH, where a survey found it; the PATH's own
    /// ahead of that; and never one the system would not run. Red where the PATH alone is walked, or a file by the name is
    /// taken for a program: a name was then told by the files of an SDK the build never reads.
    /// </summary>
    /// <param name="path">What the PATH holds, parted by a bar.</param>
    /// <param name="raised">What stands ahead of it.</param>
    /// <param name="appended">What is looked in after it.</param>
    /// <param name="prefix">What the SDK the build's <c>dotnet</c> is of writes for the property.</param>
    [Theory]
    [InlineData("first", "second", "", "OUR")]
    [InlineData("none", "", "second", "OUR")]
    [InlineData("first", "", "second", "MY")]
    [InlineData("held|first", "", "", "MY")]
    public void TheSdkOfTheDotnetABuildStarts_GivesAPropertyItsValue_WhereverThatIsFound(string path, string raised, string appended, string prefix)
    {
        using var temp = new TempDirectory();

        foreach (var (at, says) in new[] { ("first", "MY"), ("second", "OUR"), ("held", "THEIR") })
        {
            _ = at == "held" ? temp.WriteFile(Path.Combine(at, "dotnet")) : temp.WriteProgram(at, "dotnet");
            temp.WriteFile(Path.Combine(at, "sdk", "1.0.0", "Sdk.props"), $"<Project><PropertyGroup><Prefix>{says}</Prefix></PropertyGroup></Project>");
        }

        string[] In(string held) => [.. held.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(at => temp.Combine(at))];

        var dotnet = Starts(new Dictionary<string, string?> { ["PATH"] = string.Join(Path.PathSeparator, In(path)) }, new ProgramDirectories(In(raised), In(appended)))("dotnet");
        var made = new MadeVariables();

        _ = BuildAdapters.For("dotnet").VariablesNamedIn("<Project><A>$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME'))</A></Project>", made);

        Assert.Null(MSBuildGlobals.Give(made, [], _ => true, Place(temp, dotnet)));

        var settled = made.Settle(_ => [], []);

        Assert.Null(settled.Every);
        Assert.Equal([prefix], new[] { "MY", "OUR", "THEIR" }.Where(name => settled.Names(name + "_HOME")));
    }

    /// <summary>
    /// What a file beyond the tree gives a property is one of its values, as what one of the tree's does: of a package a
    /// restore took, by what the restore wrote wherever it writes; of a <c>Directory.Build.props</c>, or another a build looks
    /// for there, above the tree's root, up to the first that no more are read past; and of any file one of those, or of the
    /// tree's, imports. Where one is not there to be read, or not told which it is, the read is of every variable, said with
    /// why. Red where only the tree's files and the toolset's are read, as they were: such a value was then never counted,
    /// and nothing said so.
    /// </summary>
    /// <param name="files">Each file written, by its path - those below <c>a/tree</c> are the tree's - and what its project holds; <c>TEMP</c> the folder they are in.</param>
    /// <param name="recorded">What stands before <c>_HOME</c> in each variable the read is of; none where it is of every one.</param>
    /// <param name="every">What says why it is of every one: the read, or the import, and why; none where each is named.</param>
    [Theory]
    [InlineData(new[] { Of_App, "<Import Project=\"$(NuGetPackageRoot)acme/1.0.0/build/acme.props\" />", "packages/acme/1.0.0/build/acme.props", Gives }, "MY|OUR|", null)]
    [InlineData(new[] { Of_App, "<Import Project=\"$(NuGetPackageRoot)acme\\1.0.0\\build\\acme.props\" />", "packages/acme/1.0.0/build/acme.props", "", "packages/acme/1.0.0/tools/more.targets", Gives }, "MY|OUR|", null)]
    [InlineData(new[] { Of_App, "<PropertyGroup><NuGetPackageFolders>$(PACKS)/packages/;TEMP/more</NuGetPackageFolders></PropertyGroup><Import Project=\"TEMP/more/acme/1.0.0/build/acme.props\" />", "more/acme/1.0.0/build/acme.props", Gives }, "MY|OUR|", null)]
    [InlineData(new[] { "built/obj/App/App.csproj.nuget.g.targets", "<Import Project=\"$(PACKS)/packages/acme/1.0.0/build/acme.targets\" /><PropertyGroup><NuGetPackageRoot>$(PACKS)/packages/</NuGetPackageRoot></PropertyGroup>", "packages/acme/1.0.0/build/acme.targets", Gives }, "MY|OUR|", null)]
    [InlineData(new[] { "built/obj/App.csproj.nuget.g.props", Gives }, "MY|OUR|", null)]
    [InlineData(new[] { "a/tree/src/obj/App.csproj.nuget.g.props", Gives }, "MY|OUR|", null)]
    [InlineData(new[] { Of_App, "", "built/obj/App/App.csproj.tool.g.targets", Gives, "built/obj/App/App.csproj.user", Gives }, "MY|OUR|", null)]
    [InlineData(new[] { Of_App, "", "built/obj/Other/Other.csproj.nuget.g.props", Gives }, "MY|", null)]
    [InlineData(new[] { Of_App, "", "a/tree/More.csproj", "" }, "MY|", null)]
    [InlineData(new string[0], null, "READ, as no restore has written what the packages of 'App.csproj' give it yet")]
    [InlineData(new[] { Of_App, "", "a/tree/More.csproj", "<PropertyGroup><BaseIntermediateOutputPath>made/</BaseIntermediateOutputPath></PropertyGroup>" }, null, "READ, as what the packages of 'More.csproj' give it is written where 'BaseIntermediateOutputPath' says, which a file it is built by gives a value")]
    [InlineData(new[] { Of_App, "<Import Project=\"$(NuGetPackageRoot)acme/1.0.0/build/acme.props\" />" }, null, "READ, as '<Import Project=\"$(NuGetPackageRoot)acme/1.0.0/build/acme.props\" />' in 'TEMP/built/obj/App/App.csproj.nuget.g.props' names no package that is there")]
    [InlineData(new[] { Of_App, "<Import Project=\"$(NuGetPackageRoot.Trim())acme/1.0.0/build/acme.props\" />" }, null, "READ, as '<Import Project=\"$(NuGetPackageRoot.Trim())acme/1.0.0/build/acme.props\" />' in 'TEMP/built/obj/App/App.csproj.nuget.g.props' names a file that is not told")]
    [InlineData(new[] { Of_App, "", "a/Directory.Build.props", Gives }, "MY|OUR|", null)]
    [InlineData(new[] { Of_App, "", "Directory.Build.targets", Gives }, "MY|OUR|", null)]
    [InlineData(new[] { Of_App, "", "a/Directory.Packages.props", Gives }, "MY|OUR|", null)]
    [InlineData(new[] { Of_App, "", "a/Directory.Solution.props", Gives }, "MY|", null)]
    [InlineData(new[] { Of_App, "", "a/tree/Directory.Build.props", "", "a/Directory.Build.props", Gives }, "MY|", null)]
    [InlineData(new[] { Of_App, "", "a/Directory.Build.props", "", "Directory.Build.props", Gives }, "MY|", null)]
    [InlineData(new[] { Of_App, "", "a/Directory.Build.props", "<Import Project=\"$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))\" />", "Directory.Build.props", Gives }, "MY|OUR|", null)]
    [InlineData(new[] { Of_App, "", "a/Directory.Build.props", "<Import Project=\"$(MSBuildThisFileDirectory)eng/more.props\" />", "a/eng/more.props", "<Import Project=\"last.inc\" />", "a/eng/last.inc", Gives }, "MY|OUR|", null)]
    [InlineData(new[] { Of_App, "", "a/Directory.Build.props", "<Import Project=\"$(Where)/far.props\" />" }, null, "'<Import Project=\"$(Where)/far.props\" />' in 'TEMP/a/Directory.Build.props'")]
    [InlineData(new[] { Of_App, "", "a/tree/eng.props", "<Import Project=\"../../more.props\" /><Import Project=\"none.props\" Condition=\"Exists('none.props')\" />", "more.props", Gives }, "MY|OUR|", null)]
    [InlineData(new[] { Of_App, "", "a/tree/eng.props", "<Import Project=\"$(PACKS)/more.inc\" />", "more.inc", Gives }, "MY|OUR|", null)]
    [InlineData(new[] { Of_App, "", "a/tree/eng.props", "<Import Project=\"$(Where)/far.props\" />" }, null, "'<Import Project=\"$(Where)/far.props\" />' in 'eng.props'")]
    [InlineData(new[] { Of_App, "", "a/tree/eng.props", "<Import Project=\"$(Where)/Sdk.targets\" />" }, "MY|", null)]
    [InlineData(new[] { Of_App, "", "a/tree/eng.props", "<Import Project=\"Sdk.props\" Sdk=\"Acme.Kit/1.0\" />" }, null, "READ, as the SDK 'Acme.Kit' is none of those installed with the toolset")]
    [InlineData(new[] { Of_App, "", "a/tree/eng.props", "<Sdk Name=\"acme.kit\" /><Import Project=\"Sdk.props\" Sdk=\"Acme.Pack; Acme.Kit/1.0\" />", "dotnet/sdk/1.0.0/Sdks/Acme.Kit/Sdk/Sdk.props", "", "dotnet/packs/Acme.Pack/2.0/Sdk/Sdk.targets", "" }, "MY|", null)]
    public void WhatAFileBeyondTheTreeGivesAProperty_IsToldToo_OrTheReadIsOfEveryVariable_SaidWithWhy(string[] files, string? recorded, string? every)
    {
        using var temp = new TempDirectory();
        var given = Beyond(temp, files);
        string[] all = ["MY", "OUR", ""];

        Assert.Equal(
            (recorded?.Split('|') ?? all).Select(name => Of(name + "_HOME")).Order(StringComparer.Ordinal),
            given.Where(name => name.EndsWith("_HOME'", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal(every is null ? [] : ["every variable its files read by " + Placed(temp, every)], given.Where(name => name.StartsWith("every variable ", StringComparison.Ordinal)));
    }

    /// <summary>
    /// Where the toolset's files, or a package's, cannot all be read, a read by a made name is of every variable, and says why:
    /// no SDK where that <c>dotnet</c> is, a folder that is a link, a file the system refuses in its words, a global.json that
    /// does not read. Red where why is left out, as it was: what to do about it could then not be told.
    /// </summary>
    [Fact]
    public void AReadIsOfEveryVariable_SaysWhyTheFilesBeyondTheTreeCouldNotBeRead()
    {
        using var temp = new TempDirectory();
        string[] files = [Of_App, "<Import Project=\"$(NuGetPackageRoot)acme/1.0.0/build/acme.props\" />", "packages/acme/1.0.0/build/acme.props", ""];
        string Read(IFileSystem? fileSystem = null, string? path = null) => Assert.Single(Beyond(temp, files, fileSystem, path), name => name.StartsWith("every variable ", StringComparison.Ordinal));
        string Expected(string why) => Placed(temp, $"every variable its files read by READ, as {why}");

        _ = Toolset(temp);

        var refused = new HarnessFactory().FileSystem.ResolveLinks(temp.Combine("dotnet", "sdk", "1.0.0", "Sdks", "Sdk.targets"));

        Assert.Equal(Expected($"'{refused}' cannot be read: {UnreadableFile.Refusal}"), Read(new UnreadableFile(new HarnessFactory().FileSystem, refused)));

        TestLinks.DirectoryLink(temp.Combine("packages", "acme", "1.0.0", "linked"), temp.Combine("a"));
        Assert.Equal(Expected($"'{temp.Combine("packages", "acme", "1.0.0", "linked")}' is a link, so what is in the folder it leads to is not told"), Read());
        TestLinks.RemoveDirectoryLink(temp.Combine("packages", "acme", "1.0.0", "linked"));

        temp.WriteFile(Path.Combine("a", "global.json"), "{ \"sdk\": ");
        Assert.StartsWith(Expected($"its global.json '{temp.Combine("a", "global.json")}' does not read as JSON: "), Read(), StringComparison.Ordinal);
        File.Delete(temp.Combine("a", "global.json"));

        temp.WriteProgram("bare", "dotnet");
        Assert.Equal(Expected($"no SDK is installed in '{new HarnessFactory().FileSystem.ResolveLinks(temp.Combine("bare"))}', where its 'dotnet' is"), Read(path: temp.Combine("bare")));
    }

    /// <summary>A file system that refuses the text of one file, as one it may not read refuses.</summary>
    private sealed class UnreadableFile(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        /// <summary>What the refusal says.</summary>
        public const string Refusal = "Access to the path is denied to this test";

        public override Stream OpenRead(string path) => path == file ? throw new UnauthorizedAccessException(Refusal + ".") : base.OpenRead(path);
    }

    /// <summary>What a restore writes for the project of <see cref="Beyond"/> before it.</summary>
    private const string Of_App = "built/obj/App/App.csproj.nuget.g.props";

    /// <summary>What gives the property its reads are made of another value.</summary>
    private const string Gives = "<PropertyGroup><Prefix>OUR</Prefix></PropertyGroup>";

    /// <summary>The read of <see cref="Beyond"/>.</summary>
    private const string BeyondRead = "$([System.Environment]::GetEnvironmentVariable($(Prefix)_HOME))";

    /// <summary>What <paramref name="text"/> says, the folder <c>TEMP</c> and the read <c>READ</c> stand for put in it, its separators this system's where it names that folder.</summary>
    private static string Placed(TempDirectory temp, string text)
        => string.Join('\'', text.Split('\'').Select(part => part.StartsWith("TEMP/", StringComparison.Ordinal) ? temp.Combine(part["TEMP/".Length..].Split('/')) : part)).Replace("READ", $"'{BeyondRead}' in 'src/App.csproj'", StringComparison.Ordinal);

    /// <summary>
    /// What a build of the tree <c>a/tree</c> is given, by its names: one of a project whose file makes a read's name of a
    /// property it writes, with <paramref name="files"/> beside it, and what a restore wrote in <c>built</c>.
    /// </summary>
    private static IReadOnlyCollection<string> Beyond(TempDirectory temp, string[] files, IFileSystem? fileSystem = null, string? path = null)
    {
        var config = new HarnessConfig { Projects = [new ProjectConfig { Name = "main", Type = "dotnet", Path = "src/App.csproj" }], BuildConfigs = { ["shipped"] = new BuildConfiguration() }, Toolchains = { ["any"] = new ToolchainConfig() } };
        var variant = VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "shipped", Toolchain = "any" }, PlatformNames.Linux);
        var request = new BuildRequest("a", temp.Combine("a", "tree"), config.Projects[0], variant, "linux", 1, "run") { BuildDirectory = temp.Combine("built") };
        var sees = new Dictionary<string, string?> { ["MY_HOME"] = "so", ["OUR_HOME"] = "so", ["_HOME"] = "so", ["PACKS"] = temp.Path, ["PATH"] = path ?? Toolset(temp) };
        var adapter = BuildAdapters.For("dotnet");
        var made = adapter.NoReads();
        var tree = new List<(string File, string Text)>();

        foreach (var written in files.Chunk(2).Prepend(["a/tree/src/App.csproj", $"<PropertyGroup><Prefix>MY</Prefix></PropertyGroup><A>{BeyondRead}</A>"]))
        {
            // What a restore writes names the folder of its packages by its property, as NuGet's own files do.
            var holds = written[0] == Of_App ? $"<PropertyGroup><NuGetPackageRoot Condition=\"'$(NuGetPackageRoot)' == ''\">$(PACKS)/packages/</NuGetPackageRoot></PropertyGroup>{written[1]}" : written[1];
            var text = $"<Project>{holds.Replace("TEMP", temp.Path, StringComparison.Ordinal)}</Project>";

            temp.WriteFile(Path.Combine(written[0].Split('/')), text);

            if (written[0].StartsWith("a/tree/", StringComparison.Ordinal) && !written[0].Contains("/obj/", StringComparison.Ordinal))
            {
                tree.Add((written[0]["a/tree/".Length..], text));
            }
        }

        made.Imports.Among(tree.Select(file => file.File), adapter.DefinitionKinds!.Names);

        foreach (var (file, text) in tree)
        {
            made.In(file, temp.Combine(["a", "tree", .. file.Split('/')]));
            _ = adapter.VariablesNamedIn(text, made);
        }

        return [.. adapter.GivenUnkept(config, request, sees, new HashSet<string>(), made, fileSystem ?? new HarnessFactory().FileSystem, Starts(sees)).Unkept.Keys];
    }

    /// <summary>
    /// Writes what a restore does for <paramref name="project"/>, a project's file, below the folder <c>built</c> of
    /// <paramref name="temp"/>; nothing for any other file.
    /// </summary>
    /// <param name="temp">Where all stands.</param>
    /// <param name="project">The project's file.</param>
    /// <param name="imported">The file of a package it imports, below the folder <c>packages</c>; none where it takes none.</param>
    private static void Restored(TempDirectory temp, string project, string? imported = null)
    {
        if (Path.GetExtension(project) == ".csproj")
        {
            temp.WriteFile(
                Path.Combine("built", "obj", Path.GetFileNameWithoutExtension(project), Path.GetFileName(project) + ".nuget.g.props"),
                $"<Project><PropertyGroup><NuGetPackageRoot>{temp.Combine("packages")}/</NuGetPackageRoot></PropertyGroup>{(imported is null ? string.Empty : $"<Import Project=\"$(NuGetPackageRoot){imported}\" />")}</Project>");
        }
    }

    /// <summary>Where a build of the tree <c>tree</c> of <paramref name="temp"/> runs, its <c>dotnet</c> where <paramref name="program"/> says, with nothing in its environment.</summary>
    private static MSBuildPlace Place(TempDirectory temp, ProgramLocation program)
        => new(new HarnessFactory().FileSystem, program, temp.Combine("tree"), temp.Combine("built"), _ => null, _ => []);

    /// <summary>Where a phase that sees <paramref name="sees"/>, with <paramref name="around"/> around its PATH, finds a program it starts.</summary>
    private static Func<string, ProgramLocation> Starts(IDictionary<string, string?> sees, ProgramDirectories? around = null)
    {
        var factory = new HarnessFactory();

        return program => new PathSearch(sees.TryGetValue("PATH", out var path) ? path : null, around ?? ProgramDirectories.None).Find(factory.Platform, factory.FilePermissions, program);
    }

    /// <summary>Where no program is looked for, as no read asks what the toolset's own files define.</summary>
    private static ProgramLocation Unasked(string program) => throw new InvalidOperationException($"'{program}' was looked for, though no read asks whose SDK it is of.");

    /// <summary>A <c>dotnet</c> with an SDK whose targets give properties values as the .NET SDK's do: answers the PATH that finds it.</summary>
    internal static string Toolset(TempDirectory temp)
    {
        temp.WriteProgram("dotnet", "dotnet");
        temp.WriteFile(Path.Combine("dotnet", "sdk", "1.0.0", "Sdks", "Sdk.targets"), """
            <Project>
              <PropertyGroup>
                <Configuration Condition="'$(Configuration)' == '' and '$(DefaultConfiguration)' != ''">$(DefaultConfiguration)</Configuration>
                <Platform Condition="'$(Platform)' == ''">x86</Platform>
                <AssemblyName Condition="'$(AssemblyName)' == ''">$(MSBuildProjectName)</AssemblyName>
                <RootNamespace Condition="'$(RootNamespace)' == ''">$(MSBuildProjectName.Replace(" ", "_"))</RootNamespace>
              </PropertyGroup>
              <Target Name="DispatchToInnerBuilds">
                <MSBuild Projects="$(MSBuildProjectFile)" Properties="TargetFramework=%(Inner.Identity);Handed=1" />
                <ItemGroup><Inner Include="a"><AdditionalProperties>HandedToo=1</AdditionalProperties><Platform>$(Unheard.Trim())</Platform></Inner></ItemGroup>
                <Find><Output TaskParameter="Path" PropertyName="Found" /></Find>
              </Target>
            </Project>
            """);

        return temp.Combine("dotnet");
    }

    /// <summary>
    /// Which variables a name made of properties can come to is told in work linear in what the files write, however many
    /// texts it can come to: each property here is the one before it twice, so the texts double at each, and none is made;
    /// and so are the items of a list of them all. Red where a property's values are read again for each that names it.
    /// </summary>
    [Fact]
    public void TheVariablesANameMadeOfPropertiesCanBe_AreToldInWorkLinearInTheValues_HoweverManyTextsTheyCanCome()
    {
        var named = (Within: false, Out: true, Every: (string?)string.Empty);

        LinearWork.Holds(
            size =>
            {
                var text = "<Project><PropertyGroup><P0000>MY</P0000>"
                    + string.Concat(Enumerable.Range(1, size).Select(at => $"<P{at:D4}>$(P{at - 1:D4})$(P{at - 1:D4})</P{at:D4}>"))
                    + $"<TargetFrameworks>{string.Concat(Enumerable.Range(0, size).Select(at => $"$(P{at:D4}) ; "))}</TargetFrameworks>"
                    + $"</PropertyGroup><A>$([System.Environment]::GetEnvironmentVariable('$(P{size:D4})_HOME'))$([System.Environment]::GetEnvironmentVariable('$(TargetFramework)_DIR'))</A></Project>";
                return () =>
                {
                    var made = new MadeVariables();
                    _ = BuildAdapters.For("dotnet").VariablesNamedIn(text, made);
                    var settled = made.Settle(_ => [], []);
                    named = (settled.Names("MYMY_HOME"), settled.Names("OUR_HOME"), settled.Every);
                };
            },
            10,
            "telling what a name made of properties can be");

        Assert.Equal((true, false, null), named);
    }

    /// <summary>
    /// A read of a CMake file whose variable no text names is of each its name can come to by every value the tree's files,
    /// its presets and the configuration's own entries give what it is made of, whatever condition stands over one: a
    /// <c>set</c>, here or where a function was called, a cache entry, an item a loop goes through, what each call hands a
    /// parameter, <c>ARGN</c> and what a module parses of it among them, a list put together, and a variable named by
    /// another's value, a list's items a function of the tree is called with to judge or make anew. One that can be another
    /// too, as something gives what it is made of a value no file tells - CMake itself, whatever a toolchain file writes for
    /// that variable too, a command of its own called by a name that is made, a cache loaded from elsewhere, or a package the
    /// tree finds - is said,
    /// once, by the file it stands in, and has no other variable count. Red where a read is dropped, or is said though every
    /// value is told.
    /// </summary>
    /// <param name="first">What the first file of the tree holds.</param>
    /// <param name="second">What the second holds.</param>
    /// <param name="recorded">The variables recorded.</param>
    /// <param name="untracked">The reads said, parted by a bar.</param>
    [Theory]
    [InlineData("if(WIN32)\nset(X A)\nelse()\nset(X B CACHE STRING \"a name\" FORCE)\nendif()", "find_package(${X} REQUIRED)", "A_DIR|B_DIR", "")]
    [InlineData("set(CACHE{X} TYPE STRING HELP \"a name\" VALUE A)\nset_property(CACHE Y PROPERTY VALUE MY)\noption(Z \"z\" B)", "find_package(${X})\nif(DEFINED ENV{${Y}_HOME})\nendif()\nfind_dependency($CACHE{Z})", "A_DIR|B_DIR|MY_HOME", "")]
    [InlineData("foreach(p A B)\nfind_package(${p})\nendforeach()", "", "A_DIR|B_DIR", "")]
    [InlineData("set(NAMES A)\nlist(APPEND NAMES B C)", "foreach(p IN LISTS NAMES ITEMS MY)\nfind_package(${p})\nset(D $ENV{${p}_HOME})\nendforeach()", "A_DIR|B_DIR|C_DIR|MY_HOME", "")]
    [InlineData("foreach(p q IN ZIP_LISTS As Bs)\nfind_package(${p})\nset(D $ENV{${q}_HOME})\nendforeach()", "set(As A B)\nset(Bs MY)", "A_DIR|B_DIR|MY_HOME", "")]
    [InlineData("function(need name)\nfind_package(${name} ${ARGN})\nendfunction()", "need(A REQUIRED)\nNEED(B ${Unknown})", "A_DIR|B_DIR", "")]
    [InlineData("function(need of name)\nfind_package(${name})\nendfunction()", "need(${Unknown} A)", "A_DIR", "'find_package(${name})' in '1.cmake'")]
    [InlineData("function(need of name)\nfind_package(${name})\nendfunction()\nset(L B C)", "need(${L} A)", "A_DIR|B_DIR|C_DIR", "")]
    [InlineData("function(need name of)\nfind_package(${name})\nendfunction()", "need(A ${Unknown})", "A_DIR", "")]
    [InlineData("function(need)\nfind_package(${ARGV0})\nendfunction()", "need(A ${Unknown})", "A_DIR", "")]
    [InlineData("function(need name of)\nfind_package(${name})\nset(D ${ARGV0})\nendfunction()", "need(A ${Unknown})", "A_DIR", "")]
    [InlineData("function(need)\nfind_package(${ARGV1})\nendfunction()", "need(${Unknown} A)", "A_DIR", "'find_package(${ARGV1})' in '1.cmake'")]
    [InlineData("function(need)\nfind_package(${ARGV1})\nendfunction()", "need(${Unknown})", "", "'find_package(${ARGV1})' in '1.cmake'")]
    [InlineData("function(need)\nfind_package(${ARGV1})\nendfunction()\nset(L A B)", "need(${L})", "A_DIR|B_DIR", "")]
    [InlineData("macro(need)\nforeach(p ${ARGN})\nfind_package(${p})\nendforeach()\nfind_package(${ARGV1})\nendmacro()", "need(A B)\ncmake_language(DEFER CALL need C)", "A_DIR|B_DIR|C_DIR", "")]
    [InlineData("function(use name)\nset(one PACKAGE)\ncmake_parse_arguments(USE \"QUIET\" \"${one}\" \"HOMES\" ${ARGN})\nfind_package(${USE_PACKAGE})\nforeach(h ${USE_HOMES})\nset(D $ENV{${h}_HOME})\nendforeach()\nendfunction()", "use(x QUIET PACKAGE A HOMES MY)", "A_DIR|MY_HOME", "")]
    [InlineData("function(name_of out)\nset(${out} MY PARENT_SCOPE)\nendfunction()", "name_of(X)\nset(D \"$ENV{${X}_HOME}\")", "MY_HOME", "")]
    [InlineData("function(name_of out)\nset(${out} MY PARENT_SCOPE)\nendfunction()", "name_of(X)\nset(Y A)\nset(D $ENV{${Y}_HOME})", "", "")]
    [InlineData("function(give name)\nset(name A PARENT_SCOPE)\nendfunction()", "give(${Unknown})\nfind_package(${name})", "A_DIR", "")]
    [InlineData("function(outer name)\ninner()\nendfunction()\nouter(A)", "function(inner)\nfind_package(${name})\nendfunction()", "A_DIR", "")]
    [InlineData("function(name_of out)\ninner(result)\nset(${out} ${result} PARENT_SCOPE)\nendfunction()\nfunction(inner result)\nset(${result} A PARENT_SCOPE)\nendfunction()", "name_of(X)\nfind_package(${X})", "A_DIR", "")]
    [InlineData("{\"configurePresets\":[{\"name\":\"a\",\"cacheVariables\":{\"X\":\"A\",\"Y\":{\"type\":\"STRING\",\"value\":\"B\"}},\"environment\":{\"Z\":\"C\"}}]}", "find_package(${X})\nfind_package(${Y})\nfind_package(${Z})", "A_DIR|B_DIR", "'find_package(${Z})' in '2.cmake'")]
    [InlineData("{\"configurePresets\":[{\"cacheVariables\":{\"X\":\"$env{Other}\"}}]}", "find_package(${X})", "Other", "'find_package(${X})' in '2.cmake'")]
    [InlineData("find_package(${Chosen})", "", "C_DIR", "")]
    [InlineData("set(X ${X} A)\nset(X \"${X};B\")", "find_package(${X})", "A_DIR|B_DIR", "")]
    [InlineData("set(X Y)\nset(Y MY)", "set(D $ENV{${${X}}_HOME})", "MY_HOME", "")]
    [InlineData("set(X M B)\nset(Z \"A;Q${X}\")\nstring(APPEND Y M Y)", "find_package(${Z})\nset(D $ENV{${Y}_HOME})", "A_DIR|B_DIR|MY_HOME", "")]
    [InlineData("function(use a b)\nset(D $ENV{${b}_HOME})\nendfunction()", "set(L A MY)\nuse(${L})", "MY_HOME", "")]
    [InlineData("find_path(D x.h HINTS ENV ${X} PATHS ENV Other)", "set(X MY_HOME)", "MY_HOME|Other", "")]
    [InlineData("# find_package(${X})\n#[[ $ENV{${Y}} ]]", "", "", "")]
    [InlineData("find_package(${X})\nFind_Package( ${X} REQUIRED)\nfind_package(${X})", "set(x A)", "", "'find_package(${X})' in '1.cmake'|'Find_Package(${X})' in '1.cmake'")]
    [InlineData("set(X A)\nstring(TOUPPER \"${Unknown}\" X)", "find_package(${X})", "A_DIR", "'find_package(${X})' in '2.cmake'")]
    [InlineData("set(X A)\nset(Y A)\nfrom_elsewhere(X)\nfrom_here(Y)\nmessage(Y)", "function(from_here v)\nendfunction()\nfind_package(${X})\nfind_package(${Y})", "A_DIR", "'find_package(${X})' in '2.cmake'")]
    [InlineData("set(X A)\nexecute_process(COMMAND x OUTPUT_VARIABLE X)\nset(Y B)\nfile(READ f Y)\nset(Z C)\nlist(LENGTH Z n)", "find_package(${X})\nfind_package(${Y})\nfind_package(${Z})", "A_DIR|B_DIR|C_DIR", "'find_package(${X})' in '2.cmake'|'find_package(${Y})' in '2.cmake'")]
    [InlineData("set(X A)\nset(${Unknown} B)", "find_package(${X})", "A_DIR|B_DIR", "")]
    [InlineData("set(X A)\nset(${Unknown}_X ${Unknown})", "find_package(${X})\nfind_package(${A_X})", "A_DIR", "'find_package(${A_X})' in '2.cmake'")]
    [InlineData("set(X A)\nset(${X}_X MY)", "set(D $ENV{${A_X}_HOME})", "MY_HOME", "'$ENV{${A_X}_HOME}' in '2.cmake'")]
    [InlineData("foreach(name A)\nfind_package(${name})\nendforeach()", "function(other name)\nendfunction()\nother(${Unknown})", "A_DIR", "")]
    [InlineData("foreach(i RANGE 3)\nset(D $ENV{MY${i}})\nendforeach()", "set(D $ENV{A$ENV{Other$ENV{${Unknown}}}})", "", "'$ENV{MY${i}}' in '1.cmake'|'$ENV{A$ENV{Other$ENV{${Unknown}}}}' in '2.cmake'")]
    [InlineData("set(CMAKE_SYSTEM_PROCESSOR MY)", "set(D $ENV{${CMAKE_SYSTEM_PROCESSOR}_HOME})", "MY_HOME", "'$ENV{${CMAKE_SYSTEM_PROCESSOR}_HOME}' in '2.cmake'")]
    [InlineData("set(WIN32 A)\nset(Win32 B)", "find_package(${WIN32})\nfind_package(${Win32})", "A_DIR|B_DIR", "'find_package(${WIN32})' in '2.cmake'")]
    [InlineData("set(CMAKE_SYSTEM_NAME X)\nset(${CMAKE_SYSTEM_NAME} A)", "set(Y B)\nfind_package(${Y})", "A_DIR|B_DIR", "")]
    [InlineData("set(CMAKE_SYSTEM_NAME X)\nset(X A)", "find_package(${${CMAKE_SYSTEM_NAME}})", "A_DIR", "'find_package(${${CMAKE_SYSTEM_NAME}})' in '2.cmake'")]
    [InlineData("project(MY)", "set(D $ENV{${PROJECT_NAME}_HOME})\nset(D $ENV{${CMAKE_PROJECT_NAME}_HOME})", "MY_HOME", "")]
    [InlineData("project(x VERSION 2.1 DESCRIPTION MY)", "find_package(Q${x_VERSION_MAJOR})\nset(D $ENV{${PROJECT_DESCRIPTION}_HOME})\nfind_package(A${CMAKE_PROJECT_VERSION_TWEAK})", "A_DIR|MY_HOME|Q2_DIR", "")]
    [InlineData("project(x VERSION 2024.01)", "find_package(Q${x_VERSION_MINOR})\nfind_package(P${PROJECT_VERSION})\nfind_package(R${CMAKE_PROJECT_VERSION_MAJOR})", "P2024.01_DIR|P2024.1_DIR|Q01_DIR|Q1_DIR|R2024_DIR", "")]
    [InlineData("project(x VERSION 1.00)", "find_package(Q${x_VERSION_MINOR})", "Q00_DIR|Q0_DIR", "")]
    [InlineData("project(x VERSION 04294967296.1)", "find_package(Q${x_VERSION_MAJOR})\nfind_package(R${x_VERSION_MINOR})\nfind_package(P${PROJECT_VERSION})", "Q04294967296_DIR|R1_DIR", "'find_package(Q${x_VERSION_MAJOR})' in '2.cmake'|'find_package(P${PROJECT_VERSION})' in '2.cmake'")]
    [InlineData("project(x ${Unknown})", "find_package(A${PROJECT_VERSION})", "A_DIR", "'find_package(A${PROJECT_VERSION})' in '2.cmake'")]
    [InlineData("project(x)\nset(x_SOURCE_DIR A)\nset(y_SOURCE_DIR B)", "find_package(${x_SOURCE_DIR})\nfind_package(${y_SOURCE_DIR})", "A_DIR|B_DIR", "'find_package(${x_SOURCE_DIR})' in '2.cmake'")]
    [InlineData("find_package(OpenSSL)\nset(OPENSSL_VERSION A)\nset(OpenSSLs B)", "find_package(${OPENSSL_VERSION})\nfind_package(${OpenSSLs})", "A_DIR|B_DIR", "'find_package(${OPENSSL_VERSION})' in '2.cmake'")]
    [InlineData("foreach(p x)\nfind_package(${p})\nendforeach()\nset(x_VERSION A)\nset(y_VERSION B)", "find_package(${x_VERSION})\nfind_package(${y_VERSION})", "A_DIR|B_DIR", "'find_package(${x_VERSION})' in '2.cmake'")]
    [InlineData("foreach(i 5 6)\nfind_package(Qt${i})\nendforeach()\nset(Qt5_HOW A)", "find_package(${Qt5_HOW})", "A_DIR", "'find_package(${Qt5_HOW})' in '2.cmake'")]
    [InlineData("cmake_language(CALL find_package A)\ncmake_language(EVAL CODE \"find_package(B)\")", "", "A_DIR", "'cmake_language(EVAL)' in '1.cmake'")]
    [InlineData("set(X C CACHE STRING \"\")\nset_property(CACHE X PROPERTY VALUE A B)", "foreach(p IN LISTS X)\nfind_package(${p})\nendforeach()", "A_DIR|B_DIR|C_DIR", "")]
    [InlineData("set(X C CACHE STRING \"\")\nset_property(CACHE X APPEND PROPERTY VALUE MY)", "set(D \"$ENV{${X}_HOME}\")", "MY_HOME", "")]
    [InlineData("set(X Q CACHE STRING \"\")\nset_property(CACHE X Y APPEND_STRING PROPERTY VALUE 2)", "find_package(${X})", "Q2_DIR", "")]
    [InlineData("set(X C CACHE STRING \"\")\nset_property(CACHE X PROPERTY STRINGS A B)", "find_package(${X})", "C_DIR", "")]
    [InlineData("set(e X)\nset_property(CACHE ${e} PROPERTY VALUE A)", "find_package(${X})", "A_DIR", "")]
    [InlineData("set(X C CACHE STRING \"\")\nset_property(CACHE X ${Unknown})", "find_package(${X})", "C_DIR", "'find_package(${X})' in '2.cmake'")]
    [InlineData("set(X \"\")\nmacro(query out)\npkg_get_variable(${out} zlib prefix)\nendmacro()\nquery(X)", "set(D $ENV{MY${X}_HOME})", "MY_HOME", "'$ENV{MY${X}_HOME}' in '2.cmake'")]
    [InlineData("set(X A)\nset(of X)\nfrom_here(${of})\nfrom_here(${Unknown})", "function(from_here v)\nendfunction()\nfind_package(${X})", "A_DIR", "")]
    [InlineData("set(X A)\nfrom_elsewhere(${Unknown})", "find_package(${X})", "A_DIR", "'find_package(${X})' in '2.cmake'")]
    [InlineData("project(x)\nset(X A)\nset(here ${CMAKE_CURRENT_SOURCE_DIR})\nfrom_elsewhere(${here} ${PROJECT_SOURCE_DIR} \"${Unknown}-${Unknown}\")", "find_package(${X})", "A_DIR", "")]
    [InlineData("set(a/b A)\nfrom_elsewhere(${CMAKE_SOURCE_DIR})", "find_package(B${CMAKE_SOURCE_DIR})\nfind_package(${a/b})", "A_DIR|B_DIR", "'find_package(B${CMAKE_SOURCE_DIR})' in '2.cmake'|'find_package(${a/b})' in '2.cmake'")]
    [InlineData("set(X A)\nfile(GLOB found ${CMAKE_SOURCE_DIR}/*.c)\nfrom_elsewhere(app ${found})", "find_package(${X})", "A_DIR", "")]
    [InlineData("set(X A)\nfile(GLOB found RELATIVE ${CMAKE_SOURCE_DIR} *.c)\nfrom_elsewhere(app ${found})", "find_package(${X})", "A_DIR", "'find_package(${X})' in '2.cmake'")]
    [InlineData("set(X A)\ncmake_path(CONVERT \"${in}\" TO_CMAKE_PATH_LIST X NORMALIZE)", "find_package(${X})", "A_DIR", "'find_package(${X})' in '2.cmake'")]
    [InlineData("set(X A)\ncmake_path(APPEND X b OUTPUT_VARIABLE Y)\ncmake_path(GET X FILENAME Y)", "find_package(${X})", "A_DIR", "")]
    [InlineData("set(L A)\nlist(PREPEND L B)", "foreach(p IN LISTS L)\nfind_package(${p})\nendforeach()", "A_DIR|B_DIR", "")]
    [InlineData("set(L A)\nlist(INSERT L 0 B)", "foreach(p IN LISTS L)\nfind_package(${p})\nendforeach()", "A_DIR|B_DIR", "")]
    [InlineData("set(L A B)\nlist(GET L 1 X)", "find_package(${X})", "A_DIR|B_DIR", "")]
    [InlineData("set(L A B)\nlist(SUBLIST L 0 1 X)", "foreach(p IN LISTS X)\nfind_package(${p})\nendforeach()", "A_DIR|B_DIR", "")]
    [InlineData("set(L A B)\nlist(POP_BACK L X)", "find_package(${X})", "A_DIR|B_DIR", "")]
    [InlineData("set(L A B)\nlist(POP_FRONT L X)", "find_package(${X})", "A_DIR|B_DIR", "")]
    [InlineData("set(NAMES A)\nlist(TRANSFORM NAMES PREPEND Q)", "foreach(p IN LISTS NAMES)\nfind_package(${p})\nendforeach()", "A_DIR", "'find_package(${p})' in '2.cmake'")]
    [InlineData("set(L A B)\nlist(TRANSFORM L APPLY suffixed)", "function(suffixed item out)\nfind_package(${item})\nset(${out} ${item} PARENT_SCOPE)\nendfunction()", "A_DIR|B_DIR", "")]
    [InlineData("set(L A)\nlist(TRANSFORM L APPEND 2 PREDICATE keep)", "function(keep item out)\nfind_package(${item})\nendfunction()", "A_DIR", "")]
    [InlineData("set(L A)\nif(x)\nset(L B)\nendif()\nlist(TRANSFORM L APPLY keep)", "function(keep item out)\nfind_package(${item})\nendfunction()", "A_DIR|B_DIR", "'find_package(${item})' in '2.cmake'")]
    [InlineData("set(L A CACHE STRING \"\")\nset(L)\nlist(TRANSFORM L APPLY keep)", "function(keep item out)\nfind_package(${item})\nendfunction()", "A_DIR", "'find_package(${item})' in '2.cmake'")]
    [InlineData("set(L A)\nlist(APPEND L B)\nlist(TRANSFORM L APPLY keep)", "function(keep item out)\nfind_package(${item})\nendfunction()", "A_DIR|B_DIR", "")]
    [InlineData("set(L A)\ncmake_language(DEFER CALL set L B)\nlist(TRANSFORM L APPLY keep)", "function(keep item out)\nfind_package(${item})\nendfunction()", "A_DIR|B_DIR", "'find_package(${item})' in '2.cmake'")]
    [InlineData("set(L A)\ncmake_language(DEFER CALL cmake_language CALL set L B)\nlist(TRANSFORM L APPLY keep)", "function(keep item out)\nfind_package(${item})\nendfunction()", "A_DIR|B_DIR", "'find_package(${item})' in '2.cmake'")]
    [InlineData("set(L A)\nset(L B CACHE STRING \"\" FORCE)\nlist(TRANSFORM L APPLY keep)", "function(keep item out)\nfind_package(${item})\nendfunction()", "A_DIR|B_DIR", "'find_package(${item})' in '2.cmake'")]
    [InlineData("set(L A)\nother()\nlist(TRANSFORM L APPLY keep)", "function(other)\nset(L B PARENT_SCOPE)\nendfunction()\nfunction(keep item out)\nfind_package(${item})\nendfunction()", "A_DIR|B_DIR", "'find_package(${item})' in '2.cmake'")]
    [InlineData("set(L A)\nlist(GET L 0 X)\nset(L B)", "find_package(${X})", "A_DIR", "")]
    [InlineData("set(L A)\n_list(APPEND d x)\nlist(GET L 0 X)", "macro(_list)\nset(L B)\nendmacro()\nfind_package(${X})", "A_DIR|B_DIR", "")]
    [InlineData("set(L A)\n_list(APPEND d x)\nlist(APPEND L C)\nlist(GET L 0 X)", "macro(_list)\nset(L B)\nendmacro()\nfind_package(${X})", "A_DIR|B_DIR|C_DIR", "")]
    [InlineData("set(L A)\n_list(APPEND d x)\nset(L C)\nlist(GET L 0 X)", "macro(_list)\nset(L B)\nendmacro()\nfind_package(${X})", "C_DIR", "")]
    [InlineData("set(L A)\nset(d 1)\nlist(GET L 0 X)", "function(cb)\nset(L B PARENT_SCOPE)\nendfunction()\nvariable_watch(d cb)\nfind_package(${X})", "A_DIR|B_DIR", "")]
    [InlineData("function(cb)\nset(L B PARENT_SCOPE)\nendfunction()\nvariable_watch(d cb)\nset(L A)\nset(d 1)\nlist(GET L 0 X)", "find_package(${X})", "A_DIR|B_DIR", "")]
    [InlineData("function(cb)\nset(L B PARENT_SCOPE)\nendfunction()\nforeach(i 1 2)\nset(L A)\nset(d 1)\nlist(GET L 0 X)\nvariable_watch(d cb)\nendforeach()", "find_package(${X})", "A_DIR|B_DIR", "")]
    [InlineData("set(L A)\nlist(SUBLIST L 0 1 X)\nset(L B)", "foreach(p IN LISTS X)\nfind_package(${p})\nendforeach()", "A_DIR", "")]
    [InlineData("set(L A)\nlist(POP_BACK L X)\nset(L B)", "find_package(${X})", "A_DIR", "")]
    [InlineData("set(L A)\nlist(FILTER L INCLUDE PREDICATE keep)\nset(L B)", "function(keep item out)\nfind_package(${item})\nendfunction()", "A_DIR", "")]
    [InlineData("set(L A)\nlist(SORT L COMPARATOR before)\nset(L B)", "function(before a b out)\nfind_package(${b})\nendfunction()", "A_DIR", "")]
    [InlineData("set(L p)\n_list(APPEND d x)\nlist(GET L 0 X)\nfind_package(${${X}})", "set(p A)\nset(q B)\nmacro(_list)\nset(L q)\nendmacro()", "A_DIR|B_DIR", "")]
    [InlineData("set(L p)\n_list(APPEND d x)\nlist(GET L 0 X)\nset(${X} C)", "set(p A)\nmacro(_list)\nset(L q)\nendmacro()\nfind_package(${q})", "C_DIR", "")]
    [InlineData("set(X A)\nset(L B)\nlist(FILTER L INCLUDE PREDICATE keep)", "function(keep item out)\nfind_package(${item})\nset(${out} TRUE PARENT_SCOPE)\nendfunction()\nfind_package(${X})", "A_DIR|B_DIR", "")]
    [InlineData("set(L A B)\nlist(SORT L COMPARATOR before)", "function(before a b out)\nfind_package(${b})\nendfunction()", "A_DIR|B_DIR", "")]
    [InlineData("function(use name)\ncmake_parse_arguments(PARSE_ARGV 1 USE \"\" \"PACKAGE\" \"\")\nfind_package(${USE_PACKAGE})\nendfunction()", "use(x PACKAGE A)", "A_DIR", "")]
    [InlineData("function(${Unknown} name)\nfind_package(${name})\nendfunction()", "", "", "'find_package(${name})' in '1.cmake'")]
    [InlineData("set(X A)\nset(c set)\ncmake_language(CALL ${c} X B)", "find_package(${X})", "A_DIR|B_DIR", "")]
    [InlineData("set(c find_package)\ncmake_language(CALL ${c} A)", "", "A_DIR", "")]
    [InlineData("set(c cmake_language)\ncmake_language(CALL ${c} CALL find_package A)", "", "A_DIR", "")]
    [InlineData("set(how EVAL)\ncmake_language(${how} CODE \"find_package(A)\")", "", "", "'cmake_language(EVAL)' in '1.cmake'")]
    [InlineData("set(how CODE EVAL)\ncmake_language(${how} \"find_package(A)\")", "", "", "'cmake_language(${how})' in '1.cmake'")]
    [InlineData("set(X A)\nset(c set)\nmessage(hi)\ncmake_language(CALL ${c} X B)", "find_package(${X})", "A_DIR", "'cmake_language(CALL ${c})' in '1.cmake'|'find_package(${X})' in '2.cmake'")]
    [InlineData("set(X A)\nset(c set)\ncmake_language(DEFER CALL ${c} X B)", "find_package(${X})", "A_DIR", "'cmake_language(CALL ${c})' in '1.cmake'|'find_package(${X})' in '2.cmake'")]
    [InlineData("macro(_list)\nset(c find_package)\nendmacro()\nset(c message)\n_list(APPEND d x)\ncmake_language(CALL ${c} A)", "", "", "'cmake_language(CALL ${c})' in '1.cmake'")]
    [InlineData("set(c message)\n_list(APPEND d x)\ncmake_language(CALL ${c} A)", "macro(_list)\nset(c find_package)\nendmacro()", "", "'cmake_language(CALL ${c})' in '1.cmake'")]
    [InlineData("set(c message)\ncmake_language(CALL ${c} A)", "macro(set)\nendmacro()", "", "'cmake_language(CALL ${c})' in '1.cmake'")]
    [InlineData("function(f)\nset(c message)\n_list(APPEND d x)\ncmake_language(CALL ${c} A)\nendfunction()", "macro(_list)\nendmacro()", "", "'cmake_language(CALL ${c})' in '1.cmake'")]
    [InlineData("set(c message)\nlist(APPEND d x)\ncmake_language(CALL ${c} A)", "macro(_list)\nendmacro()", "", "")]
    [InlineData("_set(d x)\nset(c message)\ncmake_language(CALL ${c} A)\n_set(d x)", "macro(_set)\nendmacro()", "", "")]
    [InlineData("set(c message)\ncmake_language(CALL ${c} A)", "macro(${n})\nendmacro()", "", "'cmake_language(CALL ${c})' in '1.cmake'")]
    [InlineData("set(c message)\ncmake_language(CALL ${c} A)", "cmake_language(EVAL CODE \"x()\")", "", "'cmake_language(CALL ${c})' in '1.cmake'|'cmake_language(EVAL)' in '2.cmake'")]
    [InlineData("variable_watch(d cb)\nset(c message)\nset(d 1)\ncmake_language(CALL ${c} A)", "", "", "'cmake_language(CALL ${c})' in '1.cmake'")]
    [InlineData("function(f)\nset(c message)\ncmake_language(CALL ${c} A)\nendfunction()\nvariable_watch(d cb)", "", "", "'cmake_language(CALL ${c})' in '1.cmake'")]
    [InlineData("set(c message)\ncmake_language(CALL ${c} A)", "variable_watch(d cb)", "", "'cmake_language(CALL ${c})' in '1.cmake'")]
    [InlineData("foreach(i 1 2)\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)\nendforeach()", "", "", "'cmake_language(CALL ${c})' in '1.cmake'")]
    [InlineData("set(c find_package CACHE STRING \"\")\nset(c message)\ncmake_language(CALL $CACHE{c} A)", "", "", "'cmake_language(CALL $CACHE{c})' in '1.cmake'")]
    [InlineData("set(how DEFER)\nlist(POP_BACK how)\ncmake_language(${how} EVAL CODE \"find_package(A)\")", "", "", "'cmake_language(${how})' in '1.cmake'")]
    [InlineData("set(c message)\nlist(POP_FRONT c)\ncmake_language(CALL ${c} find_package A)", "", "", "'cmake_language(CALL ${c})' in '1.cmake'")]
    [InlineData("set(c message)\nlist(REMOVE_ITEM c message)\ncmake_language(CALL ${c} find_package A)", "", "", "'cmake_language(CALL ${c})' in '1.cmake'")]
    [InlineData("set(c message)\nlist(REMOVE_AT c 0)\ncmake_language(CALL ${c} find_package A)", "", "", "'cmake_language(CALL ${c})' in '1.cmake'")]
    [InlineData("set(c message)\nlist(FILTER c EXCLUDE REGEX m)\ncmake_language(CALL ${c} find_package A)", "", "", "'cmake_language(CALL ${c})' in '1.cmake'")]
    [InlineData("set(n c)\nset(c message)\nlist(POP_BACK ${n})\ncmake_language(CALL ${c} find_package A)", "", "", "'cmake_language(CALL ${c})' in '1.cmake'")]
    [InlineData("set(c find_package)\nlist(SORT c)\ncmake_language(CALL ${c} A)", "", "A_DIR", "")]
    [InlineData("set(c message)\nlist(POP_BACK c)\nset(c find_package)\ncmake_language(CALL ${c} A)", "", "A_DIR", "")]
    [InlineData("set(X A)\ncmake_language(${MY_HOME} X B)", "find_package(${X})", "A_DIR", "'cmake_language(${MY_HOME})' in '1.cmake'|'find_package(${X})' in '2.cmake'")]
    [InlineData("cmake_language(DEFER CALL cmake_language CALL find_package A)\ncmake_language(CALL cmake_language DEFER CALL find_package B)", "", "A_DIR|B_DIR", "")]
    [InlineData("macro(need)\nfind_package(${ARGV0})\nendmacro()", "cmake_language(DEFER CALL cmake_language DEFER ID CALL CALL need C)", "C_DIR", "")]
    [InlineData("cmake_language(DEFER CALL cmake_language CALL set X B)", "find_package(${X})", "B_DIR", "")]
    [InlineData("cmake_language(DEFER CALL cmake_language EVAL CODE \"find_package(A)\")", "", "", "'cmake_language(EVAL)' in '1.cmake'")]
    [InlineData("cmake_language(${MY_HOME} ID CALL CALL find_package A)", "", "A_DIR", "'cmake_language(${MY_HOME})' in '1.cmake'")]
    [InlineData("set(PX A)\nset(PY B)\nload_cache(Y READ_WITH_PREFIX P X)", "find_package(${PX})\nfind_package(${PY})", "A_DIR|B_DIR", "'find_package(${PX})' in '2.cmake'")]
    [InlineData("set(X A)\nload_cache(Y INCLUDE_INTERNALS Z)", "find_package(${X})", "A_DIR", "'find_package(${X})' in '2.cmake'")]
    [InlineData("set(D_X A)\nset(DX B)\nfile(GET_RUNTIME_DEPENDENCIES EXECUTABLES Y CONFLICTING_DEPENDENCIES_PREFIX D)", "find_package(${D_X})\nfind_package(${DX})", "A_DIR|B_DIR", "'find_package(${D_X})' in '2.cmake'")]
    [InlineData("set(R_X A)\nset(RX B)\ncmake_host_system_information(RESULT R QUERY DISTRIB_INFO)", "find_package(${R_X})\nfind_package(${RX})", "A_DIR|B_DIR", "'find_package(${R_X})' in '2.cmake'")]
    public void ACMakeReadWhoseVariableNoTextNames_IsOfEachItsFilesGiveIt_AndIsSaidWhereThatIsNotAll(string first, string second, string recorded, string untracked)
        => ReadOfCMake("1.cmake", first, second, recorded, untracked);

    /// <summary>
    /// A watch a file meets after what a row of set and list left a variable, or after a call a set tells, lets go of it where
    /// the file can run again, its watch met already: in any that is included, however often it is written to be, in a
    /// directory's own CMakeLists.txt, which two add_subdirectory can enter, and in the configured project's own top one where
    /// a command of the tree can run it - an include of a directory's, an add_subdirectory in a directory below whose source
    /// climbs, is rooted or is made (from tests, ${CMAKE_SOURCE_DIR} is tests), but not one made of a place it holds and names
    /// below it (${CMAKE_CURRENT_SOURCE_DIR}/src: not /. nor /sub/.., and not where the name holds none, ${UP}/tests), a
    /// file project() runs that can be a directory's - or in a loop or a function of it. That top's, which nothing can run
    /// again, runs once, whether it is the tree's root's or not - a root's CMakeLists.txt beside a top below it, which can run
    /// again, none of it - and that top is its directory's file as the tree's files are named, a / the path ends with no part
    /// of it, so its later watch lets go of nothing. So is where a project stands, and a place CMake sets on entering a directory
    /// (MadeValues.Set), though a command of the tree's run between does: by a call let go of, which can
    /// define one of any name. Red where either is asked of as the other (CMakeFile.Again), where a call let go of
    /// defines none (Settled.ReleaseRows), where the top's own flag is the root's file's key (CMakeFile.TopAgain), where
    /// the top is the configured path's text (CMakeFile.OfRun), or where an add_subdirectory's source is read otherwise
    /// (CMakeFile.Enters, MadeValues.EntersAbove).
    /// </summary>
    /// <param name="file">The file read first.</param>
    /// <param name="first">What it holds.</param>
    /// <param name="second">What 2.cmake, read after it, holds.</param>
    /// <param name="recorded">The variables recorded.</param>
    /// <param name="untracked">The reads said.</param>
    /// <param name="project">The configured project's path, from the tree's root.</param>
    /// <param name="then">The file read after it.</param>
    [Theory]
    [InlineData("CMakeLists.txt", "function(cb)\nset(L B PARENT_SCOPE)\nendfunction()\nset(L A)\nset(d 1)\nlist(GET L 0 X)\nvariable_watch(d cb)", "find_package(${X})", "A_DIR", "")]
    [InlineData("1.cmake", "function(cb)\nset(L B PARENT_SCOPE)\nendfunction()\nset(L A)\nset(d 1)\nlist(GET L 0 X)\nvariable_watch(d cb)", "find_package(${X})", "A_DIR|B_DIR", "")]
    [InlineData("CMakeLists.txt", "set(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(d cb)", "", "", "")]
    [InlineData("1.cmake", "set(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(d cb)", "", "", "'cmake_language(CALL ${c})' in '1.cmake'")]
    [InlineData("CMakeLists.txt", "foreach(i 1 2)\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)\nendforeach()", "", "", "'cmake_language(CALL ${c})' in 'CMakeLists.txt'")]
    [InlineData("CMakeLists.txt", "function(f)\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)\nendfunction()", "", "", "'cmake_language(CALL ${c})' in 'CMakeLists.txt'")]
    [InlineData("CMakeLists.txt", "set(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(d cb)", "include(CMakeLists.txt)", "", "'cmake_language(CALL ${c})' in 'CMakeLists.txt'")]
    [InlineData("sub/CMakeLists.txt", "function(cb)\nset(c find_package PARENT_SCOPE)\nendfunction()\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)", "add_subdirectory(sub a)\nadd_subdirectory(sub b)", "", "'cmake_language(CALL ${c})' in 'sub/CMakeLists.txt'")]
    [InlineData("1.cmake", "function(cb)\nunset(PROJECT_SOURCE_DIR PARENT_SCOPE)\nendfunction()\nproject(x)\nfind_package(B${PROJECT_SOURCE_DIR})\nvariable_watch(PROJECT_SOURCE_DIR cb)", "include(1.cmake)\ninclude(1.cmake)", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("sub/CMakeLists.txt", "function(cb)\nunset(CMAKE_SOURCE_DIR PARENT_SCOPE)\nendfunction()\nfind_package(B${CMAKE_SOURCE_DIR})\nvariable_watch(CMAKE_SOURCE_DIR cb)", "add_subdirectory(sub a)\nadd_subdirectory(sub b)", "B_DIR", "'find_package(B${CMAKE_SOURCE_DIR})' in 'sub/CMakeLists.txt'")]
    [InlineData("CMakeLists.txt", "function(cb)\nunset(PROJECT_SOURCE_DIR PARENT_SCOPE)\nendfunction()\nproject(x)\nfind_package(B${PROJECT_SOURCE_DIR})\nvariable_watch(PROJECT_SOURCE_DIR cb)", "", "", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("sub/CMakeLists.txt", "set(c message)\ncmake_language(CALL ${c} A)", "add_subdirectory(sub a)\nadd_subdirectory(sub b)", "", "")]
    [InlineData("a.cmake", "function(cb)\nset(c find_package PARENT_SCOPE)\nendfunction()\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)", "include(a.cmake)\ninclude(a.cmake)", "", "'cmake_language(CALL ${c})' in 'a.cmake'")]
    [InlineData("CMakeLists.txt", "set(L A)\nset(d 1)\nlist(GET L 0 X)\nset(c message)\n_list(APPEND d x)\ncmake_language(CALL ${c} hi)\nset(L B)", "macro(_list)\nendmacro()\nfind_package(${X})", "A_DIR|B_DIR", "'cmake_language(CALL ${c})' in 'CMakeLists.txt'")]
    [InlineData("CMakeLists.txt", "function(cb)\nset(c find_package PARENT_SCOPE)\nendfunction()\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)", "add_subdirectory(.. again)", "", "'cmake_language(CALL ${c})' in 'CMakeLists.txt'", ".", "sub/CMakeLists.txt")]
    [InlineData("CMakeLists.txt", "function(cb)\nset(c find_package PARENT_SCOPE)\nendfunction()\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)", "add_subdirectory(${CMAKE_SOURCE_DIR} again)", "", "'cmake_language(CALL ${c})' in 'CMakeLists.txt'", ".", "sub/CMakeLists.txt")]
    [InlineData("CMakeLists.txt", "function(cb)\nset(c find_package PARENT_SCOPE)\nendfunction()\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)", "add_subdirectory(/abs/src again)", "", "'cmake_language(CALL ${c})' in 'CMakeLists.txt'", ".", "sub/CMakeLists.txt")]
    [InlineData("CMakeLists.txt", "add_subdirectory(${CMAKE_CURRENT_SOURCE_DIR}/src)\nfunction(cb)\nset(c find_package PARENT_SCOPE)\nendfunction()\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)", "", "", "", ".")]
    [InlineData("CMakeLists.txt", "add_subdirectory(${CMAKE_CURRENT_SOURCE_DIR}/. again)\nfunction(cb)\nset(c find_package PARENT_SCOPE)\nendfunction()\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)", "", "", "'cmake_language(CALL ${c})' in 'CMakeLists.txt'", ".")]
    [InlineData("CMakeLists.txt", "add_subdirectory(${CMAKE_CURRENT_SOURCE_DIR}/sub/.. again)\nfunction(cb)\nset(c find_package PARENT_SCOPE)\nendfunction()\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)", "", "", "'cmake_language(CALL ${c})' in 'CMakeLists.txt'", ".")]
    [InlineData("tests/CMakeLists.txt", "function(cb)\nset(c find_package PARENT_SCOPE)\nendfunction()\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)", "add_subdirectory(${UP}/tests again)", "", "'cmake_language(CALL ${c})' in 'tests/CMakeLists.txt'", "tests", "tests/sub/CMakeLists.txt")]
    [InlineData("tests/CMakeLists.txt", "function(cb)\nset(c find_package PARENT_SCOPE)\nendfunction()\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)", "add_subdirectory(.. again)", "", "'cmake_language(CALL ${c})' in 'tests/CMakeLists.txt'", "tests", "tests/sub/CMakeLists.txt")]
    [InlineData("tests/CMakeLists.txt", "function(cb)\nset(c find_package PARENT_SCOPE)\nendfunction()\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)", "add_subdirectory(${CMAKE_SOURCE_DIR} again)", "", "'cmake_language(CALL ${c})' in 'tests/CMakeLists.txt'", "tests", "tests/sub/CMakeLists.txt")]
    [InlineData("tests/CMakeLists.txt", "add_subdirectory(src)\n" + "function(cb)\nset(c find_package PARENT_SCOPE)\nendfunction()\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)", "", "", "", "tests")]
    [InlineData("app/CMakeLists.txt", "function(cb)\nset(c find_package PARENT_SCOPE)\nendfunction()\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)", "", "", "", "app")]
    [InlineData("app/CMakeLists.txt", "function(cb)\nset(c find_package PARENT_SCOPE)\nendfunction()\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)", "", "", "", "app", "CMakeLists.txt")]
    [InlineData("tests/CMakeLists.txt", "function(cb)\nset(c find_package PARENT_SCOPE)\nendfunction()\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)", "", "", "", "tests/")]
    [InlineData("CMakeLists.txt", "set(CMAKE_PROJECT_INCLUDE sub/CMakeLists.txt)\nproject(x)\n" + "function(cb)\nset(c find_package PARENT_SCOPE)\nendfunction()\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)", "", "", "'cmake_language(CALL ${c})' in 'CMakeLists.txt'", ".", "sub/CMakeLists.txt")]
    public void AWatchAFileMeetsLast_LetsGoOfWhatItReadBefore_WhereTheFileCanRunAgain(string file, string first, string second, string recorded, string untracked, string project = ".", string then = "2.cmake")
        => ReadOfCMake(file, first, second, recorded, untracked, then, projectPath: project);

    /// <summary>
    /// The configured project's own top is its directory's CMakeLists.txt as the tree's files are named, the two compared as
    /// the tree's file system finds names: a project whose path is spelt in another case than the tree lists its directory has
    /// that file for its top where names are found in any case, so the top's later watch lets go of nothing there; where they
    /// are found as spelt alone, that file is another directory's, which can run again. Red where the top is the configured
    /// path's text, compared exactly (CMakeFile.OfRun).
    /// </summary>
    [Fact]
    public void TheTopOfAProjectSpeltInAnotherCase_IsTheTreesFile_WhereItsFileSystemFindsNamesInAnyCase()
    {
        using var temp = new TempDirectory();

        var anyCase = PathCase.In(new HarnessFactory().FileSystem, temp.Path).Equals("a", "A");

        ReadOfCMake(
            "tests/CMakeLists.txt",
            "function(cb)\nset(c find_package PARENT_SCOPE)\nendfunction()\nset(c message)\ncmake_language(CALL ${c} A)\nvariable_watch(c cb)",
            string.Empty,
            string.Empty,
            anyCase ? string.Empty : "'cmake_language(CALL ${c})' in 'tests/CMakeLists.txt'",
            projectPath: "Tests",
            tree: temp.Path);
    }

    /// <summary>
    /// Where a project stands is set from the <c>project()</c> a file runs at its own level on, read in statement order, so a
    /// read of it after that call is never of none and <c>find_package(B${PROJECT_SOURCE_DIR})</c> names no <c>B_DIR</c>; a
    /// read before it, or after a command that can take it away, or one the call may not run before - in a function, a macro,
    /// a loop, a condition, a deferred call - or one CMake evaluates after what follows it - a <c>while</c>'s condition, again
    /// after each pass, and the words of a deferred call, at the directory's end, whether it is deferred decided from its
    /// evaluated words in order - a quoted DEFER or CALL, one a variable gives, an ID named CALL, an untold word, past which
    /// the call after a CALL is still read and any command can be defined - its own reads by name out of order too
    /// (CMakeFile.Deferring) - can be of none, and names <c>B_DIR</c>; a call not deferred reads its words
    /// in order. Each read is said, as no file tells the
    /// path. A command that gives every variable a prefix begins a value lets go of those it begins alone, never of the
    /// others (CMakeFile.ChangesBegun) - a prefix that starts with an underscore too (_x of _x_SOURCE_DIR); a package found
    /// lets go of all, by the text it runs (RunsOthers), the one owner. Red where a read after the call is of none, or where
    /// one of those can be no longer is, or a name that starts with an underscore is filed under none of its starts
    /// (CMakeFile.SetAs).
    /// </summary>
    /// <param name="text">The file.</param>
    /// <param name="recorded">The variables recorded, apart by <c>|</c>.</param>
    /// <param name="untracked">The reads said, apart by <c>|</c>.</param>
    [Theory]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_BINARY_DIR})", "", "'find_package(B${PROJECT_BINARY_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nfind_package(B${x_SOURCE_DIR})", "", "'find_package(B${x_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nfind_package(B${x_BINARY_DIR})", "", "'find_package(B${x_BINARY_DIR})' in '1.cmake'")]
    [InlineData("while(c)\nendwhile()\nif(c)\nblock()\nendblock()\nendif()\nforeach(i 1)\nendforeach()\nproject(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nset(Y A)\nmessage(${Y})\nunset(ENV{PROJECT_SOURCE_DIR})\nforeach(i 1)\nendforeach()\nif(c)\nfind_package(B${PROJECT_SOURCE_DIR})\nendif()", "", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("find_package(B${PROJECT_SOURCE_DIR})\nproject(x)", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("if(c)\nproject(x)\nendif()\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("block()\nproject(x)\nendblock()\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("foreach(i 1)\nproject(x)\nendforeach()\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("while(c)\nproject(x)\nendwhile()\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("macro(m)\nproject(x)\nendmacro()\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("cmake_language(DEFER CALL project x)\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(${Unknown})\nfind_package(B${x_SOURCE_DIR})", "B_DIR", "'find_package(B${x_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nfunction(f)\nfind_package(B${PROJECT_SOURCE_DIR})\nendfunction()", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nmacro(m)\nfind_package(B${PROJECT_SOURCE_DIR})\nendmacro()", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nforeach(i 1)\nfind_package(B${PROJECT_SOURCE_DIR})\nendforeach()", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nwhile(c)\nfind_package(B${PROJECT_SOURCE_DIR})\nendwhile()", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nwhile($ENV{MY${PROJECT_SOURCE_DIR}_HOME})\nunset(PROJECT_SOURCE_DIR)\nendwhile()", "MY_HOME", "'$ENV{MY${PROJECT_SOURCE_DIR}_HOME}' in '1.cmake'")]
    [InlineData("project(x)\ncmake_language(DEFER CALL find_package B${PROJECT_SOURCE_DIR})\nunset(PROJECT_SOURCE_DIR)", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\ncmake_language(\"DEFER\" CALL find_package B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\ncmake_language(DEFER \"CALL\" find_package B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nset(mode DEFER)\ncmake_language(${mode} CALL find_package B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\ncmake_language(DEFER ID CALL CALL find_package B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\ncmake_language(DEFER ID x CALL find_package B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\ncmake_language(${MY_HOME} CALL find_package B${PROJECT_SOURCE_DIR})", "B_DIR", "'cmake_language(${MY_HOME})' in '1.cmake'|'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\ncmake_language(${MY_HOME} CALL message hi)\nadd_library(a)\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'cmake_language(${MY_HOME})' in '1.cmake'|'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\ncmake_language(DEFER CALL cmake_language CALL find_package B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\ncmake_language(DEFER CALL cmake_language DEFER CALL find_package B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\ncmake_language(DEFER CALL list SUBLIST PROJECT_SOURCE_DIR 0 1 out)\ncmake_language(DEFER CALL find_package B${out})\nunset(PROJECT_SOURCE_DIR)", "B_DIR", "'find_package(B${out})' in '1.cmake'")]
    [InlineData("project(x)\ncmake_language(DEFER CALL cmake_language CALL list SUBLIST PROJECT_SOURCE_DIR 0 1 out)\ncmake_language(DEFER CALL find_package B${out})\nunset(PROJECT_SOURCE_DIR)", "B_DIR", "'find_package(B${out})' in '1.cmake'")]
    [InlineData("cmake_language(DEFER CALL cmake_language CALL project x)\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\ncmake_language(CALL find_package B${PROJECT_SOURCE_DIR})", "", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("macro(need)\nfind_package(${ARGV0})\nendmacro()\nproject(x)\ncmake_language(CALL ${MY_HOME} B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(${ARGV0})' in '1.cmake'|'cmake_language(CALL ${MY_HOME})' in '1.cmake'")]
    [InlineData("project(x)\nunset(PROJECT_SOURCE_DIR)\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nset(PROJECT_SOURCE_DIR)\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nset(PROJECT_SOURCE_DIR \"\" CACHE PATH \"\")\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nlist(REMOVE_ITEM PROJECT_SOURCE_DIR a)\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nlist(POP_BACK PROJECT_SOURCE_DIR)\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nlist(FILTER PROJECT_SOURCE_DIR EXCLUDE REGEX a)\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nget_property(PROJECT_SOURCE_DIR GLOBAL PROPERTY Y)\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nforeach(PROJECT_SOURCE_DIR a)\nendforeach()\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nset(D PROJECT_SOURCE_DIR)\nunset(${D})\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nother()\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\ninclude(other)\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nfind_package(A)\nfind_package(B${PROJECT_SOURCE_DIR})", "A_DIR|B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nfunction(f)\nset(PROJECT_SOURCE_DIR)\nendfunction()\nfind_package(B${PROJECT_SOURCE_DIR})", "", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\ncmake_host_system_information(RESULT Y QUERY DISTRIB_INFO)\nfind_package(B${PROJECT_SOURCE_DIR})", "", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\ncmake_host_system_information(RESULT PROJECT QUERY DISTRIB_INFO)\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(_x)\ncmake_host_system_information(RESULT _x QUERY DISTRIB_INFO)\nfind_package(B${_x_SOURCE_DIR})", "B_DIR", "'find_package(B${_x_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(_x)\nfile(GET_RUNTIME_DEPENDENCIES EXECUTABLES Y CONFLICTING_DEPENDENCIES_PREFIX _x)\nfind_package(B${_x_SOURCE_DIR})", "B_DIR", "'find_package(B${_x_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nfile(GET_RUNTIME_DEPENDENCIES EXECUTABLES Y CONFLICTING_DEPENDENCIES_PREFIX Z)\nfind_package(B${x_SOURCE_DIR})", "", "'find_package(B${x_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nfile(GET_RUNTIME_DEPENDENCIES EXECUTABLES Y CONFLICTING_DEPENDENCIES_PREFIX x)\nfind_package(B${x_SOURCE_DIR})", "B_DIR", "'find_package(B${x_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nadd_subdirectory(other)\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nvariable_watch(Y)\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\ncmake_language(EVAL CODE \"\")\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'cmake_language(EVAL)' in '1.cmake'|'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nset(c other)\ncmake_language(CALL ${c})\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nload_cache(Y READ_WITH_PREFIX P Z)\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    [InlineData("project(x)\nset(L a)\nlist(TRANSFORM L APPLY other)\nfind_package(B${PROJECT_SOURCE_DIR})", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in '1.cmake'")]
    public void AReadOfWhereAProjectStands_IsNeverOfNoneAfterTheProjectAFileRunsAsItStands_ReadInStatementOrder(string text, string recorded, string untracked)
        => ReadOfCMake("1.cmake", text, string.Empty, recorded, untracked);

    /// <summary>
    /// A text of the tree's own that runs at a command CMake has lets go of what CMake gave a place, decided once every file
    /// is read: a call, since the place was given, of a command the tree defines one of its name over, in any letter case
    /// (macro(add_library)) - not one before it, nor one the tree defines none of; a project() whose own includes the tree's
    /// files name a file by (Settled.Running: a variable whose name is made that can be none of theirs, or one given no value,
    /// names none) - those after it sets where the project stands for that place too, and those it reads as it enables its
    /// languages: the top's, the toolchain's and the rules' overrides, of C, of C++ and of each language it names, as an
    /// enable_language() after it reads them (CMakeFile.LanguageIncludes); those before it for the places CMake set before; a
    /// watch of a variable, whose command runs at a read of it, met in the file before the value
    /// was given - in a function's body too - or in another file, but not after it in the same; a function or a macro whose
    /// name is made, which can be any command, so every call can be of it; a text cmake_language(EVAL) runs, or a command it
    /// calls by a name that is untold, or a subcommand that is, which can define any command and watch any variable, and run
    /// the configured top again, so one after the read in that top's own file lets go of it too (CMakeFile.RunsUnread,
    /// CMakeFile.RunsAnyText) - a name the set before it tells is that command's, no other, but where a text of the tree's
    /// own can have run since that set (MadeValues.Tells); and a file none of
    /// those read (a.cmake, where 2.cmake is read), which can give a variable that names an include one. Red where a read
    /// across any is held (MadeValues.Standing, MadeValues.Calls, MadeValues.Watches, MadeValues.DefinesAnyCommand,
    /// Settled.Release), or where what one let go of can be is not followed as a name (Settled.ReleasePlaces) - one a
    /// project() includes only once a place let go of at another names that file too (Settled.Run) -, where what a name read
    /// through such a place is (${${PROJECT_SOURCE_DIR}}) is not told what it is let go of to (Settled.ReadThrough), or where a
    /// made name met at such a place before it is let go of is not taken up again past it (Settled.Edge: the include of z is
    /// named only through x's place, then y's).
    /// </summary>
    /// <param name="first">The file read first, a directory's CMakeLists.txt.</param>
    /// <param name="second">The one read after it, 2.cmake.</param>
    /// <param name="recorded">The variables recorded, apart by <c>|</c>.</param>
    /// <param name="untracked">The reads said, apart by <c>|</c>.</param>
    [Theory]
    [InlineData("project(x)\nadd_library(a)\nfind_package(B${PROJECT_SOURCE_DIR})", "", "", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(A${PROJECT_SOURCE_DIR})\nadd_library(a)\nfind_package(B${PROJECT_SOURCE_DIR})", "macro(add_library)\nendmacro()", "B_DIR", "'find_package(A${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'|'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${x_SOURCE_DIR}${PROJECT_SOURCE_DIR})", "", "", "'find_package(B${x_SOURCE_DIR}${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nadd_library(a)\nfind_package(B${PROJECT_SOURCE_DIR})", "macro(add_library)\nendmacro()", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nadd_library(a)\nset(${PROJECT_SOURCE_DIR} C)", "set(q A)\nmacro(add_library)\nset(PROJECT_SOURCE_DIR q)\nendmacro()\nfind_package(${q})", "A_DIR|C_DIR", "")]
    [InlineData("project(x)\nadd_library(a)\nfind_package(${${PROJECT_SOURCE_DIR}})", "set(q A)\nmacro(add_library)\nset(PROJECT_SOURCE_DIR q)\nendmacro()", "A_DIR", "'find_package(${${PROJECT_SOURCE_DIR}})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nadd_library(a)\nfind_package(B${PROJECT_SOURCE_DIR})", "function(ADD_LIBRARY)\nendfunction()", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})\nadd_library(a)", "macro(add_library)\nendmacro()", "", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nadd_library(a)\nfind_package(B${PROJECT_SOURCE_DIR})", "macro(add_executable)\nendmacro()", "", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("add_library(a)\nfind_package(B${CMAKE_SOURCE_DIR})", "macro(add_library)\nendmacro()", "B_DIR", "'find_package(B${CMAKE_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "macro(project)\nendmacro()", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "variable_watch(Y cb)", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("variable_watch(Y cb)\nproject(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("function(w)\nvariable_watch(Y cb)\nendfunction()\nw()\nproject(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})\nvariable_watch(Y cb)", "", "", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "set(CMAKE_PROJECT_INCLUDE a.cmake)", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "set(CMAKE_PROJECT_x_INCLUDE a.cmake)", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "set(CMAKE_PROJECT_y_INCLUDE a.cmake)", "", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "set(l C)\nset(CMAKE_${l}_FLAGS -O2)", "", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "set(CMAKE_PROJECT_INCLUDE \"\")", "", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "set(n INCLUDE)\nset(CMAKE_PROJECT_${n} 2.cmake)", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("set(n x)\nproject(${n})\nfind_package(B${PROJECT_SOURCE_DIR})", "", "", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "set(CMAKE_PROJECT_INCLUDE_BEFORE 2.cmake)", "", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "set(CMAKE_PROJECT_INCLUDE_BEFORE a.cmake)", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${CMAKE_SOURCE_DIR})", "set(CMAKE_PROJECT_INCLUDE_BEFORE a.cmake)", "B_DIR", "'find_package(B${CMAKE_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "set(CMAKE_PROJECT_TOP_LEVEL_INCLUDES a.cmake)", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "set(CMAKE_USER_MAKE_RULES_OVERRIDE a.cmake)", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "set(CMAKE_USER_MAKE_RULES_OVERRIDE_CXX a.cmake)", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "set(CMAKE_TOOLCHAIN_FILE a.cmake)", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "set(CMAKE_USER_MAKE_RULES_OVERRIDE_Fortran a.cmake)", "", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x LANGUAGES Fortran)\nfind_package(B${PROJECT_SOURCE_DIR})", "set(CMAKE_USER_MAKE_RULES_OVERRIDE_Fortran a.cmake)", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x LANGUAGES ${L})\nfind_package(B${PROJECT_SOURCE_DIR})", "set(CMAKE_USER_MAKE_RULES_OVERRIDE_Fortran a.cmake)", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nenable_language(${L})\nfind_package(B${PROJECT_SOURCE_DIR})", "set(CMAKE_USER_MAKE_RULES_OVERRIDE_Fortran a.cmake)", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nenable_language(Fortran)\nfind_package(B${PROJECT_SOURCE_DIR})", "set(CMAKE_USER_MAKE_RULES_OVERRIDE_Fortran a.cmake)", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})\nenable_language(Fortran)", "set(CMAKE_USER_MAKE_RULES_OVERRIDE_Fortran 2.cmake)", "", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})\nenable_language(Fortran)", "set(CMAKE_USER_MAKE_RULES_OVERRIDE_Fortran a.cmake)", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${CMAKE_SOURCE_DIR})", "set(CMAKE_PROJECT_TOP_LEVEL_INCLUDES a.cmake)", "B_DIR", "'find_package(B${CMAKE_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${CMAKE_SOURCE_DIR})", "set(CMAKE_PROJECT_x_INCLUDE_BEFORE a.cmake)", "B_DIR", "'find_package(B${CMAKE_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("set(n add_library)\nfunction(${n})\nendfunction()\nproject(x)\nadd_library(a)\nfind_package(B${PROJECT_SOURCE_DIR})", "", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nadd_library(a)\nfind_package(B${PROJECT_SOURCE_DIR})", "set(n add_library)\nmacro(${n})\nendmacro()", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nset(${PROJECT_SOURCE_DIR} C)", "set(CMAKE_PROJECT_INCLUDE 2.cmake)\nset(q A)\nset(PROJECT_SOURCE_DIR q)\nfind_package(${q})", "A_DIR|C_DIR", "")]
    [InlineData("cmake_language(EVAL CODE \"x()\")\nproject(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "", "B_DIR", "'cmake_language(EVAL)' in 'CMakeLists.txt'|'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "cmake_language(EVAL CODE \"x()\")", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'|'cmake_language(EVAL)' in '2.cmake'")]
    [InlineData("set(c variable_watch)\ncmake_language(CALL ${c} Y cb)\nproject(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "", "B_DIR", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("set(c message)\ncmake_language(CALL ${c} Y cb)\nproject(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "", "", "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("find_package(B${CMAKE_SOURCE_DIR})", "cmake_language(EVAL CODE \"x()\")", "B_DIR", "'find_package(B${CMAKE_SOURCE_DIR})' in 'CMakeLists.txt'|'cmake_language(EVAL)' in '2.cmake'")]
    [InlineData("find_package(B${CMAKE_SOURCE_DIR})\ncmake_language(EVAL CODE \"x()\")", "", "B_DIR", "'find_package(B${CMAKE_SOURCE_DIR})' in 'CMakeLists.txt'|'cmake_language(EVAL)' in 'CMakeLists.txt'")]
    [InlineData("set(c message)\n_list(APPEND d x)\ncmake_language(CALL ${c} hi)\nproject(x)\nfind_package(B${PROJECT_SOURCE_DIR})", "macro(_list)\nendmacro()", "B_DIR", "'cmake_language(CALL ${c})' in 'CMakeLists.txt'|'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfunction(f)\nset(c message)\n_list(APPEND d x)\ncmake_language(CALL ${c} hi)\nendfunction()\nadd_library(a)\nfind_package(B${PROJECT_SOURCE_DIR})", "macro(_list)\nendmacro()", "B_DIR", "'cmake_language(CALL ${c})' in 'CMakeLists.txt'|'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("find_package(B${CMAKE_SOURCE_DIR})", "macro(_list)\nendmacro()\nset(c message)\n_list(APPEND d x)\ncmake_language(CALL ${c} hi)", "B_DIR", "'find_package(B${CMAKE_SOURCE_DIR})' in 'CMakeLists.txt'|'cmake_language(CALL ${c})' in '2.cmake'")]
    [InlineData("find_package(B${CMAKE_SOURCE_DIR})", "cmake_language(CALL ${MY_HOME})", "B_DIR", "'find_package(B${CMAKE_SOURCE_DIR})' in 'CMakeLists.txt'|'cmake_language(CALL ${MY_HOME})' in '2.cmake'")]
    [InlineData("find_package(B${CMAKE_SOURCE_DIR})", "cmake_language(${MY_HOME})", "B_DIR", "'find_package(B${CMAKE_SOURCE_DIR})' in 'CMakeLists.txt'|'cmake_language(${MY_HOME})' in '2.cmake'")]
    [InlineData("project(x)\nfunction(f)\ncmake_language(EVAL CODE \"x()\")\nendfunction()\nadd_library(a)\nfind_package(B${PROJECT_SOURCE_DIR})", "", "B_DIR", "'cmake_language(EVAL)' in 'CMakeLists.txt'|'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfunction(f)\ncmake_language(CALL ${MY_HOME})\nendfunction()\nadd_library(a)\nfind_package(B${PROJECT_SOURCE_DIR})", "", "B_DIR", "'cmake_language(CALL ${MY_HOME})' in 'CMakeLists.txt'|'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'")]
    [InlineData("set(q A)\nset(CMAKE_PROJECT_x_INCLUDE 2.cmake)\nproject(x)\nset(${PROJECT_SOURCE_DIR} 2.cmake)\nproject(y)\nset(${PROJECT_SOURCE_DIR} C)\nfind_package(${q})", "if(DEFINED CMAKE_PROJECT_y_INCLUDE)\nset(PROJECT_SOURCE_DIR q)\nelse()\nset(PROJECT_SOURCE_DIR CMAKE_PROJECT_y_INCLUDE)\nendif()", "A_DIR|C_DIR", "'find_package(${q})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(${${PROJECT_SOURCE_DIR}})", "set(q A)\nset(CMAKE_PROJECT_INCLUDE 2.cmake)\nset(PROJECT_SOURCE_DIR q)", "A_DIR", "'find_package(${${PROJECT_SOURCE_DIR}})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_x_INCLUDE 2.cmake)\nproject(x)\nset(${x_SOURCE_DIR} 2.cmake)\nproject(y)\nset(${PROJECT_SOURCE_DIR}CMAKE_PROJECT_z_INCLUDE /opt/t.cmake)\nproject(z)\nfind_package(${X})", "if(DEFINED CMAKE_PROJECT_y_INCLUDE)\nset(PROJECT_SOURCE_DIR)\nelse()\nset(x_SOURCE_DIR CMAKE_PROJECT_y_INCLUDE)\nendif()", "A_DIR", "'find_package(${X})' in 'CMakeLists.txt'")]
    public void ATextOfTheTreesOwnRunAtACommandCMakeHas_LetsGoOfWhatCMakeGaveAPlace(string first, string second, string recorded, string untracked)
        => ReadOfCMake("CMakeLists.txt", first, second, recorded, untracked);

    /// <summary>
    /// A file project() runs that the leg's configured -D names, or the tree's presets' cacheVariables do, lets go of where
    /// the project stands as one the tree's set() names does - read by the same owner, the variable's values (CMakeFile.Cached,
    /// CMakeFile.Presets, MadeValues.Calls); one none names lets go of nothing. Red where either is not read so.
    /// </summary>
    /// <param name="cached">The leg's -D, NAME=VALUE, or none.</param>
    /// <param name="presets">The tree's CMakePresets.json.</param>
    /// <param name="recorded">The variables recorded, apart by <c>|</c>.</param>
    [Theory]
    [InlineData("CMAKE_PROJECT_INCLUDE:FILEPATH=a.cmake", "{}", "B_DIR")]
    [InlineData("CMAKE_PROJECT_x_INCLUDE=a.cmake", "{}", "B_DIR")]
    [InlineData("CMAKE_PROJECT_TOP_LEVEL_INCLUDES=a.cmake", "{}", "B_DIR")]
    [InlineData(null, "{\"configurePresets\":[{\"name\":\"p\",\"cacheVariables\":{\"CMAKE_PROJECT_INCLUDE\":\"a.cmake\"}}]}", "B_DIR")]
    [InlineData(null, "{\"configurePresets\":[{\"name\":\"p\",\"cacheVariables\":{\"CMAKE_PROJECT_TOP_LEVEL_INCLUDES\":{\"type\":\"FILEPATH\",\"value\":\"a.cmake\"}}}]}", "B_DIR")]
    [InlineData("Other=a.cmake", "{\"configurePresets\":[{\"name\":\"p\",\"cacheVariables\":{\"Other\":\"a.cmake\"}}]}", "")]
    public void AFileProjectRunsThatTheLegOrThePresetsName_LetsGoOfWhereTheProjectStands(string? cached, string presets, string recorded)
        => ReadOfCMake("CMakeLists.txt", "project(x)\nfind_package(B${PROJECT_SOURCE_DIR})", presets, recorded, "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'", "CMakePresets.json", cached);

    /// <summary>
    /// Where a file project() or enable_language() runs is, or can be, none of the tree's read - its variable's value is of the
    /// environment, a program's answer, what a command no file defines gives, or a place of what is built, climbs, has a made
    /// name, or names one beyond the tree, whether the variable is written or its name is made of others' values -
    /// that file can give any variable a value, so a read of one the tree tells is said, its told values still counted: a loop's
    /// own variable where the call runs in the loop, and each place of the tree's functions and macros, which that file can call,
    /// one no call of the tree's has (${ARGV1}) too (CMakeFile.OfUnread, CMakeFile.Besides); and it can define
    /// any command and watch any variable, so a word the set before a call tells is said too. A file of the tree,
    /// written whole from the root or not, or after a directory of the tree, each through the variables that hold it - but one
    /// of CMake's own, which CMake or a module of its can give another value (CMakeGlobals.Gives) - leaves the read told; so
    /// does a variable no such call reads, one whose name is made that cannot begin, or end, as one it reads, or one a value of that is of - by what stands next to a variable there too,
    /// past any but one known never to be none where it stands (Settled.Holds: whether a set ran before it is not worked out,
    /// so one set before it under no condition is passed too) -, and one that names nothing. The toolchain's the environment names is one, where no
    /// -D gives it. Red where such a value only lets go of a place (MadeValues.GiveOfUnread, MadeValues.Runs), where the
    /// environment's is not read (CMakeAdapter.GivenUnkept), or where a file of the tree is taken for one beyond it.
    /// </summary>
    /// <param name="text">The tree's CMakeLists.txt, read before its cmake/t.cmake, which holds nothing.</param>
    /// <param name="said">The read said, or none.</param>
    /// <param name="cached">The leg's -D, NAME=VALUE, or none.</param>
    /// <param name="toolchain">What the environment's CMAKE_TOOLCHAIN_FILE holds; none where it is not set.</param>
    [Theory]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_INCLUDE cmake/t.cmake)\nproject(x)\nfind_package(${X})", "")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_INCLUDE ./cmake/t.cmake)\nproject(x)\nfind_package(${X})", "")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_INCLUDE /tree/cmake/t.cmake)\nproject(x)\nfind_package(${X})", "")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_INCLUDE ${CMAKE_CURRENT_LIST_DIR}/cmake/t.cmake)\nproject(x)\nfind_package(${X})", "")]
    [InlineData("set(X A)\nset(D ${CMAKE_SOURCE_DIR}/cmake)\nset(T ${D}/t.cmake)\nset(CMAKE_PROJECT_INCLUDE ${T})\nproject(x)\nfind_package(${X})", "")]
    [InlineData("set(X A)\nproject(x)\nset(CMAKE_USER_MAKE_RULES_OVERRIDE ${PROJECT_SOURCE_DIR}/cmake/t.cmake)\nenable_language(C)\nfind_package(${X})", "")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_INCLUDE \"\")\nproject(x)\nfind_package(${X})", "")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_y_INCLUDE $ENV{Y})\nproject(x)\nfind_package(${X})", "")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_INCLUDE $ENV{Y})\nfind_package(${X})", "")]
    [InlineData("function(f p)\nfind_package(${p})\nendfunction()\nf(A)\nset(CMAKE_PROJECT_INCLUDE gone.cmake)\nproject(x)", "'find_package(${p})' in 'CMakeLists.txt'")]
    [InlineData("function(f p)\nfind_package(${p})\nendfunction()\nf(A)\nset(CMAKE_PROJECT_INCLUDE cmake/t.cmake)\nproject(x)", "")]
    [InlineData("set(CMAKE_PROJECT_INCLUDE gone.cmake)\nproject(x)\nset(c message)\ncmake_language(CALL ${c} A)\nfind_package(A)", "'cmake_language(CALL ${c})' in 'CMakeLists.txt'")]
    [InlineData("set(CMAKE_PROJECT_INCLUDE cmake/t.cmake)\nproject(x)\nset(c message)\ncmake_language(CALL ${c} A)\nfind_package(A)", "")]
    [InlineData("function(f)\nfind_package(${ARGV1})\nendfunction()\nf(A)\nfind_package(A)\nset(CMAKE_PROJECT_INCLUDE gone.cmake)\nproject(x)", "'find_package(${ARGV1})' in 'CMakeLists.txt'")]
    [InlineData("function(f)\nfind_package(${ARGV1})\nendfunction()\nf(A)\nfind_package(A)\nset(CMAKE_PROJECT_INCLUDE cmake/t.cmake)\nproject(x)", "")]
    [InlineData("macro(f p)\nfind_package(${ARGV3})\nendmacro()\nf(A)\nfind_package(A)\nset(CMAKE_PROJECT_INCLUDE $ENV{Y})\nproject(x)", "'find_package(${ARGV3})' in 'CMakeLists.txt'")]
    [InlineData("function(f)\nfind_package(${ARGN})\nendfunction()\nf(A)\nset(CMAKE_PROJECT_INCLUDE gone.cmake)\nproject(x)", "'find_package(${ARGN})' in 'CMakeLists.txt'")]
    [InlineData("function(f p)\nfind_package(${p})\nendfunction()\nf(A)\nset(CMAKE_PROJECT_INCLUDE $ENV{Y})\nproject(x)", "'find_package(${p})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_INCLUDE $ENV{Y})\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_INCLUDE_BEFORE $ENV{Y}/cmake/t.cmake)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_x_INCLUDE $ENV{Y})\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(N y)\nset(CMAKE_PROJECT_y_INCLUDE $ENV{Y})\nproject(${N})\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_INCLUDE gone.cmake)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_INCLUDE /opt/cmake/t.cmake)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_INCLUDE ${CMAKE_BINARY_DIR}/cmake/t.cmake)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_INCLUDE ${CMAKE_SOURCE_DIR}/../cmake/t.cmake)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(D /opt)\nset(CMAKE_PROJECT_INCLUDE ${D}/cmake/t.cmake)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(N t)\nset(CMAKE_PROJECT_INCLUDE ${CMAKE_SOURCE_DIR}/cmake/${N}.cmake)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(T cmake/t.cmake)\nset(CMAKE_PROJECT_INCLUDE ${T})\nset(CMAKE_TOOLCHAIN_FILE ${T})\nproject(x)\nfind_package(${X})", "")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_INCLUDE cmake/t.cmake)\nset(CMAKE_TOOLCHAIN_FILE ${CMAKE_PROJECT_INCLUDE})\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(n CMAKE_PROJECT_INCLUDE)\nset(${n} /opt/t.cmake)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(v CMAKE_PROJECT_INCLUDE)\nset(${v} $ENV{Y})\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(n INCLUDE)\nset(CMAKE_PROJECT_${n} $ENV{Y})\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(f cmake/t.cmake)\npick(f)\nset(CMAKE_PROJECT_INCLUDE ${f})\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(N app)\nset(CMAKE_PROJECT_${N}_INCLUDE /opt/hook.cmake)\nproject(${N})\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(s)\nset(CMAKE_PROJECT_INCLUDE${s} /opt/t.cmake)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nif(c)\nset(p z_)\nendif()\nset(${p}CMAKE_PROJECT_INCLUDE /opt/t.cmake)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nif(c)\nset(s _OFF)\nendif()\nset(CMAKE_PROJECT_INCLUDE${s} /opt/t.cmake)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(s _OFF)\nset(CMAKE_PROJECT_INCLUDE${s} /opt/t.cmake)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(n one)\nset(D_one cmake)\nset(D_${n} /opt)\nset(CMAKE_PROJECT_INCLUDE ${D_one}/t.cmake)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nfunction(inner)\nset(n one)\nset(f_${n} /opt/t.cmake PARENT_SCOPE)\nendfunction()\nfunction(outer f_one)\ninner()\nset(CMAKE_PROJECT_INCLUDE ${f_one})\nproject(x)\nendfunction()\nouter(cmake/t.cmake)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(${CMAKE_SOURCE_DIR}CMAKE_PROJECT_INCLUDE /opt/t.cmake)\nproject(x)\nfind_package(${X})", "")]
    [InlineData("set(X A)\nset(${p}${q}CMAKE_PROJECT_INCLUDE /opt/t.cmake)\nset(p z_)\nset(q z_)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nif(c)\nset(p z_)\nendif()\nset(n ${p}CMAKE_PROJECT)\nset(q INCLUDE)\nset(${n}_${q} /opt/t.cmake)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(n a)\nset(f_one cmake/t.cmake)\nset(f_${n}_x /opt/t.cmake)\nset(CMAKE_PROJECT_INCLUDE ${f_one})\nproject(x)\nfind_package(${X})", "")]
    [InlineData("set(X A)\nset(n one)\nset(f_one cmake/t.cmake)\nset(f_${n} /opt/t.cmake)\nset(CMAKE_PROJECT_INCLUDE ${f_one})\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(l C)\nset(CMAKE_${l}_FLAGS -O2)\nproject(x)\nfind_package(${X})", "")]
    [InlineData("set(X A)\nset(p z)\nset(q INCLUDE)\nset(${p}_${q} /opt/t.cmake)\nproject(x)\nfind_package(${X})", "")]
    [InlineData("set(X A)\nproject(a-b)\nother(${PROJECT_SOURCE_DIR})\nfind_package(${X})", "")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_INCLUDE ${Unknown})\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_INCLUDE cmake/t.cmake $ENV{Y})\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(CMAKE_USER_MAKE_RULES_OVERRIDE_Fortran $ENV{Y})\nenable_language(Fortran)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nset(CMAKE_PROJECT_INCLUDE $ENV{Y})\nfunction(f)\nproject(x)\nendfunction()\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'")]
    [InlineData("set(CMAKE_PROJECT_INCLUDE $ENV{Y})\nforeach(p A)\nproject(x)\nfind_package(${p})\nendforeach()", "'find_package(${p})' in 'CMakeLists.txt'")]
    [InlineData("set(X A)\nproject(x)\nfind_package(${X})", "", "CMAKE_TOOLCHAIN_FILE:FILEPATH=/tree/cmake/t.cmake")]
    [InlineData("set(X A)\nproject(x)\nfind_package(${X})", "", "CMAKE_TOOLCHAIN_FILE:FILEPATH=cmake\\t.cmake", "/opt/t.cmake")]
    [InlineData("set(X A)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'", "CMAKE_TOOLCHAIN_FILE:FILEPATH=/opt/t.cmake")]
    [InlineData("set(X A)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'", "CMAKE_PROJECT_TOP_LEVEL_INCLUDES=C:/opt/t.cmake")]
    [InlineData("set(X A)\nproject(x)\nfind_package(${X})", "'find_package(${X})' in 'CMakeLists.txt'", null, "/opt/t.cmake")]
    [InlineData("set(X A)\nproject(x)\nfind_package(${X})", "", null, "/tree/cmake/t.cmake")]
    [InlineData("set(X A)\nproject(x)\nfind_package(${X})", "", null, "")]
    public void AFileProjectRunsThatIsNoneOfTheTreesRead_HasEachReadItsTextCanChangeSaid(string text, string said, string? cached = null, string? toolchain = null)
        => ReadOfCMake("CMakeLists.txt", text, string.Empty, toolchain is null ? "A_DIR" : "A_DIR|CMAKE_TOOLCHAIN_FILE", said, "cmake/t.cmake", cached, toolchain);

    /// <summary>
    /// The toolchain's file a configure preset names - by its toolchainFile, its environment or its cache entry - is read as a
    /// -D's is: one below the project's directory or the presets' own, by their macros alone, is the tree's, any other macro's
    /// none told; and lets go of where the project stands. Of one preset, its toolchainFile stands above its cache entry, in
    /// whichever order it says them, and its environment's only where neither gives one, and no -D does - or where a preset takes
    /// away the entry it inherits, by a null one, in which no toolchainFile stands; one that is empty takes nothing away, for it
    /// inherits as none does. Red where a
    /// preset's is not read as the one given, where one that another stands above counts - or does not, taken away - or where a
    /// macro that names the tree's directory is taken for one nothing tells (CMakeFile.Presets, CMakeFile.Below,
    /// CMakeFile.OfEnvironment).
    /// </summary>
    /// <param name="preset">What the preset holds.</param>
    /// <param name="recorded">The variables recorded beside <c>A_DIR</c>, apart by <c>|</c>.</param>
    /// <param name="told">Whether the read of a variable the tree tells is told.</param>
    /// <param name="cached">The leg's -D, NAME=VALUE, or none.</param>
    [Theory]
    [InlineData("\"toolchainFile\":\"${sourceDir}/CMakeLists.txt\"", "|B_DIR", true)]
    [InlineData("\"toolchainFile\":\"${fileDir}/CMakeLists.txt\"", "|B_DIR", true)]
    [InlineData("\"toolchainFile\":\"CMakeLists.txt\"", "|B_DIR", true)]
    [InlineData("\"toolchainFile\":\"${sourceDir}/$env{Y}/CMakeLists.txt\"", "|B_DIR", false)]
    [InlineData("\"toolchainFile\":\"$env{Y}/t.cmake\"", "|B_DIR", false)]
    [InlineData("\"toolchainFile\":\"${sourceParentDir}/CMakeLists.txt\"", "|B_DIR", false)]
    [InlineData("\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":\"${sourceDir}/CMakeLists.txt\"}", "|B_DIR", true)]
    [InlineData("\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":{\"type\":\"FILEPATH\",\"value\":\"$penv{Y}/t.cmake\"}}", "|B_DIR", false)]
    [InlineData("\"environment\":{\"CMAKE_TOOLCHAIN_FILE\":\"/opt/t.cmake\"}", "|B_DIR", false)]
    [InlineData("\"toolchainFile\":\"CMakeLists.txt\",\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":\"/opt/t.cmake\"}", "|B_DIR", true)]
    [InlineData("\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":\"/opt/t.cmake\"},\"toolchainFile\":\"CMakeLists.txt\"", "|B_DIR", true)]
    [InlineData("\"toolchainFile\":\"/opt/t.cmake\",\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":\"CMakeLists.txt\"}", "|B_DIR", false)]
    [InlineData("\"toolchainFile\":\"\",\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":\"/opt/t.cmake\"}", "|B_DIR", false)]
    [InlineData("\"environment\":{\"CMAKE_TOOLCHAIN_FILE\":\"/opt/t.cmake\"},\"toolchainFile\":\"CMakeLists.txt\"", "|B_DIR", true)]
    [InlineData("\"environment\":{\"CMAKE_TOOLCHAIN_FILE\":\"/opt/t.cmake\"},\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":\"CMakeLists.txt\"}", "|B_DIR", true)]
    [InlineData("\"toolchainFile\":\"CMakeLists.txt\"},{\"name\":\"q\",\"environment\":{\"CMAKE_TOOLCHAIN_FILE\":\"/opt/t.cmake\"}", "|B_DIR", false)]
    [InlineData("\"environment\":{\"CMAKE_TOOLCHAIN_FILE\":\"/opt/t.cmake\"}", "|B_DIR", true, "CMAKE_TOOLCHAIN_FILE=CMakeLists.txt")]
    [InlineData("\"environment\":{\"CMAKE_TOOLCHAIN_FILE\":\"/opt/t.cmake\"},\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":\"CMakeLists.txt\"}},{\"name\":\"q\",\"inherits\":\"p\",\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":null}", "|B_DIR", false)]
    [InlineData("\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":\"/opt/t.cmake\"},\"toolchainFile\":\"CMakeLists.txt\"},{\"name\":\"q\",\"inherits\":\"p\",\"toolchainFile\":\"\"", "|B_DIR", true)]
    [InlineData("\"environment\":{\"CMAKE_TOOLCHAIN_FILE\":\"/opt/t.cmake\"},\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":\"CMakeLists.txt\"}},{\"name\":\"q\",\"inherits\":\"p\",\"toolchainFile\":\"\"", "|B_DIR", true)]
    [InlineData("\"environment\":{\"CMAKE_TOOLCHAIN_FILE\":\"/opt/t.cmake\"},\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":\"CMakeLists.txt\"},\"toolchainFile\":\"CMakeLists.txt\"},{\"name\":\"q\",\"inherits\":\"p\",\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":null}", "|B_DIR", true)]
    [InlineData("\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":\"/opt/t.cmake\"},\"toolchainFile\":\"CMakeLists.txt\"},{\"name\":\"q\",\"inherits\":\"p\",\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":null}", "|B_DIR", true)]
    [InlineData("\"environment\":{\"CMAKE_TOOLCHAIN_FILE\":\"/opt/t.cmake\"},\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":\"CMakeLists.txt\"}},{\"name\":\"q\",\"inherits\":\"p\",\"environment\":{\"CMAKE_TOOLCHAIN_FILE\":null}", "|B_DIR", true)]
    [InlineData("\"environment\":{\"CMAKE_TOOLCHAIN_FILE\":\"/opt/t.cmake\"},\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":\"CMakeLists.txt\"}},{\"name\":\"q\",\"inherits\":\"p\",\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":null}", "|B_DIR", true, "CMAKE_TOOLCHAIN_FILE=CMakeLists.txt")]
    [InlineData("\"environment\":{\"CMAKE_TOOLCHAIN_FILE\":\"/opt/t.cmake\"},\"cacheVariables\":{\"CMAKE_TOOLCHAIN_FILE\":\"CMakeLists.txt\"}},{\"name\":\"q\",\"inherits\":\"p\",\"cacheVariables\":{\"Z\":null}", "|B_DIR", true)]
    [InlineData("\"environment\":{\"Z\":\"/opt/t.cmake\"}", "", true)]
    [InlineData("\"toolset\":\"/opt/t.cmake\"", "", true)]
    public void TheToolchainsFileAPresetNames_IsReadAsTheOneGiven(string preset, string recorded, bool told, string? cached = null)
        => ReadOfCMake(
            "CMakeLists.txt",
            "set(X A)\nproject(x)\nfind_package(B${PROJECT_SOURCE_DIR})\nfind_package(${X})",
            $"{{\"configurePresets\":[{{\"name\":\"p\",{preset}}}]}}",
            "A_DIR" + recorded,
            "'find_package(B${PROJECT_SOURCE_DIR})' in 'CMakeLists.txt'" + (told ? string.Empty : "|'find_package(${X})' in 'CMakeLists.txt'"),
            "CMakePresets.json",
            cached);

    /// <summary>
    /// Whether each word a set before a call tells still stands at it is told in work linear in the calls and what stands
    /// between, each gone through once for them all. Red where each call goes through those between (MadeValues.Settled.ReleaseRows).
    /// </summary>
    [Fact]
    public void TheWordsASetTells_AreAskedOfOnceEachFileIsRead_InWorkLinearInThem()
    {
        var said = 0;

        LinearWork.Holds(
            size =>
            {
                var text = "set(c message)\n" + string.Concat(Enumerable.Range(1, size).Select(at => $"set(d{at:D4} x)\n")) + string.Concat(Enumerable.Repeat("set(c message)\nset(d 1)\ncmake_language(CALL ${c} A)\n", size));

                return () =>
                {
                    var made = BuildAdapters.For("cmake").NoReads();

                    made.In("CMakeLists.txt");
                    _ = BuildAdapters.For("cmake").VariablesNamedIn(text, made);
                    said += made.Track(".", StringComparison.Ordinal).Untold.Count();
                };
            },
            16);

        Assert.Equal(0, said);
    }

    /// <summary>
    /// Whether the files project() runs are the tree's is told in work linear in the values that name them and in the files
    /// read: each value is gone through once, however many variables hold it, names made of others' values can be one of those
    /// and macros run the files it names, and each file once for every end asked of. Red where each end is looked for in every file, or a variable's values are gone through
    /// again for each that reads it or each macro that runs them.
    /// </summary>
    [Fact]
    public void WhetherTheFilesProjectRunsAreTheTrees_IsToldInWorkLinearInThemAndInTheFilesRead()
    {
        var said = 0;

        LinearWork.Holds(
            size =>
            {
                var text = string.Concat(Enumerable.Range(1, size).Select(at => $"set(D{at:D4} ${{CMAKE_SOURCE_DIR}}/d)\nset(F ${{D{at:D4}}}/f{at:D4}.cmake ${{D0001}}/f0001.cmake)\nset(N{at:D4} INCLUDE)\nset(CMAKE_PROJECT_${{N{at:D4}}} ${{F}})\nmacro(m{at:D4})\nenable_language(C)\nendmacro()\n"))
                    + "set(CMAKE_PROJECT_INCLUDE ${F})\nset(CMAKE_TOOLCHAIN_FILE ${F})\nset(X A)\nproject(x)\nfind_package(${X})";
                var files = Enumerable.Range(1, size).Select(at => $"d/f{at:D4}.cmake").ToArray();

                return () =>
                {
                    var made = BuildAdapters.For("cmake").NoReads();

                    made.In("CMakeLists.txt");
                    _ = BuildAdapters.For("cmake").VariablesNamedIn(text, made);

                    foreach (var file in files)
                    {
                        made.In(file);
                    }

                    said += made.Track(".", StringComparison.Ordinal).Untold.Count();
                };
            },
            10,
            "telling whether the files project() runs are the tree's");

        Assert.Equal(0, said);
    }

    /// <summary>
    /// The spans of calls places are read across are let go of a call at a time, each span once, in steps n log n in the
    /// spans and the calls, every step down the tree counted (LinearWork.HoldsLogLinear): each call asked of passes no node
    /// none of whose spans reaches past it, and each span taken away mends the nodes above it alone - the one step of the
    /// settling the owner let be n log n (SpansAcross, 2026-12-21). Red where a call is asked of every span, or a span is
    /// answered twice.
    /// </summary>
    [Fact]
    public void TheSpansPlacesAreReadAcross_AreLetGoOfACallAtATime_InStepsNLogNInThem()
    {
        var answered = true;

        LinearWork.HoldsLogLinear(
            size =>
            {
                var spans = Enumerable.Range(0, size).Select(at => ($"p{at}", new CallSpan(at, at + 2))).ToArray();

                return () =>
                {
                    var across = new SpansAcross(spans, size + 2);
                    var found = new List<string>();

                    for (var call = 0; call < size + 2; call++)
                    {
                        across.Across(call, found.Add);
                    }

                    answered &= found.SequenceEqual(spans.Select(span => span.Item1));
                };
            },
            16,
            "letting go of the spans places are read across");

        Assert.True(answered);
    }

    /// <summary>
    /// A span that begins at a call and ends right past it is let go of by that call, and by no other: the spans a call is
    /// asked of are those counted to begin at it or before it, which is where whether a span is begun is decided
    /// (SpansAcross, as CallSpan.Begun says it). Red where the spans a call is asked of are only those that begin before it.
    /// </summary>
    [Fact]
    public void ASpanThatBeginsAtACallAndEndsRightPastIt_IsLetGoOfByThatCallAlone()
    {
        var across = new SpansAcross([("p", new CallSpan(1, 2))], 3);
        var found = new List<(int, string)>();

        for (var call = 0; call < 3; call++)
        {
            across.Across(call, key => found.Add((call, key)));
        }

        Assert.Equal<(int, string)>([(1, "p")], found);
    }

    /// <summary>
    /// Where the files each project() runs are named only by a place a project() before let go of - each found as the one
    /// before it is -, each place read across such a call is let go of once, as the call is found, and what it then names
    /// followed, in one settling: in operations of the spans those places are read across (Work.Operation) linear in the
    /// projects, the steps down them n log n, the one step of the settling that is not (SpansAcross, the owner's choice
    /// 2026-12-21). Red where the places a call lets go of are let go of only before the values settle (C_DIR is not read),
    /// where the values settle again for each call found, or where each call goes through every span (Settled.Run).
    /// </summary>
    [Fact]
    public void PlacesAProjectsFilesLetGo_AreLetGoOfAsEachIsFound_InOperationsLinearInTheProjects()
    {
        var read = true;

        static string P(int at) => $"p{at:D4}";

        LinearWork.Holds(
            size =>
            {
                var text = "set(q A)\nset(CMAKE_PROJECT_p0001_INCLUDE 2.cmake)\n"
                    + string.Concat(Enumerable.Range(1, size).Select(at => $"project({P(at)})\nset(${{{P(at)}_SOURCE_DIR}} {(at == size ? "C" : "2.cmake")})\n"))
                    + "find_package(${q})";
                var second = string.Concat(Enumerable.Range(1, size).Select(at => $"set({P(at)}_SOURCE_DIR {(at == size ? "q" : $"CMAKE_PROJECT_{P(at + 1)}_INCLUDE")})\n"));

                return () =>
                {
                    var made = BuildAdapters.For("cmake").NoReads();

                    made.In("CMakeLists.txt");
                    _ = BuildAdapters.For("cmake").VariablesNamedIn(text, made);
                    made.In("2.cmake");
                    _ = BuildAdapters.For("cmake").VariablesNamedIn(second, made);
                    read &= made.Track(".", StringComparison.Ordinal).Names("C_DIR");
                };
            },
            10,
            "letting go of the places each project() found to run a file lets go of",
            operations: true);

        Assert.True(read);
    }

    /// <summary>
    /// A name begun by what is written before a value that heads the very name the value is of - Qt's own template, whose
    /// <c>find_package(QT NAMES Qt6 Qt5)</c> gives <c>QT_VERSION_MAJOR</c> a value nothing tells and whose
    /// <c>find_package(Qt${QT_VERSION_MAJOR})</c> then begins every name <c>Qt</c> heads, that one among them; or
    /// <c>find_package(P${PROJECT_VERSION})</c> where a file a project() runs is none read, so any name is given - settles,
    /// the read said - and the variables recorded are those the tree's own values name, none here, never each that file could:
    /// each name gains each value once (Settled.Link), so the step whose own output feeds what it goes through
    /// hands nothing on again. Bounded by the steps it may take, so red where a value a name holds is linked and handed on
    /// again (the settling never ends; the step past them throws).
    /// </summary>
    /// <param name="first">The file read first, a directory's CMakeLists.txt.</param>
    /// <param name="second">The one read after it, 2.cmake.</param>
    /// <param name="recorded">The variables recorded, apart by <c>|</c>.</param>
    /// <param name="untracked">The reads said, apart by <c>|</c>.</param>
    [Theory]
    [InlineData("find_package(QT NAMES Qt6 Qt5 REQUIRED COMPONENTS Widgets)\nfind_package(Qt${QT_VERSION_MAJOR} REQUIRED COMPONENTS Widgets)", "", "", "'find_package(Qt${QT_VERSION_MAJOR})' in 'CMakeLists.txt'")]
    [InlineData("project(x)\nfind_package(P${PROJECT_VERSION})", "set(CMAKE_PROJECT_INCLUDE a.cmake)", "", "'find_package(P${PROJECT_VERSION})' in 'CMakeLists.txt'")]
    public void ANameBegunAsItsOwnHead_SettlesWithEachValueGainedOnce(string first, string second, string recorded, string untracked)
        => Assert.True(DssHarness.Core.Work.Counted(() => ReadOfCMake("CMakeLists.txt", first, second, recorded, untracked), most: 1_000_000) > 0);

    /// <summary>
    /// However many names are begun as their own heads (Qt's template, once a package), the values settle in steps linear in
    /// them, each read said: each name gains each value once (Settled.Link). Bounded by the steps it may take at a size, so
    /// red where a value a name holds is linked and handed on again (the settling never ends; the step past them throws).
    /// </summary>
    [Fact]
    public void NamesBegunAsTheirOwnHeads_SettleInStepsLinearInThem()
    {
        var said = true;

        static string H(int at) => $"H{at:D4}";

        LinearWork.Holds(
            size =>
            {
                var text = string.Concat(Enumerable.Range(1, size).Select(at => $"find_package({H(at)} NAMES A)\nfind_package({H(at)}${{{H(at)}_V}})\n"));

                return () =>
                {
                    var made = BuildAdapters.For("cmake").NoReads();

                    made.In("CMakeLists.txt");
                    _ = BuildAdapters.For("cmake").VariablesNamedIn(text, made);
                    said &= made.Track(".", StringComparison.Ordinal).Untold.Count() == size;
                };
            },
            10,
            "settling names begun as their own heads",
            most: size => 100_000L * size);

        Assert.True(said);
    }

    /// <summary>
    /// A place CMake sets on entering a directory (CMakeGlobals.AlwaysSet, of these four) is never none to a read of its CMakeLists.txt in statement order
    /// from its start, and let go of by the one take-away where a project stands is: unset, set with no value, a list
    /// removal, a name made, an include; a read in a function, which runs where it is called, and one of the cache, which
    /// CMake does not give them in, can be of none - and so can every read of an included file, which runs in its includer's
    /// scope, where CMake sets none of them. Each name read by each. Red where any is held otherwise than that one reading
    /// holds where a project stands (CMakeFile's _set from its start, Changes), a $CACHE{} read of one is held, or one is
    /// held from an included file's start.
    /// </summary>
    /// <param name="file">The file's name: a directory's CMakeLists.txt, or a file another includes.</param>
    /// <param name="text">The file, N standing for the place's name.</param>
    /// <param name="recorded">The variables recorded, apart by <c>|</c>.</param>
    [Theory]
    [InlineData("CMakeLists.txt", "find_package(B${N})", "")]
    [InlineData("CMakeLists.txt", "unset(N)\nfind_package(B${N})", "B_DIR")]
    [InlineData("CMakeLists.txt", "set(N)\nfind_package(B${N})", "B_DIR")]
    [InlineData("CMakeLists.txt", "list(REMOVE_ITEM N a)\nfind_package(B${N})", "B_DIR")]
    [InlineData("CMakeLists.txt", "set(D N)\nunset(${D})\nfind_package(B${N})", "B_DIR")]
    [InlineData("CMakeLists.txt", "include(other)\nfind_package(B${N})", "B_DIR")]
    [InlineData("CMakeLists.txt", "function(f)\nfind_package(B${N})\nendfunction()", "B_DIR")]
    [InlineData("CMakeLists.txt", "find_package(B$CACHE{N})", "B_DIR")]
    [InlineData("1.cmake", "find_package(B${N})", "B_DIR")]
    public void APlaceCMakeSetsOnEnteringADirectory_IsNeverNoneReadInStatementOrder_TillTakenAway(string file, string text, string recorded)
    {
        foreach (var name in (string[])["CMAKE_BINARY_DIR", "CMAKE_CURRENT_BINARY_DIR", "CMAKE_CURRENT_SOURCE_DIR", "CMAKE_SOURCE_DIR"])
        {
            var written = text.Replace("N", name, StringComparison.Ordinal);
            var read = written[(written.LastIndexOf("find_package", StringComparison.Ordinal))..].Split('\n')[0];

            ReadOfCMake(file, written, string.Empty, recorded, $"'{read}' in '{file}'");
        }
    }

    /// <summary>
    /// What a directory's file takes away of a place CMake sets on entering a directory stands in the file it includes,
    /// which runs in its scope - a read there of none - but not in a directory add_subdirectory enters, where CMake sets
    /// each again (cmState.cxx's CreateBuildsystemDirectorySnapshot, by cmStateSnapshot.cxx's SetDirectoryDefinitions) - nor in
    /// one named as a directory's that a command includes, or can: none such holds them then (MadeValues.Set's unless). Red
    /// where an included file holds one from its start, or a directory's file holds none.
    /// </summary>
    /// <param name="first">The top directory's CMakeLists.txt.</param>
    /// <param name="then">The file read after it.</param>
    /// <param name="recorded">The variables recorded, apart by <c>|</c>.</param>
    [Theory]
    [InlineData("unset(CMAKE_SOURCE_DIR)\ninclude(2.cmake)", "2.cmake", "B_DIR")]
    [InlineData("unset(CMAKE_SOURCE_DIR)\nadd_subdirectory(sub)", "sub/CMakeLists.txt", "")]
    [InlineData("unset(CMAKE_SOURCE_DIR)\ninclude(sub/CMakeLists.txt)", "sub/CMakeLists.txt", "B_DIR")]
    [InlineData("unset(CMAKE_SOURCE_DIR)\ninclude(sub/${f})", "sub/CMakeLists.txt", "B_DIR")]
    [InlineData("unset(CMAKE_SOURCE_DIR)\ninclude(sub/more.cmake)\nadd_subdirectory(sub)", "sub/CMakeLists.txt", "")]
    public void APlaceTheIncluderTakesAway_IsNoneInTheFileItIncludes_ButSetAgainInADirectoryEntered(string first, string then, string recorded)
        => ReadOfCMake("CMakeLists.txt", first, "find_package(B${CMAKE_SOURCE_DIR})", recorded, $"'find_package(B${{CMAKE_SOURCE_DIR}})' in '{then}'", then);

    /// <summary>
    /// Reads of where a project stands after its <c>project()</c> are told in work linear in the file: each is of the one name
    /// a read of it where CMake set it is, never one made again for each, and what the statements say is set is let go of
    /// command by command, the same work however long the file. Red where such a read is of none, or where a read or a
    /// command goes through what came before it again.
    /// </summary>
    [Fact]
    public void ReadsOfWhereAProjectStandsAfterItsProject_AreToldInWorkLinearInTheFile()
    {
        var told = true;

        LinearWork.Holds(
            size =>
            {
                var text = "project(x)\n" + string.Concat(Enumerable.Range(1, size).Select(at => $"set(D{at} $ENV{{B${{PROJECT_SOURCE_DIR}}}})\nunset(E{at})\n"));

                return () =>
                {
                    var made = BuildAdapters.For("cmake").NoReads();

                    made.In("1.cmake");
                    _ = BuildAdapters.For("cmake").VariablesNamedIn(text, made);
                    told = made.Track(".", StringComparison.Ordinal).Names("B");
                };
            },
            10,
            "telling where a project stands after its project()");

        Assert.False(told);
    }

    /// <summary>
    /// A name CMake set is filed by the words its underscores part, and one a prefix begins let go of, in work linear in their
    /// characters, however many underscores they hold. Red where each start of the name, or of the prefix, is read or kept
    /// whole, or where the prefix lets go of none.
    /// </summary>
    [Fact]
    public void ANameOfManyUnderscores_IsFiledAndLetGoOfByAPrefix_InWorkLinearInItsLength()
    {
        var told = true;

        LinearWork.Holds(
            size =>
            {
                var name = string.Join('_', Enumerable.Repeat("a", size));
                var text = $"project({name})\ncmake_host_system_information(RESULT {name} QUERY DISTRIB_INFO)\nset(D $ENV{{B${{{name}_SOURCE_DIR}}}})";

                return () =>
                {
                    var made = BuildAdapters.For("cmake").NoReads();

                    made.In("1.cmake");
                    _ = BuildAdapters.For("cmake").VariablesNamedIn(text, made);
                    told &= made.Track(".", StringComparison.Ordinal).Names("B");
                };
            },
            10,
            "filing a name of many underscores, and letting go of it by a prefix");

        Assert.True(told);
    }

    /// <summary>
    /// Each command of CMake's own that gives a variable a value nothing here tells gives it at the place its manual says, and
    /// no other: a call of each, as its manual writes it, has <c>X</c> where the variable stands, told <c>A</c> by another file,
    /// and <c>Y</c>, told <c>B</c>, at every other place a word can stand. So only the read of <c>X</c> is said, and both values
    /// count. Red where a command, or a form of one, gives its variable nothing, or gives it at another place.
    /// </summary>
    /// <param name="call">The call.</param>
    [Theory]
    [MemberData(nameof(GivingCallRows))]
    public void ACommandOfCMakesThatGivesAVariableAValue_GivesItAtThePlaceItsManualSays(string call)
        => ReadOfCMake("1.cmake", $"set(X A)\nset(Y B)\n{call}", "find_package(${X})\nfind_package(${Y})", "A_DIR|B_DIR", "'find_package(${X})' in '2.cmake'");

    /// <summary>
    /// Every command, or form of one, of the table of what CMake's own commands give (<c>CMakeFile.Giving</c>) has a call in
    /// <see cref="ACommandOfCMakesThatGivesAVariableAValue_GivesItAtThePlaceItsManualSays"/>. Red where an entry is added with no
    /// call written from the manual.
    /// </summary>
    [Fact]
    public void EachCommandOfCMakesThatGivesAVariableAValue_HasACallWrittenFromItsManual()
        => Assert.Empty(CMakeFile.Giving.Keys.Except(GivingCalls.Select(row => row.Command), StringComparer.Ordinal).Order(StringComparer.Ordinal));

    /// <summary>
    /// A call of each command of CMake's own that gives a variable a value nothing here tells, by the entry of
    /// <c>CMakeFile.Giving</c> it is of, and of each word that names such a variable, as their manuals write them (cmake-commands(7)).
    /// </summary>
    private static readonly (string Command, string Call)[] GivingCalls =
    [
        ("aux_source_directory", "aux_source_directory(Y X)"),
        ("build_command", "build_command(X CONFIGURATION Y)"),
        ("cmake_language defer get_call", "cmake_language(DEFER GET_CALL Y X)"),
        ("cmake_language defer get_call_ids", "cmake_language(DEFER DIRECTORY Y GET_CALL_IDS X)"),
        ("cmake_language get_message_log_level", "cmake_language(GET_MESSAGE_LOG_LEVEL X)"),
        ("cmake_path absolute_path", "cmake_path(ABSOLUTE_PATH X BASE_DIRECTORY Y NORMALIZE)"),
        ("cmake_path append", "cmake_path(APPEND X Y Y)"),
        ("cmake_path append_string", "cmake_path(APPEND_STRING X Y)"),
        ("cmake_path compare", "cmake_path(COMPARE Y EQUAL Y X)"),
        ("cmake_path convert", "cmake_path(CONVERT Y TO_CMAKE_PATH_LIST X NORMALIZE)"),
        ("cmake_path get", "cmake_path(GET Y FILENAME X)"),
        ("cmake_path has_extension", "cmake_path(HAS_EXTENSION Y X)"),
        ("cmake_path has_filename", "cmake_path(HAS_FILENAME Y X)"),
        ("cmake_path has_parent_path", "cmake_path(HAS_PARENT_PATH Y X)"),
        ("cmake_path has_relative_part", "cmake_path(HAS_RELATIVE_PART Y X)"),
        ("cmake_path has_root_directory", "cmake_path(HAS_ROOT_DIRECTORY Y X)"),
        ("cmake_path has_root_name", "cmake_path(HAS_ROOT_NAME Y X)"),
        ("cmake_path has_root_path", "cmake_path(HAS_ROOT_PATH Y X)"),
        ("cmake_path has_stem", "cmake_path(HAS_STEM Y X)"),
        ("cmake_path hash", "cmake_path(HASH Y X)"),
        ("cmake_path is_absolute", "cmake_path(IS_ABSOLUTE Y X)"),
        ("cmake_path is_prefix", "cmake_path(IS_PREFIX Y Y NORMALIZE X)"),
        ("cmake_path is_relative", "cmake_path(IS_RELATIVE Y X)"),
        ("cmake_path native_path", "cmake_path(NATIVE_PATH Y NORMALIZE X)"),
        ("cmake_path normal_path", "cmake_path(NORMAL_PATH X)"),
        ("cmake_path relative_path", "cmake_path(RELATIVE_PATH X BASE_DIRECTORY Y)"),
        ("cmake_path remove_extension", "cmake_path(REMOVE_EXTENSION X LAST_ONLY)"),
        ("cmake_path remove_filename", "cmake_path(REMOVE_FILENAME X)"),
        ("cmake_path replace_extension", "cmake_path(REPLACE_EXTENSION X LAST_ONLY Y)"),
        ("cmake_path replace_filename", "cmake_path(REPLACE_FILENAME X Y)"),
        ("cmake_path set", "cmake_path(SET X NORMALIZE Y)"),
        ("cmake_policy get", "cmake_policy(GET Y X)"),
        ("create_test_sourcelist", "create_test_sourcelist(X Y Y)"),
        ("file different", "file(DIFFERENT X FILES Y Y)"),
        ("file glob", "file(GLOB X Y)"),
        ("file glob_recurse", "file(GLOB_RECURSE X FOLLOW_SYMLINKS Y)"),
        ("file read", "file(READ Y X)"),
        ("file read_symlink", "file(READ_SYMLINK Y X)"),
        ("file real_path", "file(REAL_PATH Y X BASE_DIRECTORY Y)"),
        ("file relative_path", "file(RELATIVE_PATH X Y Y)"),
        ("file size", "file(SIZE Y X)"),
        ("file strings", "file(STRINGS Y X)"),
        ("file timestamp", "file(TIMESTAMP Y X)"),
        ("file to_cmake_path", "file(TO_CMAKE_PATH Y X)"),
        ("file to_native_path", "file(TO_NATIVE_PATH Y X)"),
        ("find_file", "find_file(X Y)"),
        ("find_library", "find_library(X Y)"),
        ("find_path", "find_path(X Y)"),
        ("find_program", "find_program(X Y)"),
        ("get_cmake_property", "get_cmake_property(X Y)"),
        ("get_directory_property", "get_directory_property(X Y)"),
        ("get_filename_component", "get_filename_component(X Y NAME)"),
        ("get_property", "get_property(X GLOBAL PROPERTY Y)"),
        ("get_source_file_property", "get_source_file_property(X Y Y)"),
        ("get_target_property", "get_target_property(X Y Y)"),
        ("get_test_property", "get_test_property(Y Y X)"),
        ("list find", "list(FIND Y Y X)"),
        ("list join", "list(JOIN Y Y X)"),
        ("list length", "list(LENGTH Y X)"),
        ("math", "math(EXPR X Y)"),
        ("separate_arguments", "separate_arguments(X UNIX_COMMAND Y)"),
        ("site_name", "site_name(X)"),
        ("string ascii", "string(ASCII Y X)"),
        ("string compare", "string(COMPARE EQUAL Y Y X)"),
        ("string configure", "string(CONFIGURE Y X)"),
        ("string find", "string(FIND Y Y X)"),
        ("string genex_strip", "string(GENEX_STRIP Y X)"),
        ("string hex", "string(HEX Y X)"),
        ("string join", "string(JOIN Y X Y)"),
        ("string length", "string(LENGTH Y X)"),
        ("string make_c_identifier", "string(MAKE_C_IDENTIFIER Y X)"),
        ("string random", "string(RANDOM LENGTH Y X)"),
        ("string regex match", "string(REGEX MATCH Y X Y)"),
        ("string regex matchall", "string(REGEX MATCHALL Y X Y)"),
        ("string regex quote", "string(REGEX QUOTE X Y)"),
        ("string regex replace", "string(REGEX REPLACE Y Y X Y)"),
        ("string repeat", "string(REPEAT Y Y X)"),
        ("string replace", "string(REPLACE Y Y X Y)"),
        ("string strip", "string(STRIP Y X)"),
        ("string substring", "string(SUBSTRING Y Y Y X)"),
        ("string tolower", "string(TOLOWER Y X)"),
        ("string toupper", "string(TOUPPER Y X)"),
        ("try_compile", "try_compile(X SOURCES Y)"),
        ("try_run", "try_run(X Z SOURCES Y)"),
        ("try_run", "try_run(Z X SOURCES Y)"),
        ("OUTPUT_VARIABLE", "execute_process(COMMAND Y OUTPUT_VARIABLE X)"),
        ("cmake_path OUTPUT_VARIABLE", "cmake_path(APPEND Y Y OUTPUT_VARIABLE X)"),
        ("list TRANSFORM OUTPUT_VARIABLE", "list(TRANSFORM Y TOUPPER OUTPUT_VARIABLE X)"),
        ("cmake_language DEFER ID_VAR", "cmake_language(DEFER ID_VAR X CALL message Y)"),
        ("file RESOLVED_DEPENDENCIES_VAR", "file(GET_RUNTIME_DEPENDENCIES EXECUTABLES Y RESOLVED_DEPENDENCIES_VAR X)"),
        ("file RESULT", "file(COPY_FILE Y Y RESULT X)"),
        ("file STATUS", "file(DOWNLOAD Y Y STATUS X)"),
        ("file LOG", "file(UPLOAD Y Y LOG X)"),
        ("cmake_host_system_information RESULT", "cmake_host_system_information(RESULT X QUERY HOSTNAME)"),
        ("get_filename_component PROGRAM_ARGS", "get_filename_component(Z Y PROGRAM PROGRAM_ARGS X)"),
        ("try_compile COPY_FILE_ERROR", "try_compile(Z SOURCES Y COPY_FILE Y COPY_FILE_ERROR X)"),
        ("try_run COPY_FILE_ERROR", "try_run(Z W SOURCES Y COPY_FILE Y COPY_FILE_ERROR X)"),
        ("string JSON", "string(JSON X GET Y Y)"),
        ("string TIMESTAMP", "string(TIMESTAMP X)"),
        ("string UUID", "string(UUID X NAMESPACE Y NAME Y TYPE SHA1)"),
        ("string SHA256", "string(SHA256 X Y)"),
        ("file SHA256", "file(SHA256 Y X)"),
        ("file MD5", "file(MD5 Y X)"),
    ];

    /// <summary>The rows of <see cref="ACommandOfCMakesThatGivesAVariableAValue_GivesItAtThePlaceItsManualSays"/>.</summary>
    public static TheoryData<string> GivingCallRows()
    {
        var data = new TheoryData<string>();

        foreach (var (_, call) in GivingCalls)
        {
            data.Add(call);
        }

        return data;
    }

    /// <summary>
    /// What a place that runs in that of whoever calls it gives a name reaches the parameter, or the loop's variable, that
    /// place holds by it, beside what its own calls or loop give it: a macro, by the name, by one another's value is, or by a
    /// command that gives it a value nothing tells; what a function gives its caller's; a file included, or found, in the
    /// place. What a function gives a variable of its own reaches none, nor does a file's own text where none is run so; and a
    /// macro's parameter, which is its text, is no variable a command gives a value, or reads, by its name. Red where a holder
    /// has its own calls' values alone, or every value its name is given anywhere.
    /// </summary>
    /// <param name="first">What the first file of the tree holds.</param>
    /// <param name="second">What the second holds.</param>
    /// <param name="recorded">The variables recorded.</param>
    /// <param name="untracked">The reads said, parted by a bar.</param>
    [Theory]
    [InlineData("macro(choose)\nif(NOT name)\nset(name MY)\nendif()\nendmacro()", "function(locate name)\nchoose()\nset(D \"$ENV{${name}_HOME}\")\nendfunction()\nlocate(\"\")", "MY_HOME", "")]
    [InlineData("macro(choose)\nset(name A)\nendmacro()", "foreach(name B)\nchoose()\nfind_package(${name})\nendforeach()", "A_DIR|B_DIR", "")]
    [InlineData("function(choose)\nset(name A PARENT_SCOPE)\nendfunction()", "function(locate name)\nchoose()\nfind_package(${name})\nendfunction()\nlocate(B)", "A_DIR|B_DIR", "")]
    [InlineData("function(choose)\nset(name A)\nreturn(PROPAGATE name)\nendfunction()", "function(locate name)\nchoose()\nfind_package(${name})\nendfunction()\nlocate(B)", "A_DIR|B_DIR", "")]
    [InlineData("function(choose name)\nreturn(PROPAGATE name)\nendfunction()", "choose(A)\nfind_package(${name})", "A_DIR", "")]
    [InlineData("function(choose name)\nreturn(PROPAGATE name)\nendfunction()\nfunction(other name)\nendfunction()\nother(C)", "function(locate name)\nchoose(A)\nfind_package(${name})\nendfunction()\nlocate(B)", "A_DIR|B_DIR", "")]
    [InlineData("function(choose)\nset(name A)\nendfunction()", "function(locate name)\nchoose()\nfind_package(${name})\nendfunction()\nlocate(B)", "B_DIR", "")]
    [InlineData("set(name A)", "foreach(name B)\ninclude(1.cmake)\nset(D $ENV{${name}_DIR})\nendforeach()", "A_DIR|B_DIR", "")]
    [InlineData("set(name A)", "function(locate name)\nfind_package(${name})\nendfunction()\nlocate(B)", "A_DIR|B_DIR", "")]
    [InlineData("set(name A)", "include(1.cmake)\nforeach(name B)\nset(D $ENV{${name}_DIR})\nendforeach()", "B_DIR", "")]
    [InlineData("macro(choose name)\nset(name A)\nendmacro()", "function(locate name)\nchoose(C)\nfind_package(${name})\nendfunction()\nlocate(B)", "A_DIR|B_DIR", "")]
    [InlineData("macro(locate name)\nset(name A)\nfind_package(${name})\nendmacro()", "locate(B)", "B_DIR", "")]
    [InlineData("macro(locate names)\nforeach(p IN LISTS names)\nfind_package(${p})\nendforeach()\nendmacro()", "set(names A)\nlocate(B)", "A_DIR|B_DIR", "")]
    [InlineData("macro(choose out)\nset(${out} A)\nendmacro()", "function(locate name)\nchoose(name)\nfind_package(${name})\nendfunction()\nlocate(B)", "A_DIR|B_DIR", "")]
    [InlineData("macro(choose of)\nset(${of}me A)\nendmacro()", "function(locate name)\nchoose(na)\nfind_package(${name})\nendfunction()\nlocate(B)", "A_DIR|B_DIR", "")]
    [InlineData("macro(choose of)\nset(${of}${Unknown} A)\nendmacro()", "function(locate name)\nchoose(na)\nfind_package(${name})\nendfunction()\nlocate(B)", "A_DIR|B_DIR", "")]
    [InlineData("macro(choose)\nset(${Unknown} A)\nendmacro()", "function(locate name)\nchoose()\nfind_package(${name})\nendfunction()\nlocate(B)", "A_DIR|B_DIR", "")]
    [InlineData("function(locate name)\nset(which name)\nset(${which} A)\nfind_package(${name})\nendfunction()", "locate(B)", "A_DIR|B_DIR", "")]
    [InlineData("macro(choose)\nset(out X)\nendmacro()\nfunction(give out)\nchoose()\nset(${out} A PARENT_SCOPE)\nendfunction()", "give(Y)\nfind_package(${X})", "A_DIR", "")]
    [InlineData("macro(choose)\nset(of X)\nendmacro()\nfunction(locate of)\nchoose()\nfind_package(${${of}})\nendfunction()", "set(X A)\nset(Y B)\nlocate(Y)", "A_DIR|B_DIR", "")]
    [InlineData("macro(choose)\ncmake_parse_arguments(OF \"\" \"NAME\" \"\" ${ARGN})\nendmacro()", "function(locate OF_NAME)\nchoose(NAME A)\nfind_package(${OF_NAME})\nendfunction()\nlocate(B)", "A_DIR|B_DIR", "")]
    [InlineData("macro(choose)\nfrom_elsewhere(name)\nendmacro()", "function(locate name)\nchoose()\nfind_package(${name})\nendfunction()\nlocate(B)", "B_DIR", "'find_package(${name})' in '2.cmake'")]
    [InlineData("macro(choose)\nfrom_here(name)\nendmacro()\nfunction(from_here v)\nendfunction()", "function(locate name)\nchoose()\nfind_package(${name})\nendfunction()\nlocate(B)", "B_DIR", "")]
    [InlineData("function(locate OF_VERSION)\nfind_package(OF)\nfind_package(${OF_VERSION})\nendfunction()", "locate(B)", "B_DIR", "'find_package(${OF_VERSION})' in '1.cmake'")]
    [InlineData("macro(choose of)\nfind_package(${of})\nendmacro()", "function(locate OF_VERSION)\nchoose(OF)\nfind_package(${OF_VERSION})\nendfunction()\nlocate(B)", "B_DIR", "'find_package(${OF_VERSION})' in '2.cmake'")]
    [InlineData("set(X Q)\nset(of X)\nstring(APPEND ${of} 2)", "find_package(${X})", "Q2_DIR", "")]
    public void WhatACMakePlaceGivesItsCallersVariable_ReachesThePlaceThatHoldsTheName(string first, string second, string recorded, string untracked)
        => ReadOfCMake("1.cmake", first, second, recorded, untracked);

    /// <summary>
    /// A directory's own file runs in a place of its own, so what its text gives a name reaches no loop that holds it, but
    /// where a command includes that file, or it gives its caller's variable the value. Red where such a file counts as any
    /// other that is included, or as one that never is.
    /// </summary>
    /// <param name="gives">What the directory's file holds.</param>
    /// <param name="runs">How the loop runs it.</param>
    /// <param name="recorded">The variables recorded.</param>
    [Theory]
    [InlineData("set(name A)", "add_subdirectory(sub)\ninclude(more.cmake)", "B_DIR")]
    [InlineData("set(name A)", "include(sub/CMakeLists.txt)", "A_DIR|B_DIR")]
    [InlineData("set(name A)", "include(${Unknown}/CMakeLists.txt)", "A_DIR|B_DIR")]
    [InlineData("set(name A)", "set(f sub/CMakeLists.txt)\ninclude(${f})", "A_DIR|B_DIR")]
    [InlineData("set(name A)", "set(f sub/C)\ninclude(${f}MakeLists.txt)", "A_DIR|B_DIR")]
    [InlineData("set(name A)", "set(f sub)\ninclude(${f}/more.cmake)", "B_DIR")]
    [InlineData("set(name A PARENT_SCOPE)", "add_subdirectory(sub)", "A_DIR|B_DIR")]
    public void WhatACMakeDirectorysFileGives_ReachesWhatHoldsTheName_WhereItRunsThere(string gives, string runs, string recorded)
        => ReadOfCMake("sub/CMakeLists.txt", gives, $"foreach(name B)\n{runs}\nset(D $ENV{{${{name}}_DIR}})\nendforeach()", recorded, untracked: string.Empty);

    /// <summary>
    /// A directory's own file that project() or enable_language() runs, by the variable that names it, runs in the place of
    /// whoever calls it, as an included one does: the places CMake sets on entering a directory, which the top took away, are
    /// none there. Any other file of the tree's it runs (sub/more.cmake, which holds nothing) leaves a directory's file those
    /// CMake sets. A variable between is gone through, however
    /// many there are, each by all it can be: what a made name gives it too, a loop's or a caller's parameter of its name, and
    /// what it was before a command of the tree ran in the row that reads it; one a command no file defines is handed, a
    /// package or a program gives, the files give nothing, or CMake can give a value too, can name any file, and one set with
    /// no value names none. So is one that names the file by a made name, held to it by how that begins and how it ends, past
    /// any variable there but one known never to be none where it stands (Settled.Holds) - as those of one of CMake's variables
    /// begin and end, never as one begins and another ends: CMAKE_PROJECT_lib${V}_FILE is no project's include, and no
    /// toolchain's file (RunsFiles.Kind). Red
    /// where what such a variable is given is not read so (CMakeFile.OfRun, Settled.RunsAny, Settled.Naming).
    /// </summary>
    /// <param name="gives">How the top names the file run.</param>
    /// <param name="runs">What runs it.</param>
    /// <param name="recorded">The variables recorded.</param>
    [Theory]
    [InlineData("set(CMAKE_PROJECT_INCLUDE sub/CMakeLists.txt)", "project(x)", "B_DIR")]
    [InlineData("set(CMAKE_PROJECT_INCLUDE_BEFORE ${CMAKE_CURRENT_LIST_DIR}/sub/CMakeLists.txt)", "project(x)", "B_DIR")]
    [InlineData("set(CMAKE_PROJECT_x_INCLUDE sub/CMakeLists.txt)", "project(x)", "B_DIR")]
    [InlineData("set(f sub/CMakeLists.txt)\nset(CMAKE_PROJECT_INCLUDE ${f})", "project(x)", "B_DIR")]
    [InlineData("set(n CMAKE_PROJECT_INCLUDE)\nset(${n} sub/CMakeLists.txt)", "project(x)", "B_DIR")]
    [InlineData("set(n INCLUDE)\nset(CMAKE_PROJECT_${n} sub/CMakeLists.txt)", "project(x)", "B_DIR")]
    [InlineData("set(p)\nset(${p}CMAKE_PROJECT_INCLUDE sub/CMakeLists.txt)", "project(x)", "B_DIR")]
    [InlineData("set(CMAKE_USER_MAKE_RULES_OVERRIDE sub/CMakeLists.txt)", "enable_language(C)", "B_DIR")]
    [InlineData("set(n INCLUDE)\nset(CMAKE_PROJECT_${n} sub/more.cmake)", "project(x)", "")]
    [InlineData("set(f sub/more.cmake)\nset(CMAKE_PROJECT_INCLUDE ${f})", "project(x)", "")]
    [InlineData("set(g sub/more.cmake)\nset(f ${g})\nset(CMAKE_PROJECT_INCLUDE ${f})", "project(x)", "")]
    [InlineData("set(g sub/CMakeLists.txt)\nset(f ${g})\nset(CMAKE_PROJECT_INCLUDE ${f})", "project(x)", "B_DIR")]
    [InlineData("set(n f)\nset(f sub/more.cmake)\nset(${n} sub/CMakeLists.txt)\nset(CMAKE_PROJECT_INCLUDE ${f})", "project(x)", "B_DIR")]
    [InlineData("set(n one)\nset(f_one sub/more.cmake)\nset(f_${n} sub/CMakeLists.txt)\nset(CMAKE_PROJECT_INCLUDE ${f_one})", "project(x)", "B_DIR")]
    [InlineData("macro(use)\nset(CMAKE_PROJECT_INCLUDE ${f})\nendmacro()\nset(f sub/more.cmake)\nforeach(f sub/CMakeLists.txt)\nuse()\nendforeach()", "project(x)", "B_DIR")]
    [InlineData("set(f sub/more.cmake)\nfunction(inner)\nset(CMAKE_PROJECT_INCLUDE ${f})\nproject(x)\nendfunction()\nfunction(outer f)\ninner()\nendfunction()", "outer(sub/CMakeLists.txt)", "B_DIR")]
    [InlineData("set(f sub/more.cmake)\npick_file(f)\nset(CMAKE_PROJECT_INCLUDE ${f})", "project(x)", "B_DIR")]
    [InlineData("execute_process(COMMAND x OUTPUT_VARIABLE f)\nset(n INCLUDE)\nset(CMAKE_PROJECT_${n} ${f})", "project(x)", "B_DIR")]
    [InlineData("find_package(Foo)\nset(Foo_FILE sub/more.cmake)\nset(CMAKE_PROJECT_INCLUDE ${Foo_FILE})", "project(x)", "B_DIR")]
    [InlineData("set(P_FILE sub/more.cmake)\nfind_package(P)\nset(CMAKE_PROJECT_INCLUDE ${P_FILE})", "project(x)", "B_DIR")]
    [InlineData("set(a f)\nset(b one)\nset(f-one sub/more.cmake)\nset(${a}-${b} sub/CMakeLists.txt)\nset(CMAKE_PROJECT_INCLUDE ${f-one})", "project(x)", "B_DIR")]
    [InlineData("set(n INCLUDE)\nset(CMAKE_PROJECT_${n} $ENV{Y})", "project(x)", "B_DIR")]
    [InlineData("set(V z)\nset(N libz)\nset(CMAKE_PROJECT_lib${V}_INCLUDE sub/CMakeLists.txt)", "project(${N})", "B_DIR")]
    [InlineData("set(V z)\nset(N libz)\nset(CMAKE_PROJECT_lib${V}_FILE sub/CMakeLists.txt)", "project(${N})", "")]
    [InlineData("set(V z)\nset(CMAKE_PROJECT_lib${V}_FILE sub/CMakeLists.txt)", "project(libz)", "")]
    [InlineData("set(V z)\nset(CMAKE_PROJECT_lib${V}_INCLUDE sub/CMakeLists.txt)", "project(libz)", "B_DIR")]
    [InlineData("set(V C)\nset(CMAKE_USER_MAKE_RULES_OVERRIDE_${V} sub/CMakeLists.txt)", "enable_language(Fortran)", "B_DIR")]
    [InlineData("set(V TOOLCHAIN)\nset(CMAKE_${V}_FILE sub/CMakeLists.txt)", "project(x)", "B_DIR")]
    [InlineData("macro(_list)\nset(L sub/CMakeLists.txt)\nendmacro()\nset(L sub/more.cmake)\n_list(APPEND d x)\nlist(GET L 0 f)\nset(CMAKE_PROJECT_INCLUDE ${f})", "project(x)", "B_DIR")]
    [InlineData("set(f)\nset(CMAKE_PROJECT_INCLUDE ${f})", "project(x)", "")]
    [InlineData("function(g)\nset(f)\nendfunction()\nset(CMAKE_PROJECT_INCLUDE ${f})", "project(x)", "")]
    [InlineData("set(CMAKE_PROJECT_INCLUDE ${f})", "project(x)", "B_DIR")]
    [InlineData("set(CMAKE_MODULE_PATH sub/more.cmake)\nset(CMAKE_PROJECT_INCLUDE ${CMAKE_MODULE_PATH})", "project(x)", "B_DIR")]
    [InlineData("set(f ${g})\nset(g ${f})\nset(CMAKE_PROJECT_INCLUDE ${f})", "project(x)", "")]
    [InlineData("set(CMAKE_PROJECT_INCLUDE sub/CMakeLists.txt)", "add_subdirectory(sub)", "")]
    [InlineData("set(CMAKE_PROJECT_y_INCLUDE sub/CMakeLists.txt)", "project(x)", "")]
    public void ADirectorysFileProjectRuns_StandsInThePlaceOfWhoeverCallsIt(string gives, string runs, string recorded)
        => ReadOfCMake("sub/CMakeLists.txt", "find_package(B${CMAKE_SOURCE_DIR})", $"{gives}\nunset(CMAKE_SOURCE_DIR)\n{runs}", recorded, "'find_package(B${CMAKE_SOURCE_DIR})' in 'sub/CMakeLists.txt'", "CMakeLists.txt", besides: "sub/more.cmake");

    /// <summary>Holds the variables a build of a tree of two files of CMake's records, and the reads it says it does not track, to what is expected of it.</summary>
    /// <param name="file">The first file of the tree.</param>
    /// <param name="first">What it holds.</param>
    /// <param name="second">What the second holds.</param>
    /// <param name="recorded">The variables recorded, parted by a bar.</param>
    /// <param name="untracked">The reads said, likewise.</param>
    /// <param name="then">The second file of the tree: <c>2.cmake</c>, an included one, unless another is named.</param>
    /// <param name="cached">A cache variable the leg gives with -D besides, NAME=VALUE, or none.</param>
    /// <param name="toolchain">What the environment's CMAKE_TOOLCHAIN_FILE holds; none where it is not set.</param>
    /// <param name="besides">A third file of the tree, which holds nothing; none where there is none.</param>
    /// <param name="projectPath">The configured project's path, from the tree's root.</param>
    /// <param name="tree">The tree's root, whose file system is asked how its paths compare: a directory none holds, unless one is named.</param>
    private static void ReadOfCMake(string file, string first, string second, string recorded, string untracked, string then = "2.cmake", string? cached = null, string? toolchain = null, string? besides = null, string projectPath = ".", string tree = "tree")
    {
        var project = new ProjectConfig { Name = "main", Type = "cmake", Path = projectPath, CacheVars = { ["Chosen:STRING"] = "C" } };

        if (cached?.Split('=', 2) is [var name, var value])
        {
            project.CacheVars[name] = value;
        }

        var config = new HarnessConfig { Projects = [project], BuildConfigs = { ["shipped"] = new BuildConfiguration() }, Toolchains = { ["any"] = new ToolchainConfig() } };
        var variant = VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "shipped", Toolchain = "any" }, PlatformNames.Linux);
        var request = new BuildRequest("a", tree, project, variant, "linux", 1, "run");
        var sees = new[] { "A_DIR", "B_DIR", "C_DIR", "MY_HOME", "Other", "P2024.01_DIR", "P2024.1_DIR", "PATH", "Q0_DIR", "Q00_DIR", "Q01_DIR", "Q04294967296_DIR", "Q1_DIR", "Q2_DIR", "Q4294967296_DIR", "R1_DIR", "R2024_DIR" }.ToDictionary(name => name, _ => (string?)"so", StringComparer.Ordinal);
        var adapter = BuildAdapters.For("cmake");
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var made = adapter.NoReads();

        if (toolchain is not null)
        {
            sees[CMakeAdapter.ToolchainFile] = toolchain;
        }

        foreach (var (path, holds) in new[] { (file, first), (then, second) }.Concat(besides is null ? [] : [(besides, string.Empty)]))
        {
            made.In(path, "/tree/" + path);
            named.UnionWith(adapter.VariablesNamedIn(holds, made));
        }

        var (given, said) = adapter.GivenUnkept(config, request, sees, named, made, new HarnessFactory().FileSystem, Starts(sees));

        Assert.Equal(
            recorded.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(Of).Order(StringComparer.Ordinal),
            given.Keys.Where(name => name.StartsWith("the variable ", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal(untracked.Split('|', StringSplitOptions.RemoveEmptyEntries), said);
        Assert.DoesNotContain(given.Keys, name => name.StartsWith("every variable ", StringComparison.Ordinal));
    }

    /// <summary>
    /// What CMake's files read of the environment by names they make is told in work linear in what they write: however many
    /// functions name a variable by another's value, calls hand a function a list, names a list gives, references stand in one
    /// another, and macros give a name functions hold. Red where what one name's values are given is made again for each,
    /// where a call's arguments are gone through again for each place, where what reaches a name is given to each that holds
    /// it, where each cache entry a property is set of is given each of its words, or where a name is looked for in a text
    /// each time one asks.
    /// </summary>
    [Fact]
    public void TheVariablesCMakesFilesRead_AreToldInWorkLinearInWhatTheyWrite()
    {
        var told = (Out: true, Untold: 0);

        static string P(int at) => $"P{at:D4}";
        static string Of(string name) => $"${{{name}}}";

        LinearWork.Holds(
            size =>
            {
                var text = "function(need a b)\nfind_package(${a} ${ARGN})\nset(${b} ${a} PARENT_SCOPE)\nendfunction()\nset(P0000 A)\n"
                    + string.Concat(Enumerable.Range(1, size).Select(at =>
                        $"set({P(at)} \"{Of(P(at - 1))}{Of(P(at - 1))}\")\nneed({Of(P(at))} {P(at)} {Of("L")} x)\nlist(APPEND L {P(at)})\nset({Of(P(at))} B)\nset({Of(P(at))}_X C)\n"
                        + $"macro(m{at})\nset(p {P(at)})\nset({Of(P(at))} B)\nendmacro()\nfunction(f{at} p)\nm{at}()\nfind_package({Of("p")})\nendfunction()\nf{at}(A)\n"))
                    + $"find_package({Of(P(size))})\nforeach(p {Of("L")})\nfind_package({Of(Of("p"))})\nendforeach()\n"
                    + $"need({Of("L")}" + string.Concat(Enumerable.Repeat(" A", size)) + ")\n"
                    + $"set_property(CACHE{string.Concat(Enumerable.Range(0, size).Select(at => $" {P(at)}"))} PROPERTY VALUE{string.Concat(Enumerable.Repeat(" A", size))})\n"
                    + "set(D $ENV{" + string.Concat(Enumerable.Repeat("${", size)) + "X" + new string('}', size) + "})\n";

                return () =>
                {
                    var made = BuildAdapters.For("cmake").NoReads();

                    made.In("1.cmake");
                    _ = BuildAdapters.For("cmake").VariablesNamedIn(text, made);

                    var settled = made.Track(".", StringComparison.Ordinal);

                    told = (settled.Names("AAC_DIR"), settled.Untold.Count());
                };
            },
            10,
            "telling what CMake's files read");

        Assert.False(told.Out);
        Assert.True(told.Untold > 0);
    }

    /// <summary>
    /// What a row of <c>list(APPEND)</c> commands leaves a list is kept in work linear in the row, and the reads after it -
    /// a TRANSFORM's function, a GET - take the version that stands: each append's version is the one before it, named once,
    /// and its own items, never what every version before it held given again. Red where a version copies what it adds to.
    /// </summary>
    [Fact]
    public void ARowOfAppendsToAList_IsKeptInWorkLinearInTheRow()
    {
        var told = false;

        LinearWork.Holds(
            size =>
            {
                var text = "function(keep item out)\nfind_package(${item})\nendfunction()\nset(L A)\n"
                    + string.Concat(Enumerable.Range(1, size).Select(at => $"list(APPEND L B{at})\n"))
                    + "list(TRANSFORM L APPLY keep)\nlist(GET L 0 X)\nfind_package(${X})\n";

                return () =>
                {
                    var made = BuildAdapters.For("cmake").NoReads();

                    made.In("1.cmake");
                    _ = BuildAdapters.For("cmake").VariablesNamedIn(text, made);
                    told = made.Track(".", StringComparison.Ordinal).Names("A_DIR");
                };
            },
            10,
            "keeping what a row of appends leaves a list");

        Assert.True(told);
    }

    /// <summary>
    /// A property a response file gives a value - the nearest above what is built, or one it names - is that one's over every
    /// file's, so a read made of it is of every variable, and said. Red where what the response files give is left out of
    /// what is told, where the build would go on from what another <c>OUR_HOME</c> made.
    /// </summary>
    /// <param name="above">What the one read unasked holds.</param>
    /// <param name="more">What the one it can name holds.</param>
    [Theory]
    [InlineData("-p:Prefix=OUR", "")]
    [InlineData("@more.rsp", "-nologo -p:Prefix=OUR")]
    public void AReadMadeOfAPropertyAResponseFileGives_IsOfEveryVariable_Said(string above, string more)
    {
        using var temp = new TempDirectory();
        temp.WriteFile(MSBuildResponseFiles.AboveName, above);
        temp.WriteFile("more.rsp", more);

        var project = new ProjectConfig { Name = "main", Type = "dotnet", Path = "App.slnx" };
        var config = new HarnessConfig { Projects = [project], BuildConfigs = { ["shipped"] = new BuildConfiguration() }, Toolchains = { ["any"] = new ToolchainConfig() } };
        var variant = VariantKey.For(config, new LegConfig { Os = "linux", Processor = "x86_64", Config = "shipped", Toolchain = "any" }, PlatformNames.Linux);
        var request = new BuildRequest("a", temp.Path, project, variant, "linux", 1, "run");
        var made = new MadeVariables();
        const string Read = "$([System.Environment]::GetEnvironmentVariable('$(Prefix)_HOME'))";

        made.In("a.props");
        _ = BuildAdapters.For("dotnet").VariablesNamedIn($"<Project><PropertyGroup><Prefix>MY</Prefix></PropertyGroup><A>{Read}</A></Project>", made);

        var sees = new Dictionary<string, string?> { ["OUR_HOME"] = "so", ["PATH"] = Toolset(temp) };
        var given = BuildAdapters.For("dotnet").GivenUnkept(config, request, sees, new HashSet<string>(), made, new HarnessFactory().FileSystem, Starts(sees)).Unkept;

        Assert.Contains(Of("OUR_HOME"), given.Keys);
        Assert.Contains($"every variable its files read by '{Read}' in 'a.props'", given.Keys);
    }

    /// <summary>
    /// The properties a list of them assigns are told in work linear in the list, one whose name is made of what is read as
    /// any other. Red where the text's parentheses are walked again for each.
    /// </summary>
    [Fact]
    public void ThePropertiesAListAssigns_AreToldInWorkLinearInTheList()
    {
        var told = 0;

        LinearWork.Holds(
            size =>
            {
                var list = string.Concat(Enumerable.Repeat("$(Which)=1;Other=2;", size));
                return () => told = MadeVariables.AssignedIn(list).Count(name => name is null);
            },
            100,
            "telling what a list of properties assigns");

        Assert.True(told >= 100, $"{told} names made of what is read were told.");
    }

    /// <summary>
    /// MSBuild keeps what it made by a project, a file one imports, a rule set or a response file, whatever they say now;
    /// CMake and Dart keep none of it. Each of those kinds is an input of its builds, and says what there is to build: no
    /// source or data does, and of what a person keeps beside something else, none is either.
    /// </summary>
    [Fact]
    public void WhatABuildSystemKeepsThatItMadeByDefinitions_IsItsOwn()
    {
        var adapter = BuildAdapters.For("dotnet");

        Assert.All(
            new[] { "Directory.Build.props", "Directory.Packages.props", "a/x.targets", "a/T.csproj.user", "a/T.FSPROJ.User", "T.csproj", "App.slnx", "r.ruleset", "Directory.Build.rsp", "a/global.json", "a/packages.lock.json" },
            file => Assert.True(adapter.InputKinds.Names(file) && adapter.DefinitionKinds!.Names(file), file));
        Assert.All(
            new[] { "a.cs", "a.fs", "a.vb", "A.razor", "A.cshtml", "A.xaml", "S.resx", "S.settings", ".editorconfig", "a/.globalconfig", "x.json", "app.config" },
            file => Assert.True(!adapter.DefinitionKinds!.Names(file) && adapter.InputKinds.Names(file), file));
        Assert.All(
            new[]
            {
                "App.sln.DotSettings.user", "App.sln.user", "App.slnx.user", "a/Properties/PublishProfiles/Folder.pubxml.user",
                "a.user", "csproj.user", "LICENSE",
            },
            file => Assert.False(adapter.InputKinds.Names(file) || adapter.DefinitionKinds!.Names(file), file));
        Assert.Equal((true, false, false), (adapter.KeepsWhatDefinitionsMade, BuildAdapters.For("cmake").KeepsWhatDefinitionsMade, BuildAdapters.For("dart").KeepsWhatDefinitionsMade));
    }

    /// <summary>A file of each kind that a compile includes is an input of a CMake build.</summary>
    [Fact]
    public void WhatACompileIncludes_IsAnInput()
        => Assert.All(
            new[] { "a.h", "a/b.HPP", "a.inc", "a.def", "a.cuh", "a.ipp", "a.inl", "a.tcc", "a.tpp", "a.txx", "a.h++", "a.hxx" },
            file => Assert.True(BuildAdapters.For("cmake").InputKinds.Names(file), file));

    /// <summary>What a build makes beside a project while it runs, as WPF's does, is none of its tree's files: each build system's own.</summary>
    [Theory]
    [InlineData("a/App_k2v1x0qz_wpftmp.csproj", true)]
    [InlineData("App_k2v1x0qz_WPFTMP.vbproj", true)]
    [InlineData("a_wpftmp/App.csproj", false)]
    [InlineData("a/App_wpftmp.more.csproj", false)]
    public void WhatABuildMakesBesideAProject_IsNoneOfItsTreesFiles(string file, bool made)
    {
        Assert.Equal(made, BuildAdapters.For("dotnet").MakesWhileItBuilds(file));
        Assert.Equal((false, false), (BuildAdapters.For("cmake").MakesWhileItBuilds(file), BuildAdapters.For("dart").MakesWhileItBuilds(file)));
    }

    /// <summary>
    /// Which files say which tests there are to build is each build system's own: a build file or one it imports, wherever
    /// it is, and never what a test is written in, nor a file with no extension. Dart's tests need no build.
    /// </summary>
    [Theory]
    [InlineData("cmake", new[] { "CMakeLists.txt", "tests/cmakelists.txt", "cmake/Add.CMAKE", "CMakePresets.json", "CMakeUserPresets.json" }, new[] { "tests/a.cpp", "README.txt", "Makefile", "other.json" })]
    [InlineData("dotnet", new[] { "App.slnx", "a/T.csproj", "a/T.fsproj", "dirs.proj", "Directory.Build.rsp", "Directory.Packages.props", "x.targets", "global.json", "Some.slnf" }, new[] { "a/T.cs", "other.json", "LICENSE" })]
    [InlineData("dart", null, null)]
    public void TheFilesThatSayWhichTestsThereAre_AreTheBuildSystemsOwn(string type, string[]? are, string[]? areNot)
    {
        var kinds = BuildAdapters.For(type).DefinitionKinds;

        Assert.Equal(are is null, kinds is null);
        Assert.All(are ?? [], file => Assert.True(kinds!.Names(file), file));
        Assert.All(areNot ?? [], file => Assert.False(kinds!.Names(file), file));
        Assert.Equal(type == "dotnet", BuildAdapters.For("dotnet").InputKinds.Covers("Directory.Build.rsp") && type == "dotnet");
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

        Assert.Contains("project 'engine' buildOutputs names {configDir}, which a 'cmake' build that leg 'native' makes names no directory for, as its toolchain names no generator that holds several configurations; name the path its build leaves as written, or the generator", problems);
        Assert.Contains("project 'app' buildOutputs entry 'bin/App/{configdir}/App.dll' names {configdir}, which a build output does not read; the one it reads is {configDir}", problems);
        Assert.DoesNotContain(problems, problem => problem.Contains("'sdk'", StringComparison.Ordinal));
    }

    /// <summary>
    /// A test invocation names {configDir} on a leg whose build system names a directory for its configuration, by the
    /// invocation its own system takes - the leg's own settings, or its project's - and is refused on any other as the file
    /// is read, naming the leg: before the build its tests would come after.
    /// </summary>
    [Theory]
    [InlineData("args")]
    [InlineData("coresArgs")]
    [InlineData("workingDirectory")]
    [InlineData("keepOnFailure")]
    public void ATestInvocationNamingTheConfigurationsDirectory_IsRefusedWhereTheBuildNamesNone(string setting)
    {
        const string Named = "bin/engine/{configDir}/engine";
        var naming = new TestInvocation
        {
            Runner = "x",
            SuccessPattern = "ok",
            Args = setting == "args" ? [Named] : null,
            CoresArgs = setting == "coresArgs" ? ["{cores}", Named] : null,
            WorkingDirectory = setting == "workingDirectory" ? Named : null,
            KeepOnFailure = setting == "keepOnFailure" ? [Named] : null,
        };
        var plain = new TestInvocation { Runner = "x", SuccessPattern = "ok", Args = ["{{configDir}}"], CoresArgs = ["{cores}"], WorkingDirectory = ".", KeepOnFailure = ["a"] };
        var config = new HarnessConfig
        {
            Toolchains = { ["gcc"] = new ToolchainConfig { Env = { ["CC"] = "gcc" } } },
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects =
            [
                new ProjectConfig { Name = "engine", Type = "cmake", DefaultToolchain = { ["linux"] = "gcc", ["macos"] = "gcc" }, Test = new TestConfig { All = naming, Macos = plain } },
                new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", Test = new TestConfig { All = naming } },
            ],
            Legs =
            {
                ["native"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Project = "engine" },
                ["own"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Project = "engine", Test = new TestConfig { All = plain } },
                ["mac"] = new LegConfig { Os = "macos", Processor = "arm64", Config = "debug", Project = "engine" },
                ["sdk"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Project = "app" },
            },
        };

        Assert.Equal(
            ["the test invocation of leg 'native' names {configDir}, which a 'cmake' build that leg 'native' makes names no directory for, as its toolchain names no generator that holds several configurations; name the path its build leaves as written, or the generator"],
            HarnessConfigValidator.Validate(config).Where(problem => problem.Contains("configDir", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A line naming {configDir} is filled in with the directory the leg was placed with, and refused under either policy
    /// where the leg has none or the run reaches no leg: passed through, a program would be handed the name itself.
    /// </summary>
    [Fact]
    public void ALineNamingTheConfigurationsDirectory_IsFilledInAsItsLegWasPlaced_OrRefused()
    {
        var identity = new LegIdentity("arm", "linux", "arm64", "sdk", "shipped", "arm64-sdk-shipped", "local", "r1") { ConfigDirectory = "release" };
        LegPaths Of(LegIdentity? leg) => new("/tree", leg is null ? null : "/tree/build/v") { Identity = leg };

        Assert.Equal("/tree/build/v/bin/App/release/App.dll", LegPathNames.Expand("{buildDir}/bin/App/{configDir}/App.dll", Of(identity), "'probe' run line"));

        foreach (var policy in new[] { PlaceholderPolicy.Refuse, PlaceholderPolicy.LeaveAsWritten })
        {
            var none = Assert.Throws<HarnessException>(() => LegPathNames.Expand("{configDir}", Of(identity with { ConfigDirectory = null }), "'probe' run line", policy));
            var unplaced = Assert.Throws<HarnessException>(() => LegPathNames.Expand("{configDir}", Of(null), "'probe' run line", policy));

            Assert.Equal((HarnessExit.ConfigInvalid, "'probe' run line names '{configDir}', and leg 'arm' has no build whose build system names a directory for its configuration; write the path its build leaves instead."), (none.ExitCode, none.Message));
            Assert.Equal((HarnessExit.UsageError, "'probe' run line names '{configDir}', and this run reaches no leg, so there is nothing to put there. Run it for a leg, or take the name out."), (unplaced.ExitCode, unplaced.Message));
        }
    }

    /// <summary>
    /// Where a generator holds several configurations, a CMake build's {configDir} is the leg's build type; and a leg that says two things is refused, saying what to write: that each of its outputs is in another configuration's directory, or that
    /// ctest runs another's tests. An output beside others can be a dependency's that is always built one way, a file named as a configuration is none's directory, a -C no configuration has may choose among the tests alone, and what a toolchain
    /// that names no generator is built by is not known here: none of these is.
    /// </summary>
    [Fact]
    public void ALegThatNamesAnotherConfigurationThanItBuilds_IsRefused_OnlyWhereItSurelyDoes()
    {
        HarnessConfig Of(string? generator, string built, string tested, params string[] outputs) => new()
        {
            Toolchains = { ["tc"] = new ToolchainConfig { Generator = generator, Env = { ["CC"] = "cc" } } },
            BuildConfigs = { ["this"] = new BuildConfiguration { CmakeBuildType = built }, ["odd"] = new BuildConfiguration { CmakeBuildType = "Odd" } },
            Projects =
            [
                new ProjectConfig
                {
                    Name = "engine",
                    Type = "cmake",
                    BuildOutputs = [.. outputs.Select(output => (BuildOutput)output)],
                    Test = new TestConfig { All = new TestInvocation { Runner = "ctest", Args = ["--test-dir", "{buildDir}", "-C", tested], SuccessPattern = "passed" } },
                },
            ],
            Legs = { ["native"] = new LegConfig { Os = "windows", Processor = "x86_64", Config = "this", Project = "engine", Toolchain = "tc" } },
        };

        IReadOnlyList<string> Refused(string? generator, string built, string tested, params string[] outputs)
            => [.. HarnessConfigValidator.Validate(Of(generator, built, tested, outputs)).Where(problem => problem.Contains("'native'", StringComparison.Ordinal))];

        Assert.Equal(
            [
                "project 'engine' buildOutputs names none in the directory of 'Release', which leg 'native' builds with generator 'Ninja Multi-Config': each is in another configuration's, whose files an earlier build left; write 'bin/{configDir}/engine', '{configDir}/b'",
                "leg 'native' runs ctest with -C debug and builds 'Release' with generator 'Ninja Multi-Config', so its tests would be another build's; write '-C', '{buildType}', which is the configuration each leg builds",
            ],
            Refused("Ninja Multi-Config", "Release", "debug", "bin/Debug/engine", "odd/b"));

        foreach (var (generator, built, tested, outputs) in new (string?, string, string, string[])[]
        {
            ("Xcode", "Release", "{buildType}", ["{configDir}/engine"]),
            ("Visual Studio 18 2026", "Debug", "Debug", ["{configDir}/app.exe", "deps/zlib/Release/zlib.dll"]),
            ("Visual Studio 18 2026", "Debug", "Debug", ["bin/app.exe", "dist/Release/data.bin"]),
            ("Visual Studio 18 2026", "RelWithDebInfo", "relwithdebinfo", ["RelWithDebInfo/app.exe"]),
            ("Visual Studio 18 2026", "Release", "Nightly", ["release/Debug"]),
            ("Visual Studio 18 2026", "Odd", "Odd", ["Odd/app.exe", "MinSizeRel/x.dll"]),
            ("Ninja", "Release", "Debug", ["Debug/engine"]),
            (null, "Release", "Debug", ["Debug/engine"]),
        })
        {
            Assert.Empty(Refused(generator, built, tested, outputs));
        }

        var config = Of("Ninja Multi-Config", "Release", "{buildType}", "{configDir}/engine");
        var variant = VariantKey.For(config, config.Legs["native"], "windows");
        Assert.Equal(["Release/engine"], variant.BuiltProject(config, config.Projects[0]).DeclaredOutputs("windows"));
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
    /// The PATH a build's phases are given is the one their environment sets, whatever its spelling - on every system,
    /// as the start gives the value every spelling of it - none where it removes it, and this process's own where it
    /// sets none.
    /// </summary>
    [Fact]
    public void TheSearch_IsThePathTheBuildsEnvironmentSets_OrThisProcesss()
    {
        var declared = PathSearch.For(
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["Path"] = "/opt/arm/bin" },
            ProgramDirectories.After(["/opt/found"]));

        Assert.Equal("/opt/arm/bin", declared.Path);
        Assert.Equal(["/opt/found"], declared.ProgramDirectories.Appended);
        Assert.Null(PathSearch.For(new Dictionary<string, string?>(StringComparer.Ordinal) { ["path"] = null }, ProgramDirectories.None).Path);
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

    /// <summary>
    /// What this tool says where a command runs in - its heavy leg, its process slot, its agent - differs each run and
    /// chooses nothing of a build: a project that reads every variable is not built from clean for it.
    /// </summary>
    [Fact]
    public void WhereACommandRuns_ChoosesNothingOfABuild()
    {
        string[] own = ["DSSHARNESS_HEAVY_LEG", "DSSHARNESS_PROCESS_SLOT", "DSSHARNESS_UNDER_AGENT", "DSSHARNESS_HELD_TREES"];

        Assert.Equal(own, DssHarness.Core.Execution.WhereItRuns.Variables);
        Assert.Equal(
            ["GIVEN"],
            new DssHarness.Core.Build.BuildVariables(["*"], []).Of(own.Append("GIVEN").Select(name => KeyValuePair.Create(name, (string?)"set")), _ => true).Select(pair => pair.Key));
    }
}
