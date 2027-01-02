using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Legs;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// <c>--keep-going</c>: how each build tool a leg's build runs goes on past a unit that fails to build, what its build is
/// given for it, where the option is refused before anything runs, and what a failed build's line says of its units.
/// </summary>
public sealed class KeepGoingTests
{
    /// <summary>
    /// Each generator's build tool goes on its own way, never one guessed: ninja's are given -k 0 and make's -k, the
    /// arguments CMake hands on after '--'; MSBuild, which the Visual Studio generators run, goes on by itself and is given
    /// nothing; nmake, whose /K does not reach the makes CMake starts for each target, and every generator no way is known
    /// for, have none.
    /// </summary>
    [Theory]
    [InlineData("Ninja", KeepGoingHow.WhenTold, new[] { "-k", "0" })]
    [InlineData("Ninja Multi-Config", KeepGoingHow.WhenTold, new[] { "-k", "0" })]
    [InlineData("Unix Makefiles", KeepGoingHow.WhenTold, new[] { "-k" })]
    [InlineData("MinGW Makefiles", KeepGoingHow.WhenTold, new[] { "-k" })]
    [InlineData("MSYS Makefiles", KeepGoingHow.WhenTold, new[] { "-k" })]
    [InlineData("Visual Studio 17 2022", KeepGoingHow.ByItself, new string[0])]
    [InlineData("Visual Studio 18 2026", KeepGoingHow.ByItself, new string[0])]
    [InlineData("NMake Makefiles", KeepGoingHow.Never, new string[0])]
    [InlineData("NMake Makefiles JOM", KeepGoingHow.Never, new string[0])]
    [InlineData("Xcode", KeepGoingHow.Never, new string[0])]
    [InlineData("Watcom WMake", KeepGoingHow.Never, new string[0])]
    public void EachGeneratorsBuildTool_GoesOnItsOwnWay(string generator, KeepGoingHow how, string[] arguments)
    {
        var way = new CMakeAdapter().KeepGoingFor(Config(("tc", generator)), "tc");

        Assert.Equal(how, way.How);
        Assert.Equal(arguments, way.Arguments);
    }

    /// <summary>
    /// A generator no way is known for says which, and a toolchain naming none says that CMake, not the configuration,
    /// would pick its build tool as it configures - so neither is guessed at, and the refusal names what to change.
    /// </summary>
    [Fact]
    public void AGeneratorWithNoKnownWay_AndAToolchainNamingNone_SayWhy()
    {
        var config = Config(("xcode", "Xcode"), ("bare", null));

        Assert.Equal(
            "toolchain 'xcode' builds with generator 'Xcode', and no way is known to have its build tool go on past a failing unit",
            new CMakeAdapter().KeepGoingFor(config, "xcode").Said);
        Assert.Equal(
            "toolchain 'bare' names no generator, so the build tool CMake picks for it - its default for the system, CMAKE_GENERATOR, "
            + "or the one an earlier configure cached - and how that tool goes on past a failing unit are not known before it builds; "
            + "name one with toolchains.bare.generator",
            new CMakeAdapter().KeepGoingFor(config, "bare").Said);
        Assert.Equal(KeepGoingHow.Never, new CMakeAdapter().KeepGoingFor(config, "bare").How);
    }

