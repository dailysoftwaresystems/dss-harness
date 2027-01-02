using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;

namespace DssHarness.Tests;

/// <summary>
/// What a leg runs is decided in three layers, and the two that matter most are the ones a
/// configuration can leave out: a run with no runner does nothing, and a run with no success
/// pattern reports a zero exit code as a pass. Both are refused when the file is read, and the
/// core count is handed over by one implementation rather than two.
/// </summary>
public sealed class TestInvocationResolverTests
{
    /// <summary>
    /// An invocation runs a program's tests where its runner is that program by its name as a program's is read - by its
    /// path or its name, Windows' end and trailing dots gone, in any case - and the first of its args that is no option is
    /// <c>test</c>; a script named after the program is another program.
    /// </summary>
    [Theory]
    [InlineData("dotnet", "test", true)]
    [InlineData("C:\\dotnet\\DOTNET.EXE.", "test", true)]
    [InlineData("/usr/share/dotnet/dotnet", "--nologo|test", true)]
    [InlineData("dotnet.sh", "test", false)]
    [InlineData("dotnet", "build|test", false)]
    public void AnInvocation_RunsTheTestsOfTheProgramItsRunnerIsNamed(string runner, string args, bool runs)
        => Assert.Equal(
            runs,
            new ResolvedTestInvocation(runner, args.Split('|'), null, null, null, null, null, [], [], new EnvironmentVariables(), string.Empty, null)
                .RunsTestsOf("dotnet"));

