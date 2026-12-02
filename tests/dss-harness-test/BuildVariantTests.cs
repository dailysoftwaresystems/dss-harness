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
            HostEnvironment = new Dictionary<string, string> { ["PATH"] = "where it was started", ["LIB"] = "there", ["Region"] = "north" },
            HostDeclares = new Dictionary<string, string> { ["lib"] = "the host's", ["Region"] = "north" },
            DeveloperEnvironment = setUp,
            UnsetFirst = ["FETCHED_*"],
        };

        IReadOnlyDictionary<string, string?> Given(BuildRequest asked)
            => BuildAdapters.For(type).GivenUnkept(
                config, asked, BuildAdapters.EnvironmentFor(variant.Overlay(config, project), asked), new HashSet<string>(), new HarnessFactory().FileSystem);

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
    private static string Of(string variable) => $"the variable '{ProcessRunner.NameOf(variable)}'";

    /// <summary>
    /// A variable has one name in what a build is given wherever the system finds it by any spelling, as the shell it is
    /// started from spells it one way or another; where it does not, each spelling is another variable.
    /// </summary>
    [Fact]
    public void AVariableOfAnySpelling_HasOneName_WhereTheSystemFindsItByAny()
    {
        var found = new System.Diagnostics.ProcessStartInfo().Environment;

        found["Spelled"] = "so";

        Assert.Equal(found.ContainsKey("SPELLED"), ProcessRunner.NameOf("Spelled") == ProcessRunner.NameOf("SPELLED"));
        Assert.Equal("SPELLED", ProcessRunner.NameOf("SPELLED"));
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
        var request = new BuildRequest("a", "tree", project, variant, "linux", 1, "run") { HostEnvironment = new Dictionary<string, string> { ["LIB"] = "set up" } };
        var sees = read.Concat(passedOver).Concat(["PATH", "Temp", "Named_By", "other", "Set", "INCLUDE"]).ToDictionary(name => name, name => (string?)("what it says of " + name), StringComparer.Ordinal);

        string[] Given(IReadOnlySet<string>? named)
            => [.. BuildAdapters.For(type).GivenUnkept(config, request, sees, named, new HarnessFactory().FileSystem)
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
    /// by name, and where a package it finds is said to be.
    /// </summary>
    [Theory]
    [InlineData("cmake", """
        set(A "$ENV{FIRST}/x;$ENV{Second Part}") # $ENV{${nested}} says none
        if(DEFINED ENV{THIRD})
        find_package( Boost 1.8 REQUIRED)
        FIND_DEPENDENCY(zlib-ng)
        find_package(${any})
        "toolchainFile": "$env{FOURTH}", "inherits": "$penv{FIFTH}"
        $(NOT) %NOT% ${NOT}
        """, new[] { "FIRST", "Second Part", "THIRD", "Boost_DIR", "zlib-ng_DIR", "FOURTH", "FIFTH" })]
    [InlineData("dotnet", """
        <A Condition="'$(First)' == '' and $( second.Contains('x') )">$([System.IO.Path]::Combine($(Third-Part), 'x'))</A>
        <B>$([System.Environment]::GetEnvironmentVariable('FOURTH'))$([System.Environment]::GetEnvironmentVariable( `FIFTH` ))</B>
        <C X="$([System.Environment]::GetEnvironmentVariable(&quot;SIXTH&quot;))" /> System.Environment.GetEnvironmentVariable("SEVENTH")
        @(Items) %(Not.Any) %NOT% ENV{NOT} $(1st) find_package(Not)
        """, new[] { "First", "second", "Third-Part", "FOURTH", "FIFTH", "SIXTH", "SEVENTH" })]
    [InlineData("dart", "$ENV{NOT} $(NOT)", new string[0])]
    public void TheVariablesAFileNames_AreReadAsItsBuildSystemDoes(string type, string text, string[] named)
        => Assert.Equal(named, BuildAdapters.For(type).VariablesNamedIn(text));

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
            new[] { "a.h", "a/b.HPP", "a.inc", "a.def", "a.cuh", "a.ipp", "a.tcc", "a.hxx" },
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