    /// <summary>
    /// A leg's build is of its own configuration with a generator that holds several: the build is told it, for none of them reads the build type
    /// the configure is given. One of a single configuration, and a leg that names no build type, is told nothing more; a toolchain that names no generator is told by the build, for CMake may choose Visual Studio's.
    /// </summary>
    [Theory]
    [InlineData("Visual Studio 18 2026", "Release", true)]
    [InlineData("Xcode", "Release", true)]
    [InlineData("Ninja Multi-Config", "Release", true)]
    [InlineData("Ninja", "Release", false)]
    [InlineData(null, "Release", true)]
    [InlineData("Visual Studio 18 2026", null, false)]
    [InlineData("Ninja Multi-Config", null, false)]
    public void TheBuildPhase_BuildsTheLegsConfiguration_WhereAGeneratorHoldsSeveral(string? generator, string? type, bool told)
    {
        using var temp = new TempDirectory();
        var buildDirectory = temp.Combine("build");
        var config = Config(("tc", generator));
        var request = Request(temp, keepGoing: false);
        config.BuildConfigs[request.Variant.Config] = new BuildConfiguration { CmakeBuildType = type };

        var phases = new CMakeAdapter().Phases(config, request, buildDirectory, new VariantOverlay(), new Dictionary<string, string?>()).ToList();

        Assert.Equal(["--build", buildDirectory, "--parallel", "1", .. told ? ["--config", type!] : Array.Empty<string>(), "--target", "app"], phases[1].Arguments);
        Assert.Equal(
            type is null ? [] : new[] { $"-DCMAKE_BUILD_TYPE={type}" },
            phases[0].Arguments.Where(word => word.StartsWith("-D", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The build phase gives its tool its way after everything cmake --build reads itself, behind the '--' that hands the
    /// rest to that tool, and only where the build was asked to keep going; a tool that goes on by itself is given nothing.
    /// </summary>
    [Theory]
    [InlineData("Ninja", true, new[] { "--", "-k", "0" })]
    [InlineData("Ninja", false, new string[0])]
    [InlineData("MinGW Makefiles", true, new[] { "--", "-k" })]
    [InlineData("Unix Makefiles", false, new string[0])]
    [InlineData("Visual Studio 17 2022", true, new string[0])]
    public void TheBuildPhase_GivesItsToolItsWay_OnlyWhenAskedToKeepGoing(string generator, bool keepGoing, string[] after)
    {
        using var temp = new TempDirectory();
        var buildDirectory = temp.Combine("build");

        var phases = new CMakeAdapter()
            .Phases(Config(("tc", generator)), Request(temp, keepGoing), buildDirectory, new VariantOverlay(), new Dictionary<string, string?>())
            .ToList();

        Assert.Equal([CMakeAdapter.ConfigurePhase, CMakeAdapter.BuildPhase], phases.Select(phase => phase.Phase));
        Assert.Equal(["--build", buildDirectory, "--parallel", "1", "--target", "app", .. after], phases[1].Arguments);
        Assert.DoesNotContain("--", phases[0].Arguments);
    }

    /// <summary>
    /// dotnet and dart go on by themselves - MSBuild builds every project that does not need one that failed, and dart's
    /// compiler reports every error of a program in one run - so their builds are given nothing, kept going or not.
    /// </summary>
    [Theory]
    [InlineData("dotnet")]
    [InlineData("dart")]
    public void DotnetAndDart_GoOnByThemselves_AndAreGivenNothing(string type)
    {
        using var temp = new TempDirectory();
        var adapter = BuildAdapters.For(type);
        var config = Config(("tc", null));

        Assert.Equal(KeepGoingHow.ByItself, adapter.KeepGoingFor(config, "tc").How);
        Assert.Equal(
            adapter.Phases(config, Request(temp, keepGoing: false, type), temp.Combine("build"), new VariantOverlay(), new Dictionary<string, string?>()).Select(phase => phase.Arguments.ToList()),
            adapter.Phases(config, Request(temp, keepGoing: true, type), temp.Combine("build"), new VariantOverlay(), new Dictionary<string, string?>()).Select(phase => phase.Arguments.ToList()));
    }

    /// <summary>
    /// Help lists every way each adapter goes by, and every way it answers for a generator is one of them: a way help does
    /// not list would be a behaviour nobody was told of.
    /// </summary>
    [Theory]
    [InlineData("Ninja")]
    [InlineData("Unix Makefiles")]
    [InlineData("Visual Studio 17 2022")]
    [InlineData("NMake Makefiles")]
    public void EveryWayAGeneratorIsAnswered_IsOneHelpLists(string generator)
    {
        var adapter = new CMakeAdapter();

        Assert.Contains(adapter.KeepGoingFor(Config(("tc", generator)), "tc"), adapter.KeepGoingWays);
    }

    /// <summary>
    /// A run asked to keep going that builds none of the legs it selects is refused before anything runs: the option would
    /// change nothing, while the command line says it did.
    /// </summary>
    [Fact]
    public void ARunAskedToKeepGoing_ThatBuildsNoLeg_IsRefused()
    {
        var config = Config(("tc", "Ninja"));

        var refused = Assert.Throws<HarnessException>(() => KeepGoing.Require(config, Legs(config, "tc"), LegWorkload.Copy));

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            "--keep-going goes on past the units a leg's build fails, and this run builds none of the legs it selects. Leave --keep-going out.",
            refused.Message);
    }

    /// <summary>
    /// A run asked to keep going is refused before anything runs where a leg it builds is built by a tool with no known
    /// way to go on, naming every such leg and why at once; a leg whose tool goes on, told or by itself, is not named.
    /// </summary>
    [Fact]
    public void ARunAskedToKeepGoing_IsRefusedForEveryLegWhoseToolHasNoWay_NamingEach()
    {
        var config = Config(("ninja", "Ninja"), ("xcode", "Xcode"), ("bare", null), ("vs", "Visual Studio 17 2022"));

        var refused = Assert.Throws<HarnessException>(() => KeepGoing.Require(config, Legs(config, "ninja", "xcode", "bare", "vs"), LegWorkload.BuildOnly));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            string.Join(
                Environment.NewLine,
                "--keep-going cannot be honoured for 2 legs this run builds, so nothing was run:",
                "  - Leg 'xcode': toolchain 'xcode' builds with generator 'Xcode', and no way is known to have its build tool go on past a failing unit.",
                "  - Leg 'bare': toolchain 'bare' names no generator, so the build tool CMake picks for it - its default for the system, CMAKE_GENERATOR, "
                + "or the one an earlier configure cached - and how that tool goes on past a failing unit are not known before it builds; "
                + "name one with toolchains.bare.generator.",
                "Leave --keep-going out, or leave those legs out of the run with --legs."),
            refused.Message);

        // The legs whose tools go on are the run's to build.
        KeepGoing.Require(config, Legs(config, "ninja", "vs"), LegWorkload.BuildOnly);
    }

    /// <summary>
    /// A failed build's line says how many units failed, and where its tool stops at its first failures, how far it got
    /// and that --keep-going builds past them - so a unit it never reached never reads as one that built; told to keep going,
    /// what it did not run; and where which units failed was not read, why, never that none did.
    /// </summary>
    [Theory]
    [InlineData(1, false, true, 1, 3, null, "1 unit(s) failed to build; ninja stops at its first failures, and ran 1 of the 3 steps it had to run: the 2 it never reached were not built, and say nothing of the code - --keep-going builds past failing units")]
    [InlineData(1, false, true, 2, 3, null, "1 unit(s) failed to build; ninja stops at its first failures, and ran 2 of the 3 steps it had to run: the one it never reached was not built, and says nothing of the code - --keep-going builds past failing units")]
    [InlineData(1, false, true, 3, 3, null, "1 unit(s) failed to build; ninja ran all 3 steps it had to run")]
    [InlineData(1, false, true, null, null, null, "1 unit(s) failed to build; ninja stops at its first failures, so a unit it never reached was not built, and says nothing of the code - --keep-going builds past failing units")]
    [InlineData(2, true, true, 2, 3, null, "2 unit(s) failed to build; ninja went on past them and ran 2 of the 3 steps it had to run: the one it did not run needs one that failed")]
    [InlineData(2, true, true, 2, 5, null, "2 unit(s) failed to build; ninja went on past them and ran 2 of the 5 steps it had to run: the 3 it did not run need one that failed")]
    [InlineData(2, true, true, 4, 4, null, "2 unit(s) failed to build; ninja went on past them and ran all 4 steps it had to run")]
    [InlineData(2, true, true, null, null, null, "2 unit(s) failed to build; ninja went on past them")]
    [InlineData(2, false, false, null, null, null, "2 unit(s) failed to build")]
    [InlineData(0, false, true, 4, 9, null, "which units failed to build was not read: ninja named no unit that failed in any line read for them - its log says what failed")]
    [InlineData(0, true, true, null, null, null, "which units failed to build was not read: ninja named no unit that failed in any line read for them - its log says what failed")]
    [InlineData(0, false, true, null, null, "its log is gone", "which units failed to build was not read: its log is gone")]
    public void AFailedBuildsLine_SaysItsUnits_AndHowFarItsToolGot(int units, bool keptGoing, bool stopsAtFirst, int? run, int? planned, string? unread, string said)
    {
        var failed = new FailedUnits("ninja", [.. Enumerable.Range(0, units).Select(unit => new FailedUnit($"src/{unit}.c", $"CMakeFiles/app.dir/src/{unit}.c.o"))], unread, keptGoing, stopsAtFirst, run, planned);

        Assert.Equal(said, failed.Describe());
    }

    /// <summary>
    /// The document of a failed build's units - the ledger's --json, a workflow step's red entry - counts them only where
    /// which failed was read: where none was named in a line read for them, the count is left out and why is said, as the
    /// line says it, never a count of none.
    /// </summary>
    [Fact]
    public void AFailedBuildsDocument_CountsItsUnitsOnlyWhereTheyWereRead()
    {
        var read = new FailedUnits("make", [new FailedUnit(null, "CMakeFiles/app.dir/a.c.o")], null, KeptGoing: true, StopsAtFirst: true).Document(path => path);
        var none = new FailedUnits("make", [], null, KeptGoing: true, StopsAtFirst: true).Document(path => path);

        Assert.Equal((1, (string?)null, "1 unit(s) failed to build; make went on past them"), (read.Count, read.Unread, read.Said));
        Assert.Equal((null, "make named no unit that failed in any line read for them - its log says what failed"), (none.Count, none.Unread));
        Assert.Equal($"which units failed to build was not read: {none.Unread}", none.Said);
    }

    /// <summary>
    /// Failing lines that could not be told the build's own or a nested build's are said on the line as each perhaps a unit
    /// of its own, and counted in its document - so the line never reads as clean for them; where no unit of its own was
    /// read beside them, which units failed is said not read.
    /// </summary>
    [Fact]
    public void FailingLinesNotToldItsOwn_AreSaid_NeverReadAsClean()
    {
        var beside = new FailedUnits("ninja", [new FailedUnit("src/a.c", "CMakeFiles/app.dir/a.c.o")], null, KeptGoing: true, StopsAtFirst: true, Unattributed: 2);
        var alone = new FailedUnits("ninja", [], null, KeptGoing: true, StopsAtFirst: true, Unattributed: 1);

        Assert.Equal(
            "1 unit(s) failed to build; ninja went on past them; and 2 failing line(s) could not be told its own or a nested build's, each perhaps a "
            + "unit of its own - its log names each",
            beside.Describe());
        Assert.Equal((1, 2), (beside.Document(path => path).Count, beside.Document(path => path).Unattributed));
        Assert.Equal(
            "which units failed to build was not read: ninja named no unit of its own that failed, and 1 failing line(s) could not be told its own or a "
            + "nested build's - its log names each",
            alone.Describe());
        Assert.Equal(((int?)null, 1), (alone.Document(path => path).Count, alone.Document(path => path).Unattributed));
        Assert.Null(new FailedUnits("ninja", [new FailedUnit(null, "app")], null, KeptGoing: false, StopsAtFirst: true).Document(path => path).Unattributed);
    }

    /// <summary>
    /// Whether a tool went on past failing units is read from what its build phase ran with: told, only where its way's
    /// arguments follow the '--' that hands them to it; by itself, always; and a way none is known for, never.
    /// </summary>
    [Theory]
    [InlineData("Ninja", new[] { "--build", "b", "--target", "app", "--", "-k", "0" }, true)]
    [InlineData("Ninja", new[] { "--build", "b", "--target", "app" }, false)]
    [InlineData("Ninja", new[] { "--build", "b", "--", "-k" }, false)]
    [InlineData("Unix Makefiles", new[] { "--build", "b", "--", "-k" }, true)]
    [InlineData("Unix Makefiles", new[] { "--build", "b", "-k" }, false)]
    [InlineData("Visual Studio 17 2022", new[] { "--build", "b" }, true)]
    [InlineData("NMake Makefiles", new[] { "--build", "b", "--", "/K" }, false)]
    [InlineData("Xcode", new[] { "--build", "b" }, false)]
    public void WhetherAToolWentOn_IsReadFromWhatItsBuildRanWith(string generator, string[] arguments, bool keptGoing)
        => Assert.Equal(keptGoing, CMakeAdapter.KeptGoing(generator, arguments));

    /// <summary>
    /// A failed build's units say its tool went on only where what its build phase ran with gave it its way - never because
    /// the build was asked to: a make asked to keep going and run without -k stopped at its first failure, and says so.
    /// </summary>
    [Theory]
    [InlineData(new[] { "--build", "b", "--", "-k" }, true)]
    [InlineData(new[] { "--build", "b" }, false)]
    public void AFailedBuildsUnits_SayItsToolWentOn_AsWhatItsBuildRanWithSays(string[] arguments, bool keptGoing)
    {
        using var temp = new TempDirectory();
        var phase = new Core.Execution.PhaseResult(
            "a", "build", 1, Core.Execution.PhaseStop.None, 0, null, TimeSpan.Zero, TimeSpan.Zero, false, [], "build.log",
            Core.Execution.PhaseOutput.Of("make[2]: *** [CMakeFiles/app.dir/build.make:76: CMakeFiles/app.dir/a.c.o] Error 1\n"));
        var failed = new FailedBuild(
            phase,
            arguments,
            Request(temp, keepGoing: true),
            temp.Combine("build"),
            new BuildDirectoryRecord(null, null, null, null, MakeProgram: "/usr/bin/make", Generator: "Unix Makefiles"),
            new Core.FileSystem.PhysicalFileSystem(Core.Platform.FilePermissionsFactory.Create()),
            new Core.Platform.HostPlatform().Current);

        var units = new CMakeAdapter().FailedUnitsOf(failed);

        Assert.Equal((keptGoing, 1), (units.KeptGoing, units.Units.Count));
    }

    /// <summary>
    /// A leg's build asked to keep going is refused before it starts where the configuration it builds by - a copy's, which
    /// can differ from the tree's the run was weighed by - gives its tool no known way, naming the leg and why; and one
    /// that gives it one, or a build not asked, goes on.
    /// </summary>
    [Fact]
    public void ALegsBuild_IsRefusedByTheConfigurationItBuildsBy_WhereItGivesItsToolNoWay()
    {
        using var temp = new TempDirectory();
        var adapter = new CMakeAdapter();

        var refused = Assert.Throws<HarnessException>(() => KeepGoing.RequireFor(Config(("tc", null)), Request(temp, keepGoing: true), adapter));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            "--keep-going cannot be honoured for leg 'a' by the configuration it builds by, so its build was not started: toolchain 'tc' names no "
            + "generator, so the build tool CMake picks for it - its default for the system, CMAKE_GENERATOR, or the one an earlier configure cached - "
            + "and how that tool goes on past a failing unit are not known before it builds; name one with toolchains.tc.generator. "
            + "Leave --keep-going out, or leave the leg out of the run with --legs.",
            refused.Message);

        KeepGoing.RequireFor(Config(("tc", "Ninja")), Request(temp, keepGoing: true), adapter);
        KeepGoing.RequireFor(Config(("tc", null)), Request(temp, keepGoing: false), adapter);
    }

    /// <summary>
    /// The adapter never builds a leg asked to keep going without its tool's way: where none is known, its phases throw
    /// rather than run the tool as one that stops at its first failure, for the leg's build was refused before.
    /// </summary>
    [Fact]
    public void TheBuildPhase_IsNeverMadeWithoutItsWay_WhereTheBuildWasAskedForIt()
    {
        using var temp = new TempDirectory();

        Assert.Throws<InvalidOperationException>(() => new CMakeAdapter()
            .Phases(Config(("tc", "Xcode")), Request(temp, keepGoing: true), temp.Combine("build"), new VariantOverlay(), new Dictionary<string, string?>())
            .ToList());
    }

    /// <summary>
    /// A build whose tool's lines are not read for its units - MSBuild's, dotnet's, dart's - says so, naming the tool and
    /// where each unit is named, never that none failed.
    /// </summary>
    [Fact]
    public void ABuildWhoseToolIsNotRead_SaysSo_NamingTheTool()
        => Assert.Equal(
            "which units failed to build was not read: only ninja's and make's output is read for them, and this build ran MSBuild: its log names each unit that failed",
            FailedUnits.NotRead("MSBuild", keptGoing: false, stopsAtFirst: false).Describe());

    /// <summary>
    /// A leg's line says that a build's failed units were not read only where no error of it was read either: beside one, the
    /// errors beneath the line name each place. The document says it either way.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALegsLine_SaysTheUnitsWereNotRead_OnlyWhereNoErrorWas(bool read)
    {
        var entry = new LegEntry
        {
            Leg = "native",
            Verdict = LegVerdict.Failed,
            Detail = "build exited 1",
            FailedUnits = FailedUnits.NotRead("dotnet", keptGoing: false, stopsAtFirst: false),
            Digest = ResultDigest.Of(read ? [new Diagnostic("msbuild", "error", "CS0103", "no such name", "src/A.cs", 1)] : [], [], ["what failed"]),
        };
        var report = LedgerReport.From([entry], durationWarningFactor: 0);

        Assert.Equal(!read, report.Render().Any(row => row.Contains("which units failed to build", StringComparison.Ordinal)));
        Assert.Contains("which units failed to build", report.ToJson(cancelled: false, unfinished: []), StringComparison.Ordinal);
    }

    /// <summary>
    /// A unit's source is named relative to the leg's tree with forward slashes where it is in the tree - absolute as CMake
    /// names it, or relative to the build directory, in any letter case where the tree's names are found in any - and as
    /// the build names it where it is outside the tree, in one whose name begins as the tree's does too, or can be no path.
    /// </summary>
    [Fact]
    public void AUnitsSource_IsNamedRelativeToTheTree_WhereItIsInIt()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var tree = temp.Path;
        var build = temp.Combine("build", "x");

        string SourceIn(string source, StringComparison comparison = StringComparison.Ordinal) => FailedUnits.SourceIn(source, build, tree + Path.DirectorySeparatorChar, comparison);

        Assert.Equal("src/a.c", SourceIn(Path.Combine(tree, "src", "a.c").Replace('\\', '/')));
        Assert.Equal("build/x/gen/b.c", SourceIn("gen/b.c"));
        Assert.All(new[] { outside.Combine("c.c"), tree + "s/c.c", "gen/\0.c" }, source => Assert.Equal(source, SourceIn(source)));

        var otherCase = Path.Combine(tree.ToUpperInvariant(), "c.c");

        Assert.Equal((otherCase, "c.c"), (SourceIn(otherCase), SourceIn(otherCase, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// A unit's source in a directory whose name holds a backslash is named by the names it has on Linux and macOS, where a
    /// backslash is a character of a name: the one directory <c>a\b</c>, never <c>a</c> and <c>b</c> - its path written
    /// with <c>/</c> by the one owner of this system's separators, never by turning every backslash (on Windows, where a
    /// backslash parts names, the source is named as <see cref="AUnitsSource_IsNamedRelativeToTheTree_WhereItIsInIt"/> holds).
    /// </summary>
    [Fact]
    public void AUnitsSourceInADirectoryNamedWithABackslash_IsNamedByTheOneNameItIs()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A backslash parts a path's names on Windows.");

        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, @"a\b", "c.c");

        Assert.Equal(@"a\b/c.c", FailedUnits.SourceIn(source, temp.Combine("build", "x"), temp.Path + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    /// <summary>
    /// A configuration of one project with a leg for each toolchain given, each toolchain naming the generator given -
    /// none where it is null.
    /// </summary>
    private static HarnessConfig Config(params (string Toolchain, string? Generator)[] toolchains)
    {
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects = { new ProjectConfig { Name = "app", Type = "cmake", Targets = ["app"] } },
        };

        foreach (var (toolchain, generator) in toolchains)
        {
            config.Toolchains[toolchain] = new ToolchainConfig { Generator = generator };
            config.Legs[toolchain] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Toolchain = toolchain };
        }

        return config;
    }

    /// <summary>The legs of <paramref name="config"/> <paramref name="names"/> names, in that order.</summary>
    private static List<SelectedLeg> Legs(HarnessConfig config, params string[] names) => [.. names.Select(name => new SelectedLeg(name, config.Legs[name]))];

    /// <summary>A build of the project <paramref name="type"/> builds with the toolchain 'tc', on one core, kept going or not.</summary>
    private static BuildRequest Request(TempDirectory temp, bool keepGoing, string type = "cmake")
        => new(
            "a",
            temp.Path,
            new ProjectConfig { Name = "app", Type = type, Path = type == "dotnet" ? "app.slnx" : ".", Targets = ["app"] },
            new VariantKey("x86_64", "tc", "debug", null),
            "linux",
            1,
            temp.Combine("runs", "r"))
        {
            KeepGoing = keepGoing,
        };
}