    [Fact]
    public void AMergedInvocationWithNoSuccessPattern_IsRefused()
    {
        var settings = new TestConfig { All = new TestInvocation { Runner = "ctest" } };

        var refusal = Assert.Throws<HarnessException>(
            () => TestInvocationResolver.Resolve(settings, PlatformNames.Linux));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Contains("successPattern", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void APlatformSectionThatRemovesNothing_StillNeedsTheSuccessPatternFromAll()
    {
        // The platform section names a runner and nothing else, so the pattern has to come from
        // 'all'. A merge that took the platform section whole would silently drop it.
        var settings = new TestConfig
        {
            All = new TestInvocation { Runner = "ctest", SuccessPattern = "tests passed" },
            Windows = new TestInvocation { Runner = "ctest.exe" },
        };

        var invocation = TestInvocationResolver.Resolve(settings, PlatformNames.Windows);

        Assert.Equal("ctest.exe", invocation.Runner);
        Assert.Equal("tests passed", invocation.SuccessPattern);
    }

    /// <summary>
    /// The exclusions an invocation's own args apply: ctest's -E in any spelling and form, the last alone since ctest keeps
    /// the last; ctest's -LE, every one, since ctest reads each; another runner's option, every value it is given; each
    /// split on a declared join, an empty one leaving nothing out; none where no excludeArg is declared.
    /// </summary>
    [Fact]
    public void TheExclusionsOfAnInvocation_AreReadAsItsRunnerReadsThem()
    {
        static IReadOnlyList<string> Of(string runner, string? excludeArg, string? join, params string[] args)
            => TestInvocationResolver.ExclusionsOf(TestInvocationResolver.InvocationFor(
                new TestConfig { All = new TestInvocation { Runner = runner, Args = [.. args], ExcludeArg = excludeArg, ExcludeJoin = join, SuccessPattern = "ok" } },
                "linux"));

        Assert.Equal(["c", "d"], Of("ctest", "-E", "|", "-E", "a|b", "--exclude-regex=c|d"));
        Assert.Equal(["a", "b"], Of("ctest", "-LE", null, "-LE", "a", "--label-exclude", "b"));
        Assert.Equal(["a", "b", "c"], Of("pytest", "--deselect", ",", "--deselect", "a,b", "--deselect", "c"));
        Assert.Empty(Of("ctest", null, null, "-E", "a"));
        Assert.Equal(["a"], Of("ctest", "-E", "|", "-E", "a|"));
    }

    /// <summary>
    /// A system's own section is found however a leg spells its system, as a leg's os is compared everywhere else and as
    /// the configuration is checked: ignoring case.
    /// </summary>
    [Theory]
    [InlineData("Windows")]
    [InlineData("WINDOWS")]
    [InlineData("windows")]
    public void ASystemsOwnSection_IsFoundHoweverALegSpellsItsSystem(string os)
    {
        var settings = new TestConfig
        {
            All = new TestInvocation { Runner = "ctest", SuccessPattern = "tests passed" },
            Windows = new TestInvocation { Runner = "ctest.exe" },
        };

        Assert.Equal("ctest.exe", TestInvocationResolver.InvocationFor(settings, os).Runner);
        Assert.Equal("ctest.exe", TestInvocationResolver.Resolve(settings, os).Runner);
    }

    [Fact]
    public void AMergedInvocationWithNoRunner_IsRefused()
    {
        var settings = new TestConfig { All = new TestInvocation { SuccessPattern = "tests passed" } };

        var refusal = Assert.Throws<HarnessException>(
            () => TestInvocationResolver.Resolve(settings, PlatformNames.MacOs));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Contains("no runner", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ALegsOwnTestSettings_ReplaceTheProjects()
    {
        var project = new ProjectConfig
        {
            Name = "core",
            Type = "cmake",
            Test = new TestConfig { All = new TestInvocation { Runner = "ctest", SuccessPattern = "tests passed" } },
        };

        var leg = new LegConfig
        {
            Os = PlatformNames.Linux,
            Processor = PlatformNames.Arm64,
            Config = "release",

            // A leg that runs another suite - a smoke subset here - declares a section of its own,
            // which replaces the project's rather than merging with it: a half inherited runner is
            // how a leg ends up running the project's suite with its own arguments.
            Test = new TestConfig
            {
                All = new TestInvocation { Runner = "ctest", Args = ["-L", "smoke"], SuccessPattern = "tests passed" },
            },
        };

        var settings = TestInvocationResolver.SettingsFor(new HarnessConfig(), leg, project);

        Assert.NotNull(settings);
        Assert.Equal(["-L", "smoke"], TestInvocationResolver.Resolve(settings, PlatformNames.Linux).Args);
    }

    /// <summary>
    /// A test set is merged per platform like every other setting: a platform's own names its set,
    /// and one naming none runs the set <c>all</c> names, or the project's shared one.
    /// </summary>
    [Fact]
    public void ATestSet_IsMergedPerPlatform_LikeEveryOtherSetting()
    {
        var settings = new TestConfig
        {
            All = new TestInvocation { Runner = "ctest", SuccessPattern = "tests passed" },
            Windows = new TestInvocation { TestSet = "windows" },
        };

        var named = new TestConfig
        {
            All = new TestInvocation { Runner = "ctest", SuccessPattern = "tests passed", TestSet = "sanitized" },
            Windows = new TestInvocation { TestSet = "windows" },
        };

        Assert.Equal("windows", TestInvocationResolver.Resolve(settings, PlatformNames.Windows).TestSet);
        Assert.Null(TestInvocationResolver.Resolve(settings, PlatformNames.Linux).TestSet);
        Assert.Equal("sanitized", TestInvocationResolver.Resolve(named, PlatformNames.Linux).TestSet);
        Assert.Equal("windows", TestInvocationResolver.Resolve(named, PlatformNames.Windows).TestSet);
    }

    /// <summary>
    /// What a failed run keeps as evidence is merged per platform like every other setting, list and cap alike: a
    /// platform's own replaces <c>all</c>'s, and one naming none keeps what <c>all</c> names. Its results are merged
    /// the same way.
    /// </summary>
    [Fact]
    public void WhatIsKeptOnFailure_IsMergedPerPlatform_LikeEveryOtherSetting()
    {
        var settings = new TestConfig
        {
            All = new TestInvocation { Runner = "ctest", SuccessPattern = "tests passed", KeepOnFailure = ["corpus-out"], Results = ["{buildDir}/junit.xml"] },
            Windows = new TestInvocation { KeepOnFailure = ["reports"], Results = ["{buildDir}/out.trx"] },
        };

        var capped = new TestConfig
        {
            All = new TestInvocation { Runner = "ctest", SuccessPattern = "tests passed", KeepOnFailureCapBytes = 1024 },
            Windows = new TestInvocation { KeepOnFailureCapBytes = 4096 },
        };

        Assert.Equal(["reports"], TestInvocationResolver.Resolve(settings, PlatformNames.Windows).KeepOnFailure);
        Assert.Equal(["corpus-out"], TestInvocationResolver.Resolve(settings, PlatformNames.Linux).KeepOnFailure);
        Assert.Equal(["{buildDir}/out.trx"], TestInvocationResolver.Resolve(settings, PlatformNames.Windows).Results);
        Assert.Equal(["{buildDir}/junit.xml"], TestInvocationResolver.Resolve(settings, PlatformNames.Linux).Results);
        Assert.Null(TestInvocationResolver.Resolve(settings, PlatformNames.Linux).KeepOnFailureCapBytes);
        Assert.Equal(4096, TestInvocationResolver.Resolve(capped, PlatformNames.Windows).KeepOnFailureCapBytes);
        Assert.Equal(1024, TestInvocationResolver.Resolve(capped, PlatformNames.Linux).KeepOnFailureCapBytes);
    }

    /// <summary>
    /// A system's own shard form replaces the shared one whole, so that neither is ever half of each; and a system that
    /// declares none is split by the shared one.
    /// </summary>
    [Fact]
    public void ASystemsOwnShardForm_ReplacesTheSharedOneWhole()
    {
        var (shared, own) = (new ShardForm { List = ["--list"], Run = ["{units}"], Report = ["{resultsDir}"] }, new ShardForm { List = ["/list"] });
        var settings = new TestConfig
        {
            All = new TestInvocation { Runner = "mytool", SuccessPattern = "tests passed", Shard = shared },
            Windows = new TestInvocation { Shard = own },
            Linux = new TestInvocation { Runner = "./mytool" },
        };

        Assert.Same(own, TestInvocationResolver.Resolve(settings, PlatformNames.Windows).Shard);
        Assert.Same(shared, TestInvocationResolver.Resolve(settings, PlatformNames.Linux).Shard);
        Assert.Same(shared, TestInvocationResolver.Resolve(settings, PlatformNames.MacOs).Shard);
    }

    [Fact]
    public void AProjectsTestSettings_ApplyWhenTheLegDeclaresNone()
    {
        var project = new ProjectConfig
        {
            Name = "core",
            Type = "cmake",
            Test = new TestConfig { All = new TestInvocation { Runner = "ctest", SuccessPattern = "tests passed" } },
        };

        var leg = new LegConfig { Os = PlatformNames.Linux, Processor = PlatformNames.X64, Config = "release" };

        var settings = TestInvocationResolver.SettingsFor(new HarnessConfig(), leg, project);

        Assert.Same(project.Test, settings);
    }

    [Theory]
    [InlineData("-j", "8")]
    [InlineData("-j8", null)]
    [InlineData("-j=8", null)]
    public void AnExplicitCoreOptionInArgs_BeatsCoresArgs(string option, string? value)
    {
        string[] args = value is null ? [option] : [option, value];

        var command = TestInvocationResolver.CommandFor(
            Invocation(args: args, coresArgs: ["-j", "{cores}"]),
            cores: 6,
            filters: null,
            excludes: null);

        // Nothing is spliced in. Two '-j' options would leave the runner to pick one, and the
        // report would say which count was asked for rather than which one ran.
        Assert.Equal(args, command.Arguments);
    }

    [Fact]
    public void CoresArgs_CarryTheCount_WhenTheArgumentsDoNotSetIt()
    {
        var command = TestInvocationResolver.CommandFor(
            Invocation(args: ["--output-on-failure"], coresArgs: ["-j", "{cores}"]),
            cores: 4,
            filters: null,
            excludes: null);

        Assert.Equal(["--output-on-failure", "-j", "4"], command.Arguments);
    }

    [Fact]
    public void CoresEnv_CarriesTheCount_AlongsideTheInvocationsOwnEnvironment()
    {
        var command = TestInvocationResolver.CommandFor(
            Invocation(
                env: new EnvironmentVariables { ["CTEST_OUTPUT_ON_FAILURE"] = "1" },
                coresEnv: ["CTEST_PARALLEL_LEVEL"]),
            cores: 3,
            filters: null,
            excludes: null);

        Assert.Equal("3", command.Environment["CTEST_PARALLEL_LEVEL"]);
        Assert.Equal("1", command.Environment["CTEST_OUTPUT_ON_FAILURE"]);
    }

    /// <summary>
    /// A filter and each exclusion are spliced in after the invocation's own arguments, each exclusion
    /// after an excludeArg of its own, for a runner that leaves out what each of several given apart
    /// matches.
    /// </summary>
    [Fact]
    public void AFilterAndAnExclusion_AreSplicedInWithTheInvocationsOwnArguments()
    {
        var command = TestInvocationResolver.CommandFor(
            Invocation(args: ["test"], filterArg: "--name", excludeArg: "--exclude-tags", runner: "dart"),
            cores: 6,
            filters: ["parser"],
            excludes: ["slow", "flaky"]);

        Assert.Equal(["test", "--name", "parser", "--exclude-tags", "slow", "--exclude-tags", "flaky"], command.Arguments);
    }

    /// <summary>
    /// The exclusions given are appended, as one more alternative, to the value the invocation's own args
    /// give -LE - in either of ctest's spellings, after it, after '=' or after a space in the same argument -
    /// where it stands and as it is spelled: left apart beside it, ctest leaves out only a test both match.
    /// Where none is given, the args are the author's own, run as written, however many they give.
    /// </summary>
    [Theory]
    [InlineData(new[] { "--output-on-failure", "-LE", "manual" }, new[] { "slow" }, new[] { "--output-on-failure", "-LE", "manual|slow" })]
    [InlineData(new[] { "--output-on-failure", "-LE", "manual" }, new[] { "slow", "gpu" }, new[] { "--output-on-failure", "-LE", "manual|slow|gpu" })]
    [InlineData(new[] { "--label-exclude", "manual", "-V" }, new[] { "slow" }, new[] { "--label-exclude", "manual|slow", "-V" })]
    [InlineData(new[] { "-LE=manual" }, new[] { "slow" }, new[] { "-LE=manual|slow" })]
    [InlineData(new[] { "-LE manual" }, new[] { "slow" }, new[] { "-LE manual|slow" })]
    [InlineData(new[] { "--label-exclude=manual" }, new[] { "slow" }, new[] { "--label-exclude=manual|slow" })]
    [InlineData(new[] { "--output-on-failure", "-LE", "manual" }, new string[0], new[] { "--output-on-failure", "-LE", "manual" })]
    [InlineData(new[] { "-LE", "manual", "-LE", "nightly" }, new string[0], new[] { "-LE", "manual", "-LE", "nightly" })]
    public void AnExclusionTheArgsAlreadyGive_TakesThoseGiven_WhereItStands(string[] args, string[] excludes, string[] expected)
    {
        var command = TestInvocationResolver.CommandFor(
            Invocation(args: args, excludeArg: "-LE", excludeJoin: "|"),
            cores: 6,
            filters: null,
            excludes: excludes);

        Assert.Equal(expected, command.Arguments);
    }

    /// <summary>
    /// Two exclusions the args give apart keep their meaning with one given beside them: each -LE, which ctest
    /// reads as one more a test must match, takes it as one more alternative - "(A and B) or C" is "(A or C) and
    /// (B or C)", measured - and of two -E, which ctest reads the last of, the last takes it. With no join to
    /// give it as one, it is refused.
    /// </summary>
    [Theory]
    [InlineData("-LE", "|", new[] { "-LE", "manual|gpu", "-LE", "slow|gpu" })]
    [InlineData("-E", "|", new[] { "-E", "manual", "-E", "slow|gpu" })]
    [InlineData("-LE", null, null)]
    public void TwoExclusionsTheArgsGiveApart_TakeOneGivenBesideThem_AsCtestReadsThem(string excludeArg, string? join, string[]? expected)
    {
        TestCommand Command() => TestInvocationResolver.CommandFor(
            Invocation(args: [excludeArg, "manual", excludeArg, "slow"], excludeArg: excludeArg, excludeJoin: join), cores: 6, filters: null, excludes: ["gpu"]);

        if (expected is not null)
        {
            Assert.Equal(expected, Command().Arguments);
            return;
        }

        Assert.Equal(HarnessExit.UsageError, Assert.Throws<HarnessException>(Command).ExitCode);
    }

    /// <summary>
    /// An exclusion beside a ctest test preset the args name is refused, naming the preset, where the
    /// preset leaves tests out the same way - itself or through any preset it inherits, across the files
    /// ctest reads presets from - which ctest combines with the command line's so that neither leaves out
    /// what it names: a preset's label exclusion and -LE leave out only a test both match, and -E replaces
    /// the preset's. An empty value clears nothing, measured: ctest takes the first value along the inherits
    /// that says something, and one alone says nothing. A preset that leaves out nothing, or only another way -
    /// choosing tests by the part an exclusion reads among them - runs as asked, and one that cannot be found or
    /// read is refused, as nothing can say.
    /// </summary>
    [Theory]
    [InlineData("plain", "-LE", false)]
    [InlineData("clearing", "-LE", false)]
    [InlineData("labels", "-LE", true)]
    [InlineData("labels", "-E", false)]
    [InlineData("including", "-E", false)]
    [InlineData("labeled", "-LE", false)]
    [InlineData("inheriting", "-LE", true)]
    [InlineData("overriding", "-LE", true)]
    [InlineData("firstEmpty", "-LE", true)]
    [InlineData("names", "-E", true)]
    [InlineData("emptyName", "-E", true)]
    [InlineData("user", "-LE", true)]
    [InlineData("absent", "-LE", true)]
    public void AnExclusionBesideACtestTestPreset_IsRefused_WhereThePresetLeavesTestsOutTheSameWay(string preset, string excludeArg, bool refused)
    {
        using var temp = new TempDirectory();

        WritePresets(temp);

        var invocation = Invocation(args: ["--preset", preset], excludeArg: excludeArg, excludeJoin: "|");

        TestCommand Command() => TestInvocationResolver.CommandFor(
            invocation, cores: 6, filters: null, excludes: ["slow"], new LegPaths(temp.Path, temp.Combine("build")), fileSystem: FileSystem());

        if (!refused)
        {
            Assert.Equal(["--preset", preset, excludeArg, "slow"], Command().Arguments);
            return;
        }

        var refusal = Assert.Throws<HarnessException>(Command);

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains($"test preset '{preset}'", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Several exclusions beside a ctest test preset are refused where one would be, joined into one value or
    /// into the one the args give -LE; beside a preset that leaves out nothing, or leaves tests out only
    /// another way, they reach ctest as one.
    /// </summary>
    [Theory]
    [InlineData("labels", new string[0], null)]
    [InlineData("labels", new[] { "-LE", "manual" }, null)]
    [InlineData("plain", new string[0], new[] { "--preset", "plain", "-LE", "slow|gpu" })]
    [InlineData("plain", new[] { "-LE", "manual" }, new[] { "--preset", "plain", "-LE", "manual|slow|gpu" })]
    [InlineData("names", new string[0], new[] { "--preset", "names", "-LE", "slow|gpu" })]
    public void SeveralExclusionsBesideACtestTestPreset_AreRefusedWhereOneIs(string preset, string[] args, string[]? expected)
    {
        using var temp = new TempDirectory();

        WritePresets(temp);

        TestCommand Command() => TestInvocationResolver.CommandFor(
            Invocation(args: ["--preset", preset, .. args], excludeArg: "-LE", excludeJoin: "|"),
            cores: 6,
            filters: null,
            excludes: ["slow", "gpu"],
            new LegPaths(temp.Path, temp.Combine("build")),
            fileSystem: FileSystem());

        if (expected is not null)
        {
            Assert.Equal(expected, Command().Arguments);
            return;
        }

        Assert.Contains($"test preset '{preset}'", Assert.Throws<HarnessException>(Command).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A preset given after '=' is the same preset, and of two the first is the one ctest uses, while one given
    /// after a space in the same argument is none to ctest; a preset named with a placeholder is read with it
    /// filled in, as the argument itself is - the leg's own operating system, never this machine's; another
    /// runner's --preset is its own, and never read; and a preset that inherits itself or one never declared,
    /// and preset files that include a file through a macro or by a path the runtime rejects, or that nothing
    /// here can read, cannot say what the preset leaves out, so an exclusion beside it is refused.
    /// </summary>
    [Fact]
    public void ATestPreset_IsReadAsCtestReadsIt_OrRefusedWhereItCannotBe()
    {
        using var temp = new TempDirectory();

        WritePresets(temp);

        var paths = new LegPaths(temp.Path, temp.Combine("build"))
        {
            Identity = new LegIdentity("native", "linux", "x86_64", "gcc", "debug", "x86_64-gcc-debug", "local", "run"),
        };

        TestCommand Command(string runner, string[] args, IFileSystem? fileSystem) => TestInvocationResolver.CommandFor(
            Invocation(args: args, excludeArg: "-LE", runner: runner), cores: 6, filters: null, excludes: ["slow"], paths, fileSystem: fileSystem);

        Assert.Throws<HarnessException>(() => Command("ctest", ["--preset=labels"], FileSystem()));
        Assert.Throws<HarnessException>(() => Command("ctest", ["--preset", "labels", "--preset", "plain"], FileSystem()));
        Assert.Equal(["--preset", "plain", "--preset", "labels", "-LE", "slow"], Command("ctest", ["--preset", "plain", "--preset", "labels"], FileSystem()).Arguments);
        Assert.Equal(["--preset", "linux-plain", "-LE", "slow"], Command("ctest", ["--preset", "{os}-plain"], FileSystem()).Arguments);
        Assert.Equal(["--preset labels", "-LE", "slow"], Command("ctest", ["--preset labels"], FileSystem()).Arguments);
        Assert.Contains("test preset 'loopA' inherits itself", Assert.Throws<HarnessException>(() => Command("ctest", ["--preset", "loopA"], FileSystem())).Message, StringComparison.Ordinal);
        Assert.Contains("test preset 'missing' is inherited and not declared", Assert.Throws<HarnessException>(() => Command("ctest", ["--preset", "orphan"], FileSystem())).Message, StringComparison.Ordinal);
        Assert.Equal(["--preset", "labels", "-LE", "slow"], Command("run-suite", ["--preset", "labels"], FileSystem()).Arguments);
        Assert.Contains("nothing here reads the preset files", Assert.Throws<HarnessException>(() => Command("ctest", ["--preset", "plain"], null)).Message, StringComparison.Ordinal);

        temp.WriteFile("CMakeUserPresets.json", """{ "version": 7, "include": ["$penv{PRESETS}/more.json"], "testPresets": [] }""");

        Assert.Contains("whose macros only CMake expands", Assert.Throws<HarnessException>(() => Command("ctest", ["--preset", "plain"], FileSystem())).Message, StringComparison.Ordinal);

        temp.WriteFile("CMakeUserPresets.json", """{ "version": 7, "include": ["more\u0000.json"], "testPresets": [] }""");

        Assert.Contains("could not be read", Assert.Throws<HarnessException>(() => Command("ctest", ["--preset", "plain"], FileSystem())).Message, StringComparison.Ordinal);
    }

    /// <summary>{buildType} in the args is the leg's configuration as its build system names it, beside other text too, and is refused where the configuration names none.</summary>
    [Fact]
    public void TheArgsBuildType_IsTheOneOfTheLegsConfiguration()
    {
        using var temp = new TempDirectory();

        TestCommand Command(string? type) => TestInvocationResolver.CommandFor(
            Invocation(args: ["-C", "{buildType}", "--build-config={buildType}"]), cores: 6, filters: null, excludes: null, new LegPaths(temp.Path, temp.Combine("build")) { BuildType = type }, fileSystem: FileSystem());

        Assert.Equal(["-C", "Release", "--build-config=Release"], Command("Release").Arguments);

        var refused = Assert.Throws<HarnessException>(() => Command(null));
        Assert.Equal((HarnessExit.ConfigInvalid, "test.args names '{buildType}', and the leg's configuration names no build type of its project's build system."), (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// ctest is told the configuration that is built, of the several its build directory holds, where the args name none, ahead of what is asked beside them: told none it runs no test, or one on another configuration's program. One the args name, in
    /// any form, stands alone; no other runner is told, nor ctest where the build holds one configuration.
    /// </summary>
    [Theory]
    [InlineData("ctest", new[] { "--test-dir", "b" }, "Release", new[] { "--test-dir", "b", "-C", "Release", "-R", "unit" })]
    [InlineData("ctest", new[] { "-C", "Nightly" }, "Release", new[] { "-C", "Nightly", "-R", "unit" })]
    [InlineData("ctest", new[] { "--build-config=Nightly" }, "Release", new[] { "--build-config=Nightly", "-R", "unit" })]
    [InlineData("ctest", new[] { "--test-dir", "b" }, null, new[] { "--test-dir", "b", "-R", "unit" })]
    [InlineData("run-suite", new[] { "--test-dir", "b" }, "Release", new[] { "--test-dir", "b", "-R", "unit" })]
    public void Ctest_IsToldTheConfigurationThatIsBuilt_WhereTheArgsNameNone(string runner, string[] args, string? built, string[] given)
    {
        using var temp = new TempDirectory();

        var command = TestInvocationResolver.CommandFor(
            Invocation(args: args) with { Runner = runner, FilterArg = "-R" }, cores: 6, filters: ["unit"], excludes: null, new LegPaths(temp.Path, temp.Combine("build")) { BuiltConfiguration = built }, fileSystem: FileSystem());

        Assert.Equal(given, command.Arguments);
    }

    /// <summary>
    /// A filter beside a -R the args give already, in any spelling and form, or beside a test preset that
    /// chooses tests by name itself, is refused: ctest keeps only the last of them, and the filter would
    /// run tests the settings leave out. Beside neither it runs as asked.
    /// </summary>
    [Theory]
    [InlineData(new[] { "-R", "unit" }, true)]
    [InlineData(new[] { "--tests-regex=unit" }, true)]
    [InlineData(new[] { "--preset", "including" }, true)]
    [InlineData(new[] { "--preset", "labels" }, false)]
    [InlineData(new string[0], false)]
    public void AFilterBesideOneTheArgsOrAPresetGive_IsRefused(string[] args, bool refused)
    {
        using var temp = new TempDirectory();

        WritePresets(temp);

        TestCommand Command() => TestInvocationResolver.CommandFor(
            Invocation(args: args, filterArg: "-R"), cores: 6, filters: ["parser"], excludes: null, new LegPaths(temp.Path, temp.Combine("build")), fileSystem: FileSystem());

        if (!refused)
        {
            Assert.Equal([.. args, "-R", "parser"], Command().Arguments);
            return;
        }

        Assert.Equal(HarnessExit.UsageError, Assert.Throws<HarnessException>(Command).ExitCode);
    }

    /// <summary>
    /// Beside a test preset that takes the union of the tests its filters choose, beside --union in the args -
    /// in either spelling and any form, whatever its value - and beside --rerun-failed, every option that
    /// chooses tests is refused, an exclusion by -LE and a label among them: measured with ctest 4.3.2, the
    /// preset's union runs tests none of them would, beside the args' ctest also runs every test -I picks -
    /// every test, where the args give no -I - whatever -R, -L and -LE say, and --rerun-failed passes over -R,
    /// -L and -LE and runs others for -E.
    /// </summary>
    [Theory]
    [InlineData(new[] { "--preset", "union" }, "filter")]
    [InlineData(new[] { "--preset", "union" }, "exclusion")]
    [InlineData(new[] { "--preset", "union" }, "label")]
    [InlineData(new[] { "--rerun-failed" }, "filter")]
    [InlineData(new[] { "--rerun-failed" }, "exclusion")]
    [InlineData(new[] { "--rerun-failed" }, "label")]
    [InlineData(new[] { "-U", "ON" }, "filter")]
    [InlineData(new[] { "--union=1" }, "exclusion")]
    [InlineData(new[] { "--union", "OFF" }, "label")]
    [InlineData(new[] { "-U" }, "filter")]
    public void EveryOptionThatChoosesTests_IsRefused_BesideAUnionOrARerun(string[] args, string given)
    {
        using var temp = new TempDirectory();

        WritePresets(temp);

        var refusal = Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(
            Invocation(args: args, filterArg: "-R", excludeArg: "-LE", labelArg: "-L"),
            cores: 6,
            filters: given == "filter" ? ["parser"] : null,
            excludes: given == "exclusion" ? ["slow"] : null,
            new LegPaths(temp.Path, temp.Combine("build")),
            labels: given == "label" ? ["unit"] : null,
            fileSystem: FileSystem()));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
    }

    /// <summary>
    /// Whether a test preset takes the union of what its filters choose is decided as ctest decides a flag: by the
    /// preset itself where it says, and otherwise by the first preset along its inherits that says. So a preset
    /// inheriting a union takes it, and one saying otherwise itself, or inheriting first a preset that does, does
    /// not: measured with ctest 4.3.2, the first runs every test, and the others only those all their filters
    /// choose.
    /// </summary>
    [Theory]
    [InlineData("unionInherited", true)]
    [InlineData("unionOff", false)]
    [InlineData("unionSecond", false)]
    public void AUnionAPresetInherits_IsItsOwn_UnlessItSaysOtherwise(string preset, bool refused)
    {
        using var temp = new TempDirectory();

        WritePresets(temp);

        TestCommand Command() => TestInvocationResolver.CommandFor(
            Invocation(args: ["--preset", preset], excludeArg: "-LE"), cores: 6, filters: null, excludes: ["slow"], new LegPaths(temp.Path, temp.Combine("build")), fileSystem: FileSystem());

        if (!refused)
        {
            Assert.Equal(["--preset", preset, "-LE", "slow"], Command().Arguments);
            return;
        }

        Assert.Contains("takes the union", Assert.Throws<HarnessException>(Command).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A label beside a test preset that chooses tests by label itself runs as asked: ctest reads it as one more
    /// label a test must carry, which is what a label asks.
    /// </summary>
    [Fact]
    public void ALabelBesideAPresetChoosingByLabel_RunsAsAsked()
    {
        using var temp = new TempDirectory();

        WritePresets(temp);

        var command = TestInvocationResolver.CommandFor(
            Invocation(args: ["--preset", "labeled"], labelArg: "-L"), cores: 6, filters: null, excludes: null, new LegPaths(temp.Path, temp.Combine("build")), labels: ["unit"], fileSystem: FileSystem());

        Assert.Equal(["--preset", "labeled", "-L", "unit"], command.Arguments);
    }

    /// <summary>
    /// A test preset is read from the directory ctest starts in, where ctest looks for preset files: the
    /// invocation's working directory where it names one, never the tree root's files beside it.
    /// </summary>
    [Fact]
    public void ATestPreset_IsReadFromTheDirectoryCtestStartsIn()
    {
        using var temp = new TempDirectory();

        WritePresets(temp);
        temp.WriteFile(Path.Combine("tests", "CMakePresets.json"), """{ "version": 6, "testPresets": [ { "name": "labels" } ] }""");

        var command = TestInvocationResolver.CommandFor(
            Invocation(args: ["--preset", "labels"], excludeArg: "-LE", workingDirectory: "tests"), cores: 6, filters: null, excludes: ["slow"], new LegPaths(temp.Path, temp.Combine("build")), fileSystem: FileSystem());

        Assert.Equal(["--preset", "labels", "-LE", "slow"], command.Arguments);
    }

    /// <summary>
    /// A working directory rooted but not whole - '\tests' on Windows - has its preset read on the tree's own
    /// drive, where the runner starts, never on whichever drive this process happens to be on.
    /// </summary>
    [Fact]
    public void ATestPresetBesideAWorkingDirectoryOnNoDrive_IsReadOnTheTreesDrive()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has a path rooted at no drive.");

        using var temp = new TempDirectory();
        var drive = string.Equals(Path.GetPathRoot(Environment.CurrentDirectory), @"Z:\", StringComparison.OrdinalIgnoreCase) ? @"Y:\" : @"Z:\";

        temp.WriteFile(Path.Combine("tests", "CMakePresets.json"), """{ "version": 6, "testPresets": [ { "name": "ci" } ] }""");

        var command = TestInvocationResolver.CommandFor(
            Invocation(args: ["--preset", "ci"], excludeArg: "-LE", workingDirectory: @"\tests"),
            cores: 6,
            filters: null,
            excludes: ["slow"],
            new LegPaths(drive + "repo", drive + @"repo\build"),
            fileSystem: new OnDrive(drive, temp.Path));

        Assert.Equal(["--preset", "ci", "-LE", "slow"], command.Arguments);
    }

    /// <summary>
    /// An exclusion by -E beside --union in the args runs as asked: measured with ctest 4.3.2, whatever value
    /// --union is given, ctest leaves out what -E names first, where nothing chooses tests by name too - a test
    /// preset choosing them by label among them.
    /// </summary>
    [Theory]
    [InlineData(new[] { "-U", "ON" }, new[] { "-U", "ON", "-E", "slow" })]
    [InlineData(new[] { "--preset", "labeled", "-U", "ON" }, new[] { "--preset", "labeled", "-U", "ON", "-E", "slow" })]
    public void AnExclusionByName_RunsAsAsked_BesideAUnionInTheArgs(string[] args, string[] expected)
    {
        using var temp = new TempDirectory();

        WritePresets(temp);

        var command = TestInvocationResolver.CommandFor(
            Invocation(args: args, excludeArg: "-E"),
            cores: 6,
            filters: null,
            excludes: ["slow"],
            new LegPaths(temp.Path, temp.Combine("build")),
            fileSystem: FileSystem());

        Assert.Equal(expected, command.Arguments);
    }

    /// <summary>
    /// But not where the args choose tests by name as well, or the test preset they name does: measured with ctest
    /// 4.3.2, beside --union and -R, or a preset setting filter.include.name, -E narrows only the tests that choice
    /// makes, and ctest also runs every test -I picks - every test, where the args give no -I.
    /// </summary>
    [Theory]
    [InlineData(new[] { "-U", "ON", "-R", "parser" }, "with --union and -R, beside both of which - measured with ctest 4.3.2 - -E narrows only the tests -R chooses")]
    [InlineData(new[] { "--tests-regex=parser", "--union=1" }, "with --union and -R, beside both of which - measured with ctest 4.3.2 - -E narrows only the tests -R chooses")]
    [InlineData(new[] { "--preset", "including", "-U", "ON" }, "with --union and test preset 'including', which sets filter.include.name: beside both - measured with ctest 4.3.2 - -E narrows only the tests that filter chooses")]
    public void AnExclusionByName_IsRefused_BesideAUnionAndAChoiceByName(string[] args, string beside)
    {
        using var temp = new TempDirectory();

        WritePresets(temp);

        var refusal = Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(
            Invocation(args: args, excludeArg: "-E"),
            cores: 6,
            filters: null,
            excludes: ["slow"],
            new LegPaths(temp.Path, temp.Combine("build")),
            fileSystem: FileSystem()));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains(beside, refusal.Message, StringComparison.Ordinal);
        Assert.Contains("and ctest also runs every test -I picks, every test where the args give no -I", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A selection ctest could only find empty is refused before anything is built for it: a value one option chooses
    /// tests by that another leaves out by the same part of a test, where the filter, a label or an exclusion given is
    /// one of the two - the other given too, or one the args give, their only -LE beside a test preset that leaves no
    /// label out among them. Measured with ctest 4.3.2, -L x beside -LE x, and -R x beside -E x, choose no test, nor do
    /// -L git-state beside -LE git and -R parser_unit beside -E parser, since ctest finds a pattern anywhere in what it
    /// reads; and ctest says so only after the build: 'No tests were found!!!', exiting 8 under --no-tests=error.
    /// </summary>
    [Theory]
    [InlineData(new string[0], "-LE", null, new[] { "git-state" }, new[] { "git-state" }, "The label 'git-state', given with -L, chooses only tests carrying a label that matches it, and the exclusion 'git-state', given with -LE, leaves every one of them out")]
    [InlineData(new string[0], "-LE", null, new[] { "slow", "git-state" }, new[] { "git-state", "unit" }, "The label 'git-state', given with -L,")]
    [InlineData(new[] { "-L", "git-state" }, "-LE", null, new[] { "git-state" }, new string[0], "-L 'git-state' in the test settings' args chooses only tests carrying a label that matches it, and the exclusion 'git-state'")]
    [InlineData(new[] { "--label-regex=unit", "-L", "fast" }, "-LE", null, new[] { "unit" }, new string[0], "-L 'unit' in the test settings' args")]
    [InlineData(new[] { "-LE", "manual" }, "-LE", null, new string[0], new[] { "manual" }, "and -LE 'manual' in the test settings' args leaves every one of them out")]
    [InlineData(new[] { "-LE", "manual" }, "-LE", null, new[] { "slow" }, new[] { "manual" }, "and -LE 'manual' in the test settings' args leaves every one of them out")]
    [InlineData(new string[0], "-E", "parser", new[] { "parser" }, new string[0], "The filter 'parser', given with -R, chooses only tests whose name matches it, and the exclusion 'parser', given with -E,")]
    [InlineData(new[] { "-E", "flaky", "--exclude-regex", "parser" }, "-LE", "parser", new string[0], new string[0], "and -E 'parser' in the test settings' args")]
    [InlineData(new[] { "-R", "lexer", "--tests-regex", "parser" }, "-E", null, new[] { "parser" }, new string[0], "-R 'parser' in the test settings' args chooses only tests whose name matches it")]
    [InlineData(new[] { "--preset", "plain", "-LE", "manual" }, "-LE", null, new string[0], new[] { "manual" }, "and -LE 'manual' in the test settings' args leaves every one of them out")]
    [InlineData(new string[0], "-LE", null, new[] { "git" }, new[] { "git-state" }, "The label 'git-state', given with -L, chooses only tests carrying a label that matches it, and the exclusion 'git', given with -LE, leaves every one of them out, since ctest finds 'git' in all 'git-state' matches")]
    [InlineData(new string[0], "-E", "parser_unit", new[] { "parser" }, new string[0], "The filter 'parser_unit', given with -R, chooses only tests whose name matches it, and the exclusion 'parser', given with -E, leaves every one of them out, since ctest finds 'parser' in all 'parser_unit' matches")]
    public void ASelectionCtestCouldOnlyFindEmpty_IsRefused(string[] args, string excludeArg, string? filter, string[] excludes, string[] labels, string said)
    {
        using var temp = new TempDirectory();

        WritePresets(temp);

        var refusal = Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(
            Invocation(args: args, filterArg: "-R", excludeArg: excludeArg, excludeJoin: "|", labelArg: "-L"),
            cores: 6,
            Units(filter),
            excludes,
            new LegPaths(temp.Path, temp.Combine("build")),
            labels,
            FileSystem()));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains(said, refusal.Message, StringComparison.Ordinal);
        Assert.EndsWith("so ctest would choose no test - and say so only once the leg had been built for it. Take one of them out.", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Only a selection ctest is bound to find empty is refused, read as ctest reads its options: two patterns spelled
    /// apart may still choose a test - a pattern ctest reads specially, a value that holds the other only the other
    /// way round, or one spelled in another case, since ctest matches case as written; a name is not a label; of two
    /// values the args give -LE ctest leaves out only a test both match, and of two they give -R or -E it keeps the
    /// last; a preset the args name that leaves out tests by label too may leave out only a test both match, so their
    /// one -LE is not all there is; another runner's options are its own; and the args alone run as their author wrote
    /// them. Measured with ctest 4.3.2: -L git-state beside -LE ^git-state$ runs a test labelled git-state-slow, -R
    /// parser beside -E parser_unit runs parser, -L Git-State beside -LE git-state runs a test labelled Git-State, and
    /// a preset leaving out one label beside -LE nightly and -L nightly runs a test labelled nightly alone.
    /// </summary>
    [Theory]
    [InlineData("ctest", new string[0], "-LE", null, new[] { "^git-state$" }, new[] { "git-state" }, new[] { "-LE", "^git-state$", "-L", "git-state" })]
    [InlineData("ctest", new[] { "-R", "parser" }, "-E", null, new[] { "parser_unit" }, new string[0], new[] { "-R", "parser", "-E", "parser_unit" })]
    [InlineData("ctest", new string[0], "-LE", null, new[] { "git-state" }, new[] { "Git-State" }, new[] { "-LE", "git-state", "-L", "Git-State" })]
    [InlineData("ctest", new string[0], "-E", null, new[] { "git-state" }, new[] { "git-state" }, new[] { "-E", "git-state", "-L", "git-state" })]
    [InlineData("ctest", new[] { "-LE", "slow", "-LE", "manual" }, "-LE", null, new string[0], new[] { "manual" }, new[] { "-LE", "slow", "-LE", "manual", "-L", "manual" })]
    [InlineData("ctest", new[] { "-R", "parser", "-R", "lexer" }, "-E", null, new[] { "parser" }, new string[0], new[] { "-R", "parser", "-R", "lexer", "-E", "parser" })]
    [InlineData("ctest", new[] { "-E", "parser", "-E", "flaky" }, "-LE", "parser", new string[0], new string[0], new[] { "-E", "parser", "-E", "flaky", "-R", "parser" })]
    [InlineData("ctest", new[] { "--preset", "labels", "-LE", "nightly" }, "-LE", null, new string[0], new[] { "nightly" }, new[] { "--preset", "labels", "-LE", "nightly", "-L", "nightly" })]
    [InlineData("ctest", new[] { "-L", "unit", "-LE", "unit" }, "-LE", null, new string[0], new string[0], new[] { "-L", "unit", "-LE", "unit" })]
    [InlineData("dart", new string[0], "-LE", null, new[] { "git-state" }, new[] { "git-state" }, new[] { "-LE", "git-state", "-L", "git-state" })]
    public void ASelectionCtestMayFindATestIn_RunsAsAsked(
        string runner,
        string[] args,
        string excludeArg,
        string? filter,
        string[] excludes,
        string[] labels,
        string[] expected)
    {
        using var temp = new TempDirectory();

        WritePresets(temp);

        var command = TestInvocationResolver.CommandFor(
            Invocation(args: args, filterArg: "-R", excludeArg: excludeArg, excludeJoin: "|", labelArg: "-L", runner: runner),
            cores: 6,
            Units(filter),
            excludes,
            new LegPaths(temp.Path, temp.Combine("build")),
            labels,
            FileSystem());

        Assert.Equal(expected, command.Arguments);
    }

    /// <summary>
    /// A filter, an exclusion or a label given empty, or as spaces alone, is refused: ctest reads an empty one as
    /// not given at all, and joined with another as matching everything, and spaces alone are a value lost on the
    /// way. So is an empty exclusion in the args one given would be joined with.
    /// </summary>
    [Theory]
    [InlineData("", new string[0], new string[0], new string[0])]
    [InlineData(" ", new string[0], new string[0], new string[0])]
    [InlineData(null, new[] { "" }, new string[0], new string[0])]
    [InlineData(null, new[] { " " }, new string[0], new string[0])]
    [InlineData(null, new string[0], new[] { "" }, new string[0])]
    [InlineData(null, new string[0], new[] { " " }, new string[0])]
    [InlineData(null, new[] { "slow" }, new string[0], new[] { "-LE", "" })]
    public void AFilterAnExclusionOrALabelOfNothing_IsRefused(string? filter, string[] excludes, string[] labels, string[] args)
    {
        var refusal = Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(
            Invocation(args: args, filterArg: "-R", excludeArg: "-LE", excludeJoin: "|", labelArg: "-L"), cores: 6, filters: Units(filter), excludes: excludes, labels: labels));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("given empty, or as spaces alone", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The exclusions given are appended to the value the args give -E, in either spelling and each form ctest
    /// takes, where it stands: ctest keeps only the last -E, which then leaves out both.
    /// </summary>
    [Theory]
    [InlineData(new[] { "--exclude-regex", "flaky" }, new[] { "--exclude-regex", "flaky|slow" })]
    [InlineData(new[] { "-E=flaky" }, new[] { "-E=flaky|slow" })]
    [InlineData(new[] { "--exclude-regex flaky" }, new[] { "--exclude-regex flaky|slow" })]
    public void AnExclusionByNameTheArgsGive_TakesThoseGiven_WhereItStands(string[] args, string[] expected)
    {
        var command = TestInvocationResolver.CommandFor(
            Invocation(args: args, excludeArg: "-E", excludeJoin: "|"), cores: 6, filters: null, excludes: ["slow"]);

        Assert.Equal(expected, command.Arguments);
    }

    /// <summary>
    /// Another runner's exclusions in its args are lifted out and joined with those given where it declares a
    /// join, and left apart where it declares none: what it makes of one given twice is its own.
    /// </summary>
    [Theory]
    [InlineData("|", new[] { "test", "--exclude-tags", "manual|slow" })]
    [InlineData(null, new[] { "test", "--exclude-tags", "manual", "--exclude-tags", "slow" })]
    public void AnotherRunnersExclusionsInItsArgs_AreJoinedWhereItSaysSo(string? join, string[] expected)
    {
        var command = TestInvocationResolver.CommandFor(
            Invocation(args: ["test", "--exclude-tags", "manual"], excludeArg: "--exclude-tags", excludeJoin: join, runner: "dart"), cores: 6, filters: null, excludes: ["slow"]);

        Assert.Equal(expected, command.Arguments);
    }

    /// <summary>
    /// Test presets as ctest reads them. CMakePresets.json holds a preset that sets nothing, one for Linux that
    /// sets nothing either and one for each other operating system that leaves tests out by label, two that
    /// inherit each other, one inheriting a preset never declared, one that leaves tests out by label, one
    /// inheriting that, one inheriting
    /// it and setting it to nothing itself, one setting it to nothing and inheriting nothing, one inheriting a
    /// preset that sets it to nothing and then the one that leaves tests out by label, one that leaves tests out
    /// by name, one inheriting that and setting it to nothing itself, one that chooses tests by name, one that
    /// chooses them by label, one that takes the union of what its filters choose, one inheriting that, one
    /// inheriting it and saying it takes none, and one inheriting first a preset saying it takes none and then
    /// the union. CMakeUserPresets.json, including the first, holds a preset inheriting the one that leaves tests
    /// out by label.
    /// </summary>
    private static void WritePresets(TempDirectory temp)
    {
        temp.WriteFile("CMakePresets.json", """
            {
              "version": 6,
              "testPresets": [
                { "name": "plain" },
                { "name": "linux-plain" },
                { "name": "windows-plain", "filter": { "exclude": { "label": "manual" } } },
                { "name": "macos-plain", "filter": { "exclude": { "label": "manual" } } },
                { "name": "loopA", "inherits": "loopB" },
                { "name": "loopB", "inherits": "loopA" },
                { "name": "orphan", "inherits": "missing" },
                { "name": "labels", "filter": { "exclude": { "label": "manual" } } },
                { "name": "inheriting", "inherits": "labels" },
                { "name": "overriding", "inherits": ["labels"], "filter": { "exclude": { "label": "" } } },
                { "name": "clearing", "filter": { "exclude": { "label": "" } } },
                { "name": "emptyLabels", "hidden": true, "filter": { "exclude": { "label": "" } } },
                { "name": "firstEmpty", "inherits": ["emptyLabels", "labels"] },
                { "name": "names", "filter": { "exclude": { "name": "^flaky_" } } },
                { "name": "emptyName", "inherits": "names", "filter": { "exclude": { "name": "" } } },
                { "name": "including", "filter": { "include": { "name": "^unit_" } } },
                { "name": "labeled", "filter": { "include": { "label": "^fast$" } } },
                { "name": "union", "filter": { "include": { "useUnion": true } } },
                { "name": "unionInherited", "inherits": "union" },
                { "name": "unionOff", "inherits": "union", "filter": { "include": { "useUnion": false } } },
                { "name": "noUnion", "hidden": true, "filter": { "include": { "useUnion": false } } },
                { "name": "unionSecond", "inherits": ["noUnion", "union"] }
              ]
            }
            """);
        temp.WriteFile("CMakeUserPresets.json", """
            { "version": 6, "include": ["CMakePresets.json"], "testPresets": [ { "name": "user", "inherits": "labels" } ] }
            """);
    }

    private static PhysicalFileSystem FileSystem() => new(FilePermissionsFactory.Create());

    /// <summary>
    /// A file system that holds, on <paramref name="drive"/>, what <paramref name="root"/> holds, and nothing
    /// anywhere else: a drive this machine need not have.
    /// </summary>
    private sealed class OnDrive(string drive, string root) : PassThroughFileSystem(FileSystem())
    {
        public override bool FileExists(string path) => On(path) && base.FileExists(Mapped(path));

        public override Stream OpenRead(string path) => base.OpenRead(Mapped(path));

        private bool On(string path) => path.StartsWith(drive, StringComparison.OrdinalIgnoreCase);

        private string Mapped(string path) => On(path) ? Path.Combine(root, path[drive.Length..]) : path;
    }

    /// <summary>
    /// ctest given several exclusions apart, with no join to give them as one, is refused, naming the
    /// join to declare: it would leave out only a test every one matches, or only what the last does,
    /// and the leg would report a selection nobody asked for. The args' own count among them. One given
    /// beside nothing is passed as it is, and args that alone give several are the author's own, run as
    /// written.
    /// </summary>
    [Theory]
    [InlineData(new string[0], new[] { "slow", "gpu" }, null)]
    [InlineData(new[] { "-LE", "manual" }, new[] { "slow" }, null)]
    [InlineData(new[] { "--label-exclude", "manual" }, new[] { "slow" }, null)]
    [InlineData(new[] { "-LE=manual" }, new[] { "slow" }, null)]
    [InlineData(new string[0], new[] { "slow" }, new[] { "-LE", "slow" })]
    [InlineData(new[] { "-LE", "manual", "-LE", "nightly" }, new string[0], new[] { "-LE", "manual", "-LE", "nightly" })]
    public void CtestGivenSeveralExclusionsApart_IsRefused_NamingTheJoin(string[] args, string[] excludes, string[]? passed)
    {
        var invocation = Invocation(args: args, excludeArg: "-LE");

        if (passed is not null)
        {
            Assert.Equal(passed, TestInvocationResolver.CommandFor(invocation, cores: 6, filters: null, excludes: excludes).Arguments);
            return;
        }

        var refusal = Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(invocation, cores: 6, filters: null, excludes: excludes));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("\"excludeJoin\": \"|\"", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// ctest is known by its program's name, however its path or case is spelled, and only ctest is
    /// refused several exclusions apart: another runner, whatever its excludeArg, is given each one.
    /// </summary>
    [Theory]
    [InlineData("ctest", true)]
    [InlineData("CTEST.EXE", true)]
    [InlineData("cmake/bin/ctest", true)]
    [InlineData("run-suite", false)]
    public void OnlyCtest_IsRefusedSeveralExclusionsApart(string runner, bool refused)
    {
        var invocation = Invocation(excludeArg: "-E", runner: runner);

        if (!refused)
        {
            Assert.Equal(["-E", "a", "-E", "b"], TestInvocationResolver.CommandFor(invocation, cores: 6, filters: null, excludes: ["a", "b"]).Arguments);
            return;
        }

        var refusal = Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(invocation, cores: 6, filters: null, excludes: ["a", "b"]));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
    }

    /// <summary>
    /// An empty excludeJoin gives each exclusion an excludeArg of its own, which lets an operating system's
    /// section whose runner leaves out each of several given apart say so over the shared section's join.
    /// </summary>
    [Fact]
    public void AnEmptyExcludeJoin_GivesEachExclusionItsOwn_OverTheSharedJoin()
    {
        var settings = new TestConfig
        {
            All = new TestInvocation { Runner = "ctest", SuccessPattern = "tests passed", ExcludeArg = "-LE", ExcludeJoin = "|" },
            Linux = new TestInvocation { Runner = "dart", ExcludeArg = "--exclude-tags", ExcludeJoin = string.Empty },
        };

        Assert.Equal(
            ["--exclude-tags", "slow", "--exclude-tags", "gpu"],
            TestInvocationResolver.CommandFor(TestInvocationResolver.Resolve(settings, PlatformNames.Linux), cores: 6, filters: null, excludes: ["slow", "gpu"]).Arguments);
        Assert.Equal(
            ["-LE", "slow|gpu"],
            TestInvocationResolver.CommandFor(TestInvocationResolver.Resolve(settings, PlatformNames.Windows), cores: 6, filters: null, excludes: ["slow", "gpu"]).Arguments);
    }

    [Fact]
    public void AFilterWithNoFilterArg_IsRefused()
    {
        var refusal = Assert.Throws<HarnessException>(
            () => TestInvocationResolver.CommandFor(Invocation(), cores: 6, filters: ["parser"], excludes: null));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("filterArg", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Several exclusions reach a runner that declares excludeJoin as one value joined by it, and one
    /// exclusion as itself: ctest, given -LE apart, leaves out only a test whose labels match every one,
    /// and given -E apart only what the last matches.
    /// </summary>
    [Theory]
    [InlineData(new[] { "slow", "gpu" }, new[] { "-LE", "slow|gpu" })]
    [InlineData(new[] { "slow" }, new[] { "-LE", "slow" })]
    public void SeveralExclusions_AreJoinedIntoOne_WhereTheInvocationSaysHow(string[] excludes, string[] expected)
    {
        var command = TestInvocationResolver.CommandFor(Invocation(excludeArg: "-LE", excludeJoin: "|"), cores: 6, filters: null, excludes: excludes);

        Assert.Equal(expected, command.Arguments);
    }

    /// <summary>
    /// An option that ends with a <c>=</c> is given each value in its own argument, and any other in the next: a filter's,
    /// an exclusion's and a label's. The exclusions its args give in that form are found, and joined with those given.
    /// </summary>
    [Fact]
    public void AnOptionThatEndsWithAnEqualsSign_IsGivenItsValueInItsOwnArgument()
    {
        var joined = Invocation(args: ["--fast"], filterArg: "--only=", excludeArg: "--skip=", labelArg: "--tag=", runner: "run-suite");

        Assert.Equal(
            ["--fast", "--only=a b", "--only=c", "--skip=d", "--tag=e"],
            TestInvocationResolver.CommandFor(joined, cores: 6, filters: ["a b", "c"], excludes: ["d"], labels: ["e"]).Arguments);
        Assert.Equal(
            ["--fast", "--only", "a", "--skip", "d", "--tag", "e"],
            TestInvocationResolver.CommandFor(
                joined with { FilterArg = "--only", ExcludeArg = "--skip", LabelArg = "--tag" }, cores: 6, filters: ["a"], excludes: ["d"], labels: ["e"]).Arguments);

        var skips = joined with { Args = ["--skip=x", "--fast"], ExcludeJoin = "," };

        Assert.Equal(["--fast", "--skip=x,d"], TestInvocationResolver.CommandFor(skips, cores: 6, filters: null, excludes: ["d"]).Arguments);
        Assert.Equal(["x"], TestInvocationResolver.ExclusionsOf(skips));
    }

    /// <summary>
    /// Several filter units reach GoogleTest, which keeps only the last filter it is given, as one value joined by ':'. One
    /// of several that holds a '-', after which it reads every pattern as one to leave out, is refused, and so is a filter
    /// beside its args' own; one given alone is its own to read.
    /// </summary>
    [Fact]
    public void SeveralFilterUnits_ReachGoogleTestJoined_AndNoneMayLeaveOutAnothers()
    {
        var googleTest = Invocation(args: ["--gtest_color=no"], filterArg: "--gtest_filter=", runner: "./unit");

        Assert.Empty(TestInvocationResolver.Misread(googleTest));
        Assert.Equal(
            ["--gtest_color=no", "--gtest_filter=Math.Adds:Text.*"],
            TestInvocationResolver.CommandFor(googleTest, cores: 6, filters: ["Math.Adds", "Text.*"], excludes: null).Arguments);
        Assert.Equal(
            ["--gtest_color=no", "--gtest_filter=Math.*-Math.Slow"],
            TestInvocationResolver.CommandFor(googleTest, cores: 6, filters: ["Math.*-Math.Slow"], excludes: null).Arguments);

        Assert.Equal(
            (HarnessExit.UsageError,
                "2 filter units would reach GoogleTest as one filter, in which every pattern after the first '-' is one to leave out, whichever "
                + "unit it is of, and 'Math.*-Math.Slow' holds one: never the tests any of them names. Give that unit in a run of its own."),
            Refused(googleTest, "Math.*-Math.Slow", "Text.*"));
        Assert.Equal(
            (HarnessExit.UsageError,
                "2 filter units would reach GoogleTest apart, the test settings' filterJoin being empty: each after --gtest_filter=, of which it "
                + "keeps only the last - never the tests any of them names. Leave filterJoin out of the test settings, so they reach it as one "
                + "filter, joined by ':'."),
            Refused(googleTest with { FilterJoin = string.Empty }, "Math.Adds", "Text.*"));
        Assert.Equal(
            (HarnessExit.UsageError,
                "A filter was given, and the test settings' args give --gtest_filter= already, of which GoogleTest keeps only the last: the "
                + "filter would not choose the tests it names among theirs. Give it in the args, or take theirs out."),
            Refused(googleTest with { Args = ["--gtest_filter=Math.*"] }, "Math.Adds"));

        static (int, string) Refused(ResolvedTestInvocation invocation, params string[] filters)
        {
            var refused = Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(invocation, cores: 6, filters: filters, excludes: null));

            return (refused.ExitCode, refused.Message);
        }
    }

    /// <summary>
    /// Several filter units reach a runner that declares filterJoin as one value joined by it, so the tests any of them
    /// names run, and one unit as itself; a runner the harness does not know without one is given each after a filterArg
    /// of its own, an empty filterJoin doing that over the join the shared section declares, which an operating system's
    /// own replaces as every other field is; ctest without one is given them joined by '|', the join the harness owns for
    /// it; and ctest, which given -R twice keeps only the last, is refused several apart where its filterJoin is empty,
    /// naming the join a filterJoin left out gives.
    /// </summary>
    [Fact]
    public void SeveralFilterUnits_AreJoinedWhereTheInvocationSaysHow_AndGivenApartWhereItDoesNot()
    {
        Assert.Equal(
            ["-R", "parser|lexer"],
            TestInvocationResolver.CommandFor(Invocation(filterArg: "-R", filterJoin: "|"), cores: 6, filters: ["parser", "lexer"], excludes: null).Arguments);
        Assert.Equal(
            ["-R", "parser"],
            TestInvocationResolver.CommandFor(Invocation(filterArg: "-R", filterJoin: "|"), cores: 6, filters: ["parser"], excludes: null).Arguments);
        Assert.Equal(
            ["--name", "parser", "--name", "lexer"],
            TestInvocationResolver.CommandFor(Invocation(filterArg: "--name", runner: "run-suite"), cores: 6, filters: ["parser", "lexer"], excludes: null).Arguments);
        Assert.Empty(TestInvocationResolver.CommandFor(Invocation(filterArg: "-R", filterJoin: "|"), cores: 6, filters: [], excludes: null).Arguments);

        var settings = new TestConfig
        {
            All = new TestInvocation { Runner = "ctest", SuccessPattern = "tests passed", FilterArg = "-R", FilterJoin = "|" },
            Linux = new TestInvocation { Runner = "run-suite", FilterArg = "--name", FilterJoin = string.Empty },
            Macos = new TestInvocation { Runner = "run-suite", FilterArg = "--name", FilterJoin = "," },
        };

        Assert.Equal(
            ["--name", "parser", "--name", "lexer"],
            TestInvocationResolver.CommandFor(TestInvocationResolver.Resolve(settings, PlatformNames.Linux), cores: 6, filters: ["parser", "lexer"], excludes: null).Arguments);
        Assert.Equal(
            ["--name", "parser,lexer"],
            TestInvocationResolver.CommandFor(TestInvocationResolver.Resolve(settings, PlatformNames.MacOs), cores: 6, filters: ["parser", "lexer"], excludes: null).Arguments);
        Assert.Equal(
            ["-R", "parser|lexer"],
            TestInvocationResolver.CommandFor(TestInvocationResolver.Resolve(settings, PlatformNames.Windows), cores: 6, filters: ["parser", "lexer"], excludes: null).Arguments);

        Assert.Equal(["-R", "parser|lexer"], TestInvocationResolver.CommandFor(Invocation(filterArg: "-R"), cores: 6, filters: ["parser", "lexer"], excludes: null).Arguments);

        var refusal = Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(Invocation(filterArg: "-R", filterJoin: string.Empty), cores: 6, filters: ["parser", "lexer"], excludes: null));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Equal(
            "2 filter units would reach ctest apart, the test settings' filterJoin being empty: each after -R, of which it keeps only the last - never the tests any of them names. Leave filterJoin out of the test settings, so they reach it as one regular expression, joined by '|'.",
            refusal.Message);
        Assert.Equal(["-R", "parser"], TestInvocationResolver.CommandFor(Invocation(filterArg: "-R", filterJoin: string.Empty), cores: 6, filters: ["parser"], excludes: null).Arguments);
    }

    /// <summary>
    /// Several filter units reach dotnet test and dart test as one value joined by '|' - declared, or the harness's own
    /// join where none is - and one unit reaches each as itself; each is refused them apart as ctest is, where its
    /// filterJoin is empty, naming what it makes of its option given twice and the join a filterJoin left out gives -
    /// dotnet test refuses a second --filter, dart test runs only a test every --name matches - and dart's --plain-name,
    /// which reads plain text, is refused several either way, naming --name.
    /// </summary>
    [Fact]
    public void SeveralFilterUnits_ReachDotnetTestAndDartTestJoined_AndAreRefusedApart()
    {
        var dotnet = Invocation(args: ["test", "--no-build"], filterArg: "--filter", runner: "dotnet");
        var dart = Invocation(args: ["test"], filterArg: "--name", runner: "/usr/lib/dart/bin/dart");
        var plain = Invocation(args: ["test"], filterArg: "-N", runner: "dart", filterJoin: "|");

        Assert.Equal(
            "2 filter units would reach dotnet test apart, the test settings' filterJoin being empty: each after --filter, of which it takes one alone, refusing a command line that gives it twice - never the tests any of them names. Leave filterJoin out of the test settings, so they reach it as one filter expression, joined by '|'.",
            Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(dotnet with { FilterJoin = string.Empty }, cores: 6, filters: ["ReportTests", "FrameTests"], excludes: null)).Message);
        Assert.Equal(
            "3 filter units would reach dart test apart, the test settings' filterJoin being empty: each after --name, of which it runs only a test whose name matches every one - never the tests any of them names. Leave filterJoin out of the test settings, so they reach it as one regular expression, joined by '|'.",
            Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(dart with { FilterJoin = string.Empty }, cores: 6, filters: ["parser", "lexer", "frame"], excludes: null)).Message);

        var refused = Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(plain, cores: 6, filters: ["parser", "lexer"], excludes: null));

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            "2 filter units would reach dart test after -N, which reads its value as plain text: given apart it runs only a test whose name holds every one, and joined it would look for the join as text - never the tests any of them names. Declare filterArg '--name' in the test settings, so they reach it as one regular expression, joined by '|'.",
            refused.Message);
        Assert.Equal(refused.Message, Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(plain with { FilterJoin = null }, cores: 6, filters: ["parser", "lexer"], excludes: null)).Message);

        Assert.Equal(["test", "--no-build", "--filter", "ReportTests|FrameTests"], TestInvocationResolver.CommandFor(dotnet, cores: 6, filters: ["ReportTests", "FrameTests"], excludes: null).Arguments);
        Assert.Equal(["test", "--name", "parser|lexer"], TestInvocationResolver.CommandFor(dart, cores: 6, filters: ["parser", "lexer"], excludes: null).Arguments);
        Assert.Equal(["test", "--no-build", "--filter", "ReportTests|FrameTests"], TestInvocationResolver.CommandFor(dotnet with { FilterJoin = "|" }, cores: 6, filters: ["ReportTests", "FrameTests"], excludes: null).Arguments);
        Assert.Equal(["test", "--name", "parser|lexer"], TestInvocationResolver.CommandFor(dart with { FilterJoin = "|" }, cores: 6, filters: ["parser", "lexer"], excludes: null).Arguments);
        Assert.Equal(["test", "--no-build", "--filter", "ReportTests"], TestInvocationResolver.CommandFor(dotnet, cores: 6, filters: ["ReportTests"], excludes: null).Arguments);
        Assert.Equal(["test", "-N", "parser"], TestInvocationResolver.CommandFor(plain, cores: 6, filters: ["parser"], excludes: null).Arguments);

        // dotnet run with another command reads its own options as its own: each unit after a filterArg of its own.
        Assert.Equal(
            ["run", "--filter", "parser", "--filter", "lexer"],
            TestInvocationResolver.CommandFor(dotnet with { Args = ["run"] }, cores: 6, filters: ["parser", "lexer"], excludes: null).Arguments);
    }

    /// <summary>
    /// Several filter units reach package:test as one value joined by '|' however its command starts it - flutter test,
    /// which hands it its --name, dart run test, and either by fvm - for it runs only a test every --name matches; one
    /// unit reaches it as itself, and an empty filterJoin is refused them apart, naming the runner the command starts.
    /// </summary>
    [Theory]
    [InlineData("flutter|test", "--name", "flutter test")]
    [InlineData("dart|run|test", "--name", "dart test")]
    [InlineData("dart|run|test:test", "-n", "dart test")]
    [InlineData("fvm|flutter|test", "--name", "flutter test")]
    [InlineData("fvm|--verbose|dart|test", "-n", "dart test")]
    public void SeveralFilterUnits_ReachPackageTestJoined_HoweverItsCommandStartsIt(string command, string filterArg, string runner)
    {
        var words = command.Split('|');
        var invocation = Invocation(args: words[1..], filterArg: filterArg, runner: words[0]);
        string[] joined = [.. words[1..], filterArg, "parser|lexer"];
        string[] one = [.. words[1..], filterArg, "parser"];

        Assert.Empty(TestInvocationResolver.Misread(invocation));
        Assert.Equal(joined, TestInvocationResolver.CommandFor(invocation, cores: 6, filters: ["parser", "lexer"], excludes: null).Arguments);
        Assert.Equal(one, TestInvocationResolver.CommandFor(invocation, cores: 6, filters: ["parser"], excludes: null).Arguments);
        Assert.Equal(
            $"2 filter units would reach {runner} apart, the test settings' filterJoin being empty: each after {filterArg}, of which it runs only a test whose name matches every one - never the tests any of them names. Leave filterJoin out of the test settings, so they reach it as one regular expression, joined by '|'.",
            Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(invocation with { FilterJoin = string.Empty }, cores: 6, filters: ["parser", "lexer"], excludes: null)).Message);
    }

    /// <summary>
    /// Several filter units reach jest, vitest, Playwright and PHPUnit as one value joined by '|', the alternatives of the
    /// expression each reads, for none runs the tests any unit names given its filter option apart: jest reads every -t
    /// as one expression joined by ',', vitest refuses a second -t, and Playwright and PHPUnit keep only the last. One
    /// unit reaches each as itself; each is refused them apart where its filterJoin is empty, and a filter beside the same
    /// option its args give, each naming what it makes of the option given twice.
    /// </summary>
    [Theory]
    [InlineData("npx|jest", "-t", "jest", "reads every value as one regular expression, the values joined by ','", "one regular expression")]
    [InlineData("npx|vitest|run", "--testNamePattern", "vitest", "refuses more than one, running no test", "one regular expression")]
    [InlineData("npx|playwright|test", "--grep", "Playwright", "keeps only the last", "one regular expression")]
    [InlineData("vendor/bin/phpunit", "--filter", "PHPUnit", "keeps only the last", "one expression")]
    public void SeveralFilterUnits_ReachJestVitestPlaywrightAndPhpUnitJoined_AndAreRefusedApart(string command, string filterArg, string runner, string twice, string reads)
    {
        var words = command.Split('|');
        var invocation = Invocation(args: words[1..], filterArg: filterArg, runner: words[0]);
        string[] joined = [.. words[1..], filterArg, "Parser|Lexer"];
        string[] one = [.. words[1..], filterArg, "Parser"];

        Assert.Empty(TestInvocationResolver.Misread(invocation));
        Assert.Equal(joined, TestInvocationResolver.CommandFor(invocation, cores: 6, filters: ["Parser", "Lexer"], excludes: null).Arguments);
        Assert.Equal(one, TestInvocationResolver.CommandFor(invocation, cores: 6, filters: ["Parser"], excludes: null).Arguments);
        Assert.Equal(
            $"2 filter units would reach {runner} apart, the test settings' filterJoin being empty: each after {filterArg}, of which it {twice} - never the tests any of them names. Leave filterJoin out of the test settings, so they reach it as {reads}, joined by '|'.",
            Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(invocation with { FilterJoin = string.Empty }, cores: 6, filters: ["Parser", "Lexer"], excludes: null)).Message);
        Assert.Equal(
            $"A filter was given, and the test settings' args give {filterArg} already, of which {runner} {twice}: the filter would not choose the tests it names among theirs. Give it in the args, or take theirs out.",
            Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(invocation with { Args = [.. words[1..], filterArg, "Frame"] }, cores: 6, filters: ["Parser"], excludes: null)).Message);
    }

    /// <summary>
    /// A unit that would change what Playwright or PHPUnit reads the joined value as is refused beside others, whichever
    /// place it stands in, to go in a run of its own, where it reaches the runner as itself: Playwright reads a value that
    /// begins and ends with '/' as the expression between, and PHPUnit reads a value as an expression only where it begins
    /// with a letter or a digit and holds no '/', '@' or '#' - past those it reads its own expression, or a data set's name
    /// or number.
    /// </summary>
    [Theory]
    [InlineData("npx|playwright|test", "--grep", "/checkout/i", "Playwright as one regular expression, in which a value that begins and ends with a '/' is the expression between the two, and '/checkout/i' begins with one")]
    [InlineData("vendor/bin/phpunit", "--filter", "testAdds#2", "PHPUnit as one expression, which it reads as an expression only where it begins with a letter or a digit and holds no '/', '@' or '#', and 'testAdds#2' does not")]
    [InlineData("vendor/bin/phpunit", "--filter", "testJson@none", "PHPUnit as one expression, which it reads as an expression only where it begins with a letter or a digit and holds no '/', '@' or '#', and 'testJson@none' does not")]
    [InlineData("vendor/bin/phpunit", "--filter", "/Adds$/", "PHPUnit as one expression, which it reads as an expression only where it begins with a letter or a digit and holds no '/', '@' or '#', and '/Adds$/' does not")]
    public void AUnitThatWouldChangeWhatTheJoinedValueIsReadAs_IsRefusedBesideOthers_AndRunsAlone(string command, string filterArg, string unit, string reaches)
    {
        var words = command.Split('|');
        var invocation = Invocation(args: words[1..], filterArg: filterArg, runner: words[0]);
        string[] alone = [.. words[1..], filterArg, unit];
        string[][] beside = [["Parser", unit], [unit, "Parser", "Lexer"]];

        foreach (var filters in beside)
        {
            var refused = Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(invocation, cores: 6, filters: filters, excludes: null));

            Assert.Equal(
                (HarnessExit.UsageError, $"{filters.Length} filter units would reach {reaches}: never the tests any of them names. Give that unit in a run of its own."),
                (refused.ExitCode, refused.Message));
        }

        Assert.Equal(alone, TestInvocationResolver.CommandFor(invocation, cores: 6, filters: [unit], excludes: null).Arguments);
    }

    /// <summary>
    /// A runner a script of its project starts - jest, by npm test - is known only where the tree that holds the script
    /// is, as a run's own command is: there several filter units reach it joined by '|', and a join but its own is
    /// refused, which the file's reader, seeing no tree, lets pass, and so is a filter beside the same option the script
    /// gives it; where no tree is given, the runner is one the harness does not know, and each unit is given after a
    /// filterArg of its own.
    /// </summary>
    [Fact]
    public void SeveralFilterUnits_ReachARunnerAScriptStartsJoined_WhereTheTreeIsKnown()
    {
        using var temp = new TempDirectory();

        temp.WriteFile("package.json", """{ "scripts": { "test": "jest --ci", "named": "jest -t Frame" } }""");

        var invocation = Invocation(args: ["test", "--"], filterArg: "-t", runner: "npm");
        var paths = new LegPaths(temp.Path, temp.Combine("build"));

        Assert.Empty(TestInvocationResolver.Misread(invocation with { FilterJoin = "," }));
        Assert.Equal(
            ["test", "--", "-t", "Parser|Lexer"],
            TestInvocationResolver.CommandFor(invocation, cores: 6, filters: ["Parser", "Lexer"], excludes: null, paths, fileSystem: FileSystem()).Arguments);
        Assert.Equal(
            ["test", "--", "-t", "Parser", "-t", "Lexer"],
            TestInvocationResolver.CommandFor(invocation, cores: 6, filters: ["Parser", "Lexer"], excludes: null).Arguments);
        Assert.Equal(
            "2 filter units would reach jest so: filterJoin ',' joins nothing to jest, which reads what it joins as one regular expression holding ',', so joined filter units would not choose the tests any of them names; leave filterJoin out, and they reach it joined by '|'.",
            Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(invocation with { FilterJoin = "," }, cores: 6, filters: ["Parser", "Lexer"], excludes: null, paths, fileSystem: FileSystem())).Message);
        Assert.Equal(
            "A filter was given, and the script of its project that starts jest gives -t already, of which jest reads every value as one regular expression, the values joined by ',': the filter would not choose the tests it names among theirs. Give it in the script, or take the script's out.",
            Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(invocation with { Args = ["run", "named", "--"] }, cores: 6, filters: ["Parser"], excludes: null, paths, fileSystem: FileSystem())).Message);
    }

    /// <summary>
    /// A filter beside the same option the args of dotnet test or dart test give is refused as ctest's beside -R is, in
    /// either spelling and form, naming what the runner makes of the option given twice: the filter would not choose the
    /// tests it names among theirs.
    /// </summary>
    [Theory]
    [InlineData("dotnet", new[] { "test", "--filter", "Category=fast" }, "--filter", "A filter was given, and the test settings' args give --filter already, of which dotnet test takes one alone, refusing a command line that gives it twice: the filter would not choose the tests it names among theirs. Give it in the args, or take theirs out.")]
    [InlineData("dart", new[] { "test", "--name=frame" }, "-n", "A filter was given, and the test settings' args give -n already, of which dart test runs only a test whose name matches every one: the filter would not choose the tests it names among theirs. Give it in the args, or take theirs out.")]
    public void AFilterBesideTheSameOptionTheArgsGive_IsRefusedForDotnetTestAndDartTest(string runner, string[] args, string filterArg, string expected)
    {
        var refused = Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(
            Invocation(args: args, filterArg: filterArg, runner: runner, filterJoin: "|"), cores: 6, filters: ["parser"], excludes: null));

        Assert.Equal((HarnessExit.UsageError, expected), (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A filter of several units chooses the tests any of them names, so ctest is refused it as choosing none only where
    /// every unit is left out, each by the exclusion that leaves it out; one unit left out beside one that is not runs.
    /// </summary>
    [Fact]
    public void AFilterOfSeveralUnits_ChoosesNone_OnlyWhereEveryUnitIsLeftOut()
    {
        var invocation = Invocation(filterArg: "-R", filterJoin: "|", excludeArg: "-E", excludeJoin: "|");

        Assert.Equal(
            ["-R", "parser|lexer", "-E", "parser"],
            TestInvocationResolver.CommandFor(invocation, cores: 6, filters: ["parser", "lexer"], excludes: ["parser"]).Arguments);

        var refusal = Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(invocation, cores: 6, filters: ["parser", "lexer"], excludes: ["lexer", "parser"]));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Equal(
            "The filter 'parser|lexer', given with -R, chooses only tests whose name matches one of its units, and the exclusion 'parser', given with -E, "
            + "leaves out every test 'parser' chooses, and the exclusion 'lexer', given with -E, leaves out every test 'lexer' chooses, so ctest would "
            + "choose no test - and say so only once the leg had been built for it. Take one of them out.",
            refusal.Message);
    }

    /// <summary>An operating system's own excludeJoin replaces the shared one, as every other field does.</summary>
    [Fact]
    public void AnOperatingSystemsExcludeJoin_ReplacesTheSharedOne()
    {
        var settings = new TestConfig
        {
            All = new TestInvocation { Runner = "ctest", SuccessPattern = "tests passed", ExcludeArg = "-LE", ExcludeJoin = "|" },
            Linux = new TestInvocation { ExcludeJoin = "," },
        };

        Assert.Equal(",", TestInvocationResolver.Resolve(settings, PlatformNames.Linux).ExcludeJoin);
        Assert.Equal("|", TestInvocationResolver.Resolve(settings, PlatformNames.Windows).ExcludeJoin);
    }

    [Fact]
    public void AnExclusionWithNoExcludeArg_IsRefused()
    {
        var refusal = Assert.Throws<HarnessException>(
            () => TestInvocationResolver.CommandFor(Invocation(), cores: 6, filters: null, excludes: ["slow"]));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("excludeArg", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each label the tests to run must carry is passed through labelArg, beside a filter and an
    /// exclusion: a group ctest labels can be chosen, and not only left out. Measured on a consumer's
    /// tree, 31 guard tests could be selected only by a name pattern that happened to match them.
    /// </summary>
    [Fact]
    public void ALabel_IsPassedThroughLabelArg_BesideAFilterAndAnExclusion()
    {
        var command = TestInvocationResolver.CommandFor(
            Invocation(filterArg: "-R", excludeArg: "-LE", labelArg: "-L"),
            cores: 6,
            filters: ["parser"],
            excludes: ["slow"],
            labels: ["git-state", "fast"]);

        Assert.Equal(["-R", "parser", "-LE", "slow", "-L", "git-state", "-L", "fast"], command.Arguments);
    }

    [Fact]
    public void ALabelWithNoLabelArg_IsRefused()
    {
        var refusal = Assert.Throws<HarnessException>(
            () => TestInvocationResolver.CommandFor(Invocation(), cores: 6, filters: null, excludes: null, labels: ["git-state"]));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("labelArg", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A host running one of a test run's legs is given every option that decides which tests run -
    /// each unit of the filter, each exclusion and each label, one word with its option, so one that begins with '-' is
    /// that unit there and never an option - so it runs the suite this machine was asked for; an empty one among them, as
    /// the option and an empty word, for the host to refuse as this machine does rather than run every test.
    /// </summary>
    [Fact]
    public void AHostRunningALeg_IsGivenTheFilterTheExclusionsAndTheLabels()
    {
        Assert.Equal(
            ["--filter=auth", "--filter=billing", "--exclude=slow", "--label=git-state", "--label=fast", "--no-build"],
            TestService.RemoteArguments(["auth", "billing"], ["slow"], ["git-state", "fast"], skipBuild: true, time: false));
        Assert.Equal(
            ["--filter=--force-lock", "--exclude=@options.rsp", "--label=-x"],
            TestService.RemoteArguments(["--force-lock"], ["@options.rsp"], ["-x"], skipBuild: false, time: false));
        Assert.Equal(
            ["--filter", "", "--exclude", "", "--label", ""],
            TestService.RemoteArguments([""], [""], [""], skipBuild: false, time: false));
        Assert.Empty(TestService.RemoteArguments([], [], [], skipBuild: false, time: false));
    }

    /// <summary>An operating system's own labelArg replaces the shared one, as every other field does.</summary>
    [Fact]
    public void AnOperatingSystemsLabelArg_ReplacesTheSharedOne()
    {
        var settings = new TestConfig
        {
            All = new TestInvocation { Runner = "ctest", SuccessPattern = "tests passed", LabelArg = "-L" },
            Linux = new TestInvocation { LabelArg = "--label-regex" },
        };

        Assert.Equal("--label-regex", TestInvocationResolver.Resolve(settings, PlatformNames.Linux).LabelArg);
        Assert.Equal("-L", TestInvocationResolver.Resolve(settings, PlatformNames.Windows).LabelArg);
    }

    /// <summary>
    /// An operating system's own remoteExcludes replace the shared ones, as every other field does, and an
    /// invocation declaring none has none.
    /// </summary>
    [Fact]
    public void AnOperatingSystemsRemoteExcludes_ReplaceTheSharedOnes()
    {
        var settings = new TestConfig
        {
            All = new TestInvocation { Runner = "ctest", SuccessPattern = "tests passed", RemoteExcludes = ["git-state"] },
            Linux = new TestInvocation { RemoteExcludes = ["git-state", "gpu"], OwnIsolation = ["contains"] },
        };

        Assert.Equal(["git-state", "gpu"], TestInvocationResolver.Resolve(settings, PlatformNames.Linux).RemoteExcludes);
        Assert.Equal(["contains"], TestInvocationResolver.Resolve(settings, PlatformNames.Linux).OwnIsolation);
        Assert.Empty(TestInvocationResolver.Resolve(settings, PlatformNames.Windows).OwnIsolation!);
        Assert.Equal(["git-state"], TestInvocationResolver.Resolve(settings, PlatformNames.Windows).RemoteExcludes);
        Assert.Empty(TestInvocationResolver.Resolve(
            new TestConfig { All = new TestInvocation { Runner = "ctest", SuccessPattern = "tests passed" } },
            PlatformNames.Linux).RemoteExcludes!);
    }

    /// <summary>
    /// A project that builds out of source keeps its tests in a directory this tool chooses:
    /// build/&lt;processor&gt;-&lt;toolchain&gt;-&lt;config&gt;, which differs per leg and so cannot be written
    /// down. Measured on a consumer's tree: ctest started at the tree root reported "No tests were
    /// found!!!" and exited 8 in under a fifth of a second, in a tree holding 2204 tests.
    /// </summary>
    [Fact]
    public void AnArgumentNamingTheBuildDirectory_IsHandedTheOneThisLegBuildsIn()
    {
        var command = TestInvocationResolver.CommandFor(
            Invocation(args: ["--test-dir", "{buildDir}", "--no-tests=error"]),
            cores: 6,
            filters: null,
            excludes: null,
            new LegPaths("/tree", "/tree/build/x86_64-gcc-debug"));

        Assert.Equal(["--test-dir", "/tree/build/x86_64-gcc-debug", "--no-tests=error"], command.Arguments);
    }

    /// <summary>
    /// The other half of the same need: a runner with no such argument, which only ever looks at
    /// the directory it was started in.
    /// </summary>
    [Fact]
    public void AnInvocationNamingAWorkingDirectory_StartsThere_AndOneNamingNoneKeepsTheTreeRoot()
    {
        var paths = new LegPaths("/tree", "/tree/build/x86_64-gcc-debug");

        var declared = TestInvocationResolver.CommandFor(
            Invocation(workingDirectory: "{buildDir}"), cores: 6, filters: null, excludes: null, paths);

        Assert.Equal("/tree/build/x86_64-gcc-debug", declared.WorkingDirectory);

        // Null rather than the tree root, so the caller keeps the one it already had: a test phase
        // written before this key existed ran at the tree root and still does.
        var silent = TestInvocationResolver.CommandFor(
            Invocation(), cores: 6, filters: null, excludes: null, paths);

        Assert.Null(silent.WorkingDirectory);
    }

    /// <summary>
    /// A relative working directory means what every other path in the configuration means, which
    /// is somewhere under the tree.
    /// </summary>
    [Fact]
    public void ARelativeWorkingDirectory_IsUnderTheTree()
    {
        var command = TestInvocationResolver.CommandFor(
            Invocation(workingDirectory: "tests/integration"),
            cores: 6,
            filters: null,
            excludes: null,
            new LegPaths(Path.Combine("/tree"), "/tree/build/x86_64-gcc-debug"));

        Assert.Equal(Path.Combine("/tree", "tests/integration"), command.WorkingDirectory);
    }

    /// <summary>
    /// A test invocation names one of the leg's compilers as it names its build directory: its args, its coresArgs and
    /// its working directory are filled in with what the leg's build identified - and ahead of that build each stands
    /// as written, so the command made to be checked then is refused over nothing the build has yet to say.
    /// </summary>
    [Fact]
    public void AnInvocationNamingTheLegsCompiler_IsFilledInWithIt_AndStandsAsWrittenAheadOfTheBuild()
    {
        var invocation = Invocation(args: ["--cxx={compiler_CXX}"], coresArgs: ["-j", "{cores}", "--cc", "{compiler_C}"], workingDirectory: "{compiler_CXX}.d");
        var built = new LegPaths("/tree", "/tree/build/v")
        {
            Compilers = LegCompilers.Of(new Dictionary<string, LegCompiler>
            {
                ["C"] = LegCompiler.Of("/opt/gcc/bin/gcc"),
                ["CXX"] = LegCompiler.Of("/opt/gcc/bin/g++"),
            }),
        };

        var filled = TestInvocationResolver.CommandFor(invocation, cores: 6, filters: null, excludes: null, built);

        Assert.Equal(["--cxx=/opt/gcc/bin/g++", "-j", "6", "--cc", "/opt/gcc/bin/gcc"], filled.Arguments);
        Assert.Equal("/opt/gcc/bin/g++.d", filled.WorkingDirectory);

        var ahead = TestInvocationResolver.CommandFor(invocation, cores: 6, filters: null, excludes: null, built with { Compilers = LegCompilers.AheadOfTheBuild });

        Assert.Equal(["--cxx={compiler_CXX}", "-j", "6", "--cc", "{compiler_C}"], ahead.Arguments);
        Assert.Equal(Path.Combine("/tree", "{compiler_CXX}.d"), ahead.WorkingDirectory);

        var refused = Assert.Throws<HarnessException>(() => TestInvocationResolver.CommandFor(
            Invocation(workingDirectory: "{compiler_CXX}"),
            cores: 6,
            filters: null,
            excludes: null,
            built with { Compilers = LegCompilers.None("project 'app' is built by dotnet, which identifies no compiler") }));

        Assert.Equal("test.workingDirectory names '{compiler_CXX}', and project 'app' is built by dotnet, which identifies no compiler.", refused.Message);
    }

    /// <summary>
    /// Expanded after the filter and the exclusions are spliced in, so every argument the runner
    /// sees has been through one rule. Expanded before them, an argument that arrived from --filter
    /// could name a directory an argument from the configuration could not.
    /// </summary>
    [Fact]
    public void EveryArgumentGoesThroughOneRule_WhereverItCameFrom()
    {
        var command = TestInvocationResolver.CommandFor(
            Invocation(args: ["{buildDir}"], filterArg: "-R", coresArgs: ["-j", "{cores}"]),
            cores: 6,
            filters: ["{treeDir}"],
            excludes: null,
            new LegPaths("/tree", "/tree/build/x86_64-gcc-debug"));

        // The core count is still the core count: two vocabularies, neither eating the other.
        Assert.Equal(["/tree/build/x86_64-gcc-debug", "-R", "/tree", "-j", "6"], command.Arguments);
    }

    /// <summary>
    /// With no leg in hand nothing is expanded, so a caller that only wants to see the command line
    /// gets it as written rather than a half-resolved one.
    /// </summary>
    [Fact]
    public void WithNoLegInHand_APlaceholderIsLeftAsWritten()
    {
        var command = TestInvocationResolver.CommandFor(
            Invocation(args: ["--test-dir", "{buildDir}"]), cores: 6, filters: null, excludes: null);

        Assert.Equal(["--test-dir", "{buildDir}"], command.Arguments);
    }

    private static ResolvedTestInvocation Invocation(
        IReadOnlyList<string>? args = null,
        string? filterArg = null,
        string? excludeArg = null,
        IReadOnlyList<string>? coresArgs = null,
        IReadOnlyList<string>? coresEnv = null,
        EnvironmentVariables? env = null,
        string? workingDirectory = null,
        string? labelArg = null,
        string? excludeJoin = null,
        string runner = "ctest",
        string? filterJoin = null)
        => new(
            runner,
            args ?? [],
            FilterArg: filterArg,
            ExcludeArg: excludeArg,
            ExcludeJoin: excludeJoin,
            LabelArg: labelArg,
            Cores: null,
            coresArgs ?? [],
            coresEnv ?? [],
            env ?? new EnvironmentVariables(),
            "tests passed",
            CountPattern: null,
            workingDirectory,
            FilterJoin: filterJoin);

    /// <summary>A filter of one unit, as a case gives it, or none.</summary>
    private static IReadOnlyList<string>? Units(string? filter) => filter is null ? null : [filter];
}
