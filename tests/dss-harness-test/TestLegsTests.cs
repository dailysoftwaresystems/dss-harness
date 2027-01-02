using DssHarness.Core.Application.Legs;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Platform;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// test's use case, in process: what it refuses before any leg is placed, and before any configuration is read where the
/// command line alone makes the request one it cannot do.
/// </summary>
public sealed class TestLegsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// --local-copy with --in-place says two opposite things, refused as a usage error before any configuration is read -
    /// in a directory no repository holds, which a read would refuse first - with nothing said and no run kept, whatever
    /// else the test was asked.
    /// </summary>
    [Fact]
    public async Task LocalCopyAndInPlaceTogether_AreAUsageError_BeforeAnyConfigurationIsRead()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await using var services = LegUseCases.Of(harness, TestService.CommandName);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => services.GetRequiredService<ITestLegs>()
            .RunAsync(
                new TestLegsRequest { Directory = temp.Path, LocalCopy = true, InPlace = true, SkipBuild = true, SetUp = true, Filters = ["Suite.*"] },
                RunId.New(),
                Token));

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal("--local-copy and --in-place say opposite things about where this run's own legs work. Give one.", refused.Message);
        Assert.Equal(string.Empty, harness.StandardOutput.ToString());
        Assert.Equal(string.Empty, harness.StandardError.ToString());
        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Path));
    }

    /// <summary>Either alone is no refusal of its own: the test goes on to read its configuration, which is what refuses it here.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task EitherAlone_IsNoRefusal_TheConfigurationIsReadThen(bool localCopy, bool inPlace)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await using var services = LegUseCases.Of(harness, TestService.CommandName);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => services.GetRequiredService<ITestLegs>()
            .RunAsync(new TestLegsRequest { Directory = temp.Path, LocalCopy = localCopy, InPlace = inPlace }, RunId.New(), Token));

        LegUseCases.IsTheConfigurationsRead(refused, temp);
    }

    /// <summary>
    /// Where the run's work items run together, a host that runs a leg is given what they kept on it, carried as the bytes it
    /// is kept as - its units never as a filter, which a runner reads in another language, the filters a person wrote kept
    /// apart from them as written, and a step's own names said to be its own - and reads back exactly that; otherwise a host
    /// is given a work item's ask the same way, or nothing more. What cannot be read back is refused, saying why.
    /// </summary>
    [Fact]
    public void AHost_IsCarriedWhatTheRunsWorkItemsKeptOnItsLeg_NeverAFilter()
    {
        var kept = new AffectedTogether(["src/cart.test.js", "Parse (empty)"], ["cart adds"], null) { Filters = ["Smoke*"] };
        var whole = new AffectedTogether([], [], "work item 'a' (items[0]) ran it whole: why");
        var together = new TestLegsRequest { Directory = "tree", Together = leg => leg == "native" ? kept : whole };
        var named = new TestLegsRequest { Directory = "tree", Filters = ["Named.1"] };
        var ask = AffectedAsk.NoGraph("items[0]", "a", [], "the run graphs no codebase");

        Assert.Equal([HostArgument.Of(AffectedTogether.Option), HostArgument.Carrying(kept.Carried())], TestLegs.HostArgumentsFor(together, "native"));
        Assert.Equal([HostArgument.Of(AffectedTogether.Option), HostArgument.Carrying(whole.Carried())], TestLegs.HostArgumentsFor(together, "wsl"));
        Assert.Empty(TestLegs.HostArgumentsFor(named, "native"));
        Assert.Equal([HostArgument.Of(AffectedAsk.Option), HostArgument.Carrying(ask.Carried())], TestLegs.HostArgumentsFor(named with { Affected = ask }, "native"));

        var read = AffectedTogether.OfCarried(Convert.ToBase64String(kept.Carried()));

        Assert.Equal(["src/cart.test.js", "Parse (empty)"], read.Units);
        Assert.Equal(["cart adds"], read.Named);
        Assert.Equal(["Smoke*"], read.Filters);
        Assert.False(read.Step);
        Assert.Null(read.WholeBecause);

        var given = AffectedTogether.OfCarried(Convert.ToBase64String(AffectedTogether.Given(["Named.1"], ["Smoke*"]).Carried()));

        Assert.True(given.Step);
        Assert.Equal(["Named.1"], given.Named);
        Assert.Empty(given.Units);
        Assert.Equal(["Smoke*"], given.Filters);
        Assert.Equal("work item 'a' (items[0]) ran it whole: why", AffectedTogether.OfCarried(Convert.ToBase64String(whole.Carried())).WholeBecause);

        var refused = Assert.Throws<HarnessException>(() => AffectedTogether.OfCarried(Convert.ToBase64String("""{"units":[" "],"named":[]}"""u8.ToArray())));

        Assert.Equal(
            (HarnessExit.UsageError, "--together carries nothing this build reads as what the run's work items kept on a leg, so no test was run: it gives a unit that is empty, or spaces alone."),
            (refused.ExitCode, refused.Message));
        Assert.Equal(
            "--together carries nothing this build reads as what the run's work items kept on a leg, so no test was run: it gives a filter that is empty, or spaces alone.",
            Assert.Throws<HarnessException>(() => AffectedTogether.OfCarried(Convert.ToBase64String("""{"units":[],"named":[],"filters":[" "]}"""u8.ToArray()))).Message);
        Assert.Equal(
            "--together carries nothing this build reads as what the run's work items kept on a leg, so no test was run: it says the names a step gave, and units kept beside them.",
            Assert.Throws<HarnessException>(() => AffectedTogether.OfCarried(Convert.ToBase64String("""{"units":["A"],"named":["B"],"step":true}"""u8.ToArray()))).Message);
    }

    /// <summary>
    /// A work item's own run asks each leg to keep how each test came out, whatever it chose of its tests: a host that runs a
    /// leg is given the hidden option alone - for a leg run whole, the one thing it is given beyond every leg's arguments, and
    /// after a work item's ask where there is one - and a leg run here is asked as a host is. A run that does not ask it gives
    /// a host nothing of it, and asks it of no leg here: a host not told would keep nothing, and its tests would read as not
    /// known at the gate.
    /// </summary>
    [Fact]
    public void AWorkItemsOwnRun_AsksEachLegToKeepHowEachTestCameOut_HereAndOnAHostAlike()
    {
        var whole = new TestLegsRequest { Directory = "tree", EachTest = true };
        var ask = AffectedAsk.NoGraph("items[0]", "a", [], "the run graphs no codebase");
        var here = new TestRequest
        {
            Leg = "native",
            TreeRoot = "tree",
            BuildDirectory = "build",
            RunDirectory = "run",
            LegSettings = new DssHarness.Core.Configuration.LegConfig { Os = "linux", Processor = "x64", Config = "release" },
            PlatformKey = "linux",
        };

        Assert.Equal([HostArgument.Of(LegReported.Option)], TestLegs.HostArgumentsFor(whole, "native"));
        Assert.Equal(
            [HostArgument.Of(AffectedAsk.Option), HostArgument.Carrying(ask.Carried()), HostArgument.Of(LegReported.Option)],
            TestLegs.HostArgumentsFor(whole with { Affected = ask }, "native"));
        Assert.Empty(TestLegs.HostArgumentsFor(whole with { EachTest = false }, "native"));

        // Two that cannot run together both reach the host, which refuses them as a leg here does; neither is dropped unsaid.
        var kept = new AffectedTogether(["Shop.CartTests"], [], null);
        Assert.Equal(
            [HostArgument.Of(AffectedAsk.Option), HostArgument.Carrying(ask.Carried()), HostArgument.Of(AffectedTogether.Option), HostArgument.Carrying(kept.Carried())],
            TestLegs.HostArgumentsFor(whole with { EachTest = false, Affected = ask, Together = _ => kept }, "native"));
        Assert.True(DssHarness.Core.Runs.LegTestRun.Asked(here, whole, "native").EachTest);
        Assert.False(DssHarness.Core.Runs.LegTestRun.Asked(here, whole with { EachTest = false }, "native").EachTest);

        // Only the proof of what changes choose has the choice keep the leg's listing.
        Assert.Equal((false, true), (DssHarness.Core.Runs.LegTestRun.Asked(here, whole, "native").Finds, DssHarness.Core.Runs.LegTestRun.Asked(here, whole with { Finds = true }, "native").Finds));
    }

    /// <summary>
    /// A leg tool's test run carries the commit the tree's HEAD named as a leg tool's call began, before its check, as its
    /// leg's context holds it, into the leg's tests, as a runner's leg and a build are given it: a leg that works in its
    /// tree is given it, and one that works in a copy, which its sync gave the commit's files, none, its context holding
    /// none (IHarnessContextLoader.ForCopy); and what of the leg's environment its host's env declares, which a run given
    /// the commit hands through it. Red where LegTestRun.RunAsync carries none, or another's, or none of its host's env as
    /// declared.
    /// </summary>
    /// <param name="localCopy">Whether the leg works in a copy of its tree kept in the tree's own .legs.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALegToolsTestRun_CarriesTheCommitIntoALegInItsTree_NeverIntoACopy(bool localCopy)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = new HarnessConfig { Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "release" } } };
        var leg = config.Legs["native"];
        var variant = VariantKey.For(config, leg, harness.Platform.PlatformKey);
        var host = new HostReport { Host = HostId.Local, Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor };
        var work = new LegWork(
            new PlacedLeg(
                "native",
                leg,
                host,
                null,
                variant,
                temp.Path,
                temp.Path,
                variant.DirectoryUnder(temp.Path),
                new LocalHostConfig { Env = new DssHarness.Core.Platform.EnvironmentVariables { ["HOOK"] = ".harness-config/tools/hook.sh" } },
                Emulated: false) { LocalCopy = localCopy },
            new HarnessContext(new HarnessLayout(temp.Path, temp.Path), config),
            RunId.New(),
            temp.Combine("runs", "r1"),
            Time: false);
        var committed = CommittedHarness.Of(temp.Path, "c0", temp.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared);
        var tests = Substitute.For<ITestService>();

        work = work with { Context = work.Context with { Committed = localCopy ? null : committed } };
        TestRequest? judged = null;

        // The check before the build is handed the leg's request: kept, and the leg ended there.
        tests.When(service => service.Check(Arg.Any<HarnessConfig>(), Arg.Any<TestRequest>())).Do(call =>
        {
            judged = call.Arg<TestRequest>();
            throw new HarnessException(HarnessExit.Refused, "judged");
        });

        await Assert.ThrowsAsync<HarnessException>(() => LegTestRun.RunAsync(
            Substitute.For<IBuildService>(),
            tests,
            new CMakeToolchainReader(harness.FileSystem, harness.Platform),
            work,
            [],
            new TestLegsRequest { Directory = temp.Path, Committed = CommittedHarness.Of(temp.Path, "c1", temp.Combine("asked"), config, config.Worktrees.Root, PathCase.Compared), SkipBuild = true },
            Token));

        Assert.NotNull(judged);
        Assert.Same(localCopy ? null : committed, judged.Committed);
        Assert.Equal([("HOOK", ".harness-config/tools/hook.sh")], judged.LegEnvironment.HeldAsConfigured.Select(variable => (variable.Key, variable.Value)));
    }

    /// <summary>
    /// A leg's tests are given the ask as that leg takes it (<see cref="AffectedRunners.OnLeg"/>): whole, where files of no project the graph
    /// reads changed whose language its project builds, and not where another leg's does. Red where a leg is given the ask as it was asked.
    /// </summary>
    [Theory]
    [InlineData("csharp", true)]
    [InlineData("c", false)]
    public async Task ALegsTests_AreGivenTheAskAsThatLegTakesIt(string language, bool whole)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var leg = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "release", Project = "app" };
        var config = new HarnessConfig
        {
            Projects = [new ProjectConfig { Name = "app", Type = "dotnet", Path = "app/App.slnx" }, new ProjectConfig { Name = "native", Type = "cmake", Path = "native" }],
            Legs = { ["app"] = leg, ["native"] = new LegConfig { Os = leg.Os, Processor = leg.Processor, Config = "release", Project = "native" } },
        };
        var variant = VariantKey.For(config, leg, harness.Platform.PlatformKey);
        var host = new HostReport { Host = HostId.Local, Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor };
        var work = new LegWork(
            new PlacedLeg("app", leg, host, null, variant, temp.Path, temp.Path, variant.DirectoryUnder(temp.Path), new LocalHostConfig(), Emulated: false),
            new HarnessContext(new HarnessLayout(temp.Path, temp.Path), config),
            RunId.New(),
            temp.Combine("runs", "r1"),
            Time: false);
        var tests = Substitute.For<ITestService>();
        TestRequest? judged = null;
        tests.When(service => service.Check(Arg.Any<HarnessConfig>(), Arg.Any<TestRequest>())).Do(call =>
        {
            judged = call.Arg<TestRequest>();
            throw new HarnessException(HarnessExit.Refused, "judged");
        });
        var answer = AffectedAnswer.None with
        {
            Changes = [new DssHarness.Core.Testing.Affected.AffectedChange("tools/a")],
            Doubts = [new AffectedDoubt(DssHarness.Core.Codebase.GraphAffectedDoubts.Lacking, "tools/a", "nothing says what is built on it")],
            Unstated = [new AffectedUnstated(0, ["tools/a"], [language])],
        };

        await Assert.ThrowsAsync<HarnessException>(() => LegTestRun.RunAsync(
            Substitute.For<IBuildService>(),
            tests,
            new CMakeToolchainReader(harness.FileSystem, harness.Platform),
            work,
            [],
            new TestLegsRequest { Directory = temp.Path, Affected = new AffectedAsk("item", "item", [], answer), SkipBuild = true },
            Token));

        Assert.Equal(whole, AffectedTests.WholeBy(judged!.Affected!) is not null);
    }

    /// <summary>
    /// The line of a leg whose build was witnessed by the files CMake names says so beside what the leg itself says, its
    /// count of tests kept, and its timings no more suspect for it; a leg that did not pass, and a build whose project
    /// declares its own, say nothing of it.
    /// </summary>
    [Fact]
    public async Task ALegsLine_SaysWhatWitnessedItsBuild_WhereItPassed()
    {
        var build = new BuildResult(ReachedVerdict.Of(LegVerdict.Passed), "build", [], null, null) { Witnessed = ["app", "lib/a.lib"], WitnessedBy = "CMake" };
        var passed = new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, TestCount = 412 };
        const string Said = "its build witnessed by 2 file(s) CMake names for what it builds";

        Assert.Equal($"412 tests; {Said}", build.SaidOn(passed).Detail);
        Assert.Equal($"two shards; {Said}", build.SaidOn(passed with { Detail = "two shards" }).Detail);
        Assert.Equal(Said, build.SaidOn(passed with { TestCount = null }).Detail);
        Assert.Empty(build.Notes);

        var failed = passed with { Verdict = LegVerdict.Failed, Detail = "3 failed" };

        Assert.Same(failed, build.SaidOn(failed));
        Assert.Same(passed, (build with { Witnessed = [] }).SaidOn(passed));

        // The line a test run gives the leg is that one.
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var project = new ProjectConfig { Name = "app", Type = "dotnet" };
        var config = new HarnessConfig
        {
            Projects = { project },
            Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "release" } },
        };
        var variant = VariantKey.For(config, config.Legs["native"], harness.Platform.PlatformKey);
        var host = new HostReport { Host = HostId.Local, Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor };
        var work = new LegWork(
            new PlacedLeg("native", config.Legs["native"], host, project, variant, temp.Path, temp.Path, variant.DirectoryUnder(temp.Path), new LocalHostConfig(), Emulated: false),
            new HarnessContext(new HarnessLayout(temp.Path, temp.Path), config),
            RunId.New(),
            temp.Combine("runs", "r1"),
            Time: false);
        var builds = Substitute.For<IBuildService>();
        var tests = Substitute.For<ITestService>();

        builds.BuildAsync(Arg.Any<HarnessConfig>(), Arg.Any<BuildRequest>(), Arg.Any<CancellationToken>()).Returns(build);
        tests.RunAsync(Arg.Any<HarnessConfig>(), Arg.Any<TestRequest>(), Arg.Any<CancellationToken>())
            .Returns(new TestLegResult(build.Verdict, passed, "log", null, null, null!, null!, null!));

        var line = await LegTestRun.RunAsync(
            builds,
            tests,
            new CMakeToolchainReader(harness.FileSystem, harness.Platform),
            work,
            [],
            new TestLegsRequest { Directory = temp.Path },
            Token);

        Assert.Equal((LegVerdict.Passed, $"412 tests; {Said}"), (line.Verdict, line.Detail));
    }

    /// <summary>What a leg's memory is kept by says which tests it ran, and whether it built: a run of a few says nothing of the whole suite's.</summary>
    [Fact]
    public void WhatALegsMemoryIsKeptBy_SaysWhichTestsItRan_AndWhetherItBuilt()
        => Assert.Equal(
            ["whole", "whole, unbuilt", "filtered", "filtered", "affected", "named", "listed"],
            new TestLegsRequest[]
            {
                new() { Directory = "/src" },
                new() { Directory = "/src", SkipBuild = true },
                new() { Directory = "/src", Filters = ["fast"] },
                new() { Directory = "/src", Labels = ["unit"] },
                new() { Directory = "/src", AffectedOf = _ => null! },
                new() { Directory = "/src", Tests = new NamedTestsAsk(["One"]) },
                new() { Directory = "/src", ListTests = true },
            }.Select(TestLegs.WorkOf));
}
