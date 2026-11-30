using NSubstitute;
using NSubstitute.ExceptionExtensions;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// A build passes only on evidence that it produced something. Each test here answers a way a build
/// was measured reporting success having produced nothing, after which the tests run against
/// whatever the previous build left behind.
/// </summary>
public sealed class BuildServiceTests
{
    private const string Leg = "win-msvc-release";

    /// <summary>
    /// What a stop of a program the build asks of its build directory - a compiler its version, ninja its dead outputs or
    /// its dependency records - could not reach or end is said under the build, on the leg's own line, once
    /// (<see cref="UnreachedSaying"/>): the build is what hands each probe its sayer.
    /// </summary>
    [Theory]
    [InlineData(false, "compiler")]
    [InlineData(true, "compiler")]
    [InlineData(false, "cleandead")]
    [InlineData(true, "cleandead")]
    [InlineData(false, "deps")]
    [InlineData(true, "deps")]
    public async Task WhatAStopOfAProgramTheBuildAsksCouldNotReachOrEnd_IsSaidOnTheLegsLine(bool stopped, string asked)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var buildDirectory = request.Variant.DirectoryUnder(temp.Path);
        var cl = temp.WriteFile(Path.Combine(ToolchainDirectory, "cl.exe"), "a compiler").Replace('\\', '/');

        await BuildOnceAsync(factory, request, token);
        IdentifiedAs(request, temp, cl, "19.51.36257.0");
        await File.WriteAllTextAsync(Path.Combine(buildDirectory, NinjaDependencyCheck.ManifestFileName), string.Empty, token);
        factory.StandardError.GetStringBuilder().Clear();

        var answering = new VersionAnswering("1951 195136257 0");

        var (said, _) = await UnreachedSaid.ByAsync(
            factory,
            stopped,
            (stop, each) => BuildOnceAsync(
                factory,
                request,
                each,
                asked switch
                {
                    "compiler" => Service(factory, exitCode: 0, compilers: UnreachingRunner.For(stop, question => answering.RunAsync(question, each).GetAwaiter().GetResult())),
                    "cleandead" => Service(factory, exitCode: 0, compilers: answering, deadOutputs: UnreachingRunner.For(stop, _ => HostResults.Ok("Cleaning...\n0 files.\n"))),
                    _ => Service(factory, exitCode: 0, dependencies: UnreachingRunner.For(stop, _ => HostResults.Ok("app.o: #deps 1, deps mtime 1 (VALID)\n    app.h\n")), compilers: answering),
                }));

        var what = asked switch
        {
            "compiler" => $"the CXX compiler '{cl}'",
            "cleandead" => "'ninja -t cleandead'",
            _ => "'ninja -t deps'",
        };

        Assert.Equal([UnreachedSaid.Warned(BuildService.CommandName, $"{Leg}: {what}")], said);
    }

    [Fact]
    public async Task AProjectDeclaringNoBuildOutputs_IsUnwitnessed_RatherThanPassedOnItsExitCode()
    {
        // An empty list makes the witness vacuously true rather than absent, which reads as a check
        // that passed when it is a check nobody performed.
        using var temp = new TempDirectory();

        var result = await (await TrackedAsync(temp, TestContext.Current.CancellationToken)).BuildAsync(
            Config(),
            Request(temp, outputs: []),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Unwitnessed, result.Verdict.Verdict);
        Assert.Equal(LegExit.Unwitnessed, Verdicts.ExitCodeFor(result.Verdict.Verdict));
        Assert.Contains("declares no buildOutputs", result.Verdict.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A failing build's log is digested by the parsers its toolchain chose - an MSVC build's error read by the MSVC
    /// form, with the first error in the order the compiler met it - and the leg's line carries it beside the units
    /// and the tail.
    /// </summary>
    [Fact]
    public async Task AFailingBuildsLog_IsDigestedByTheParsersItsToolchainChose()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (_, factory) = await TrackedWithFactoryAsync(temp, cancellationToken);
        var service = Service(factory, exitCode: 1, phases: new Printing(1, "src/main.cpp(5): error C2065: 'x': undeclared identifier\n"));

        var result = await service.BuildAsync(Config(), Request(temp, [App]), cancellationToken);

        Assert.NotEqual(LegVerdict.Passed, result.Verdict.Verdict);

        var first = result.Digest!.First!;

        Assert.Equal(("msvc", "error", "C2065", "src/main.cpp", 5), (first.Tool, first.Severity, first.Code, first.File, first.Line));
        Assert.Equal(1, result.Digest.Errors);
        Assert.Equal(result.Digest, result.Line(Leg, false, TimeSpan.Zero).Digest);

        // Its log range names the line the build's log holds, below the header the phase runner wrote above it.
        var log = Directory.EnumerateFiles(temp.Path, "*.log", SearchOption.AllDirectories)
            .Single(file => Path.GetFileName(file).EndsWith($"{result.TailPhase}.log", StringComparison.Ordinal));
        var text = File.ReadAllText(log);
        var lines = DssHarness.Core.Text.LineEnds.Spans(text, (start, end, _) => text[start..end]);

        Assert.True(first.Log!.Value.From > 1);
        Assert.Equal(["src/main.cpp(5): error C2065: 'x': undeclared identifier"], lines[(first.Log.Value.From - 1)..first.Log.Value.To]);
    }

    /// <summary>
    /// A build whose inputs cannot be watched runs no phase: the refusal leaves before configure, saying why in the
    /// words a leg ends unmeasured with, and the build writes no record of itself - one would say its directory was
    /// built from a tree no phase of it read. The same build runs both, and records itself, where the watch starts.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABuildWhoseInputsCannotBeWatched_RunsNoPhase_AndWritesNoRecord(bool refused)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (_, factory) = await TrackedWithFactoryAsync(temp, cancellationToken);
        var request = Request(temp, [App]);
        var phases = new CountingRunner();
        var kind = refused ? ScriptedWatchKind.Refusing() : new ScriptedWatchKind();
        var service = Service(factory, exitCode: 0, phases: phases, watch: kind);

        if (!refused)
        {
            await service.BuildAsync(Config(), request, cancellationToken);

            Assert.True(phases.Started > 0, "a build that could be watched ran no phase");
            Assert.True(File.Exists(RecordOf(request, temp)));
            Assert.Equal((1, 1), (kind.Starts, kind.Stops));
            return;
        }

        var refusal = await Assert.ThrowsAsync<InputsUnwatchedException>(() => service.BuildAsync(Config(), request, cancellationToken));

        Assert.Equal(ScriptedWatchKind.Refused, refusal.Message);
        Assert.Equal(ReachedVerdict.Of(LegVerdict.Unmeasured, ScriptedWatchKind.Refused), Verdicts.ForFailure(refusal));
        Assert.Equal(0, phases.Started);
        Assert.False(File.Exists(RecordOf(request, temp)));
    }

    /// <summary>
    /// worktrees.pathBudgetReserve is a number measured once, against whatever the build produced
    /// then. Every build measures what it actually left below its build directory and says so, with
    /// both numbers, when that went deeper - and says nothing when it did not, at the boundary too.
    /// </summary>
    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    public async Task ABuildDeeperThanTheReserve_SaysSo_WithBothNumbers(int reserveAgainstDeepest, bool warned)
    {
        using var temp = new TempDirectory();
        var request = Request(temp, outputs: ["bin/app.dll"]);
        var deepest = Path.Combine("obj", "nested", "deeper", "still", "file.obj");
        var (service, factory) = await TrackedWithFactoryAsync(temp, TestContext.Current.CancellationToken, leaves: [Path.Combine("bin", "app.dll"), deepest]);
        var reserve = deepest.Length + reserveAgainstDeepest;

        await service.BuildAsync(
            new HarnessConfig
            {
                Defaults = new HarnessDefaults { StallSeconds = 0 },
                Worktrees = new WorktreeSettings { PathBudgetReserve = reserve },
            },
            request,
            TestContext.Current.CancellationToken);

        var said = factory.StandardError.ToString();

        Assert.Equal(warned, said.Contains("worktrees.pathBudgetReserve declares", StringComparison.Ordinal));

        if (warned)
        {
            Assert.Contains($"{deepest.Length} characters long", said, StringComparison.Ordinal);
            Assert.Contains($"declares {reserve}", said, StringComparison.Ordinal);

            // This build's own, not a path it merely found: the two read alike but call for different
            // remedies, and only one of them is the reserve's to answer for.
            Assert.Contains("This build wrote it", said, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Each phase of a build writes its log among the leg's records as their one owner names a phase's log, so what
    /// lists a leg's logs finds every one of them, with its phase.
    /// </summary>
    [Fact]
    public async Task ABuildsPhaseLogs_AreFoundAmongTheLegsRecords_EachWithItsPhase()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var request = Request(temp, outputs: ["bin/app.dll"]);
        var (service, factory) = await TrackedWithFactoryAsync(temp, token);

        var result = await service.BuildAsync(Config(), request, token);

        Assert.NotEmpty(result.Phases);
        Assert.Equal(
            [.. result.Phases.Select(phase => new PhaseLogFile(phase.Phase, phase.LogFile)).OrderBy(log => log.Phase, StringComparer.Ordinal)],
            new LegRecords(request.RunDirectory, request.Leg).Logs(factory.FileSystem));
    }

    /// <summary>
    /// A build records what its directory came to, from the walk it already makes of it, so that the room
    /// its next build from clean needs - and a first build of its variant in another copy - is known without
    /// walking the directory again.
    /// </summary>
    [Fact]
    public async Task ABuild_RecordsWhatItsDirectoryCameTo()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var request = Request(temp, outputs: ["bin/app.dll"]);
        string[] leaves = [Path.Combine("bin", "app.dll"), Path.Combine("obj", "a.o"), Path.Combine("obj", "b.o")];
        var (service, _) = await TrackedWithFactoryAsync(temp, token, leaves: leaves);

        Assert.Equal(LegVerdict.Passed, (await service.BuildAsync(Config(), request, token)).Verdict.Verdict);

        var recorded = BuildRecord.Parse(await File.ReadAllTextAsync(RecordOf(request, temp), token)).Bytes;
        var directory = request.Variant.DirectoryUnder(temp.Path);

        // Every file the build left, and the record as it was begun; never more than the directory now holds,
        // whose record has since grown by what it records.
        Assert.NotNull(recorded);
        Assert.InRange(recorded.Value, leaves.Length * "built".Length, new PhysicalFileSystem(FilePermissionsFactory.Create()).DirectorySize(directory));
    }

    /// <summary>
    /// A build stopped part way records no size of its own: what it left is part of what the next build from
    /// clean needs, and a first build of the variant elsewhere read it as the whole and filled a disk. It keeps
    /// the larger of what it left and what the last whole build came to, and nothing where none did.
    /// </summary>
    [Fact]
    public async Task ABuildStoppedPartWay_RecordsNoSizeOfItsOwn()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var request = Request(temp, outputs: ["bin/app.dll"]);
        string[] leaves = [Path.Combine("bin", "app.dll"), Path.Combine("obj", "a.o")];

        var (failing, _) = await TrackedWithFactoryAsync(temp, token, exitCode: 2, leaves: leaves);
        Assert.NotEqual(LegVerdict.Passed, (await failing.BuildAsync(Config(), request, token)).Verdict.Verdict);
        Assert.Null(BuildRecord.Parse(await File.ReadAllTextAsync(RecordOf(request, temp), token)).Bytes);

        using var again = new TempDirectory();
        var passingRequest = Request(again, outputs: ["bin/app.dll"]);
        var (passing, factory) = await TrackedWithFactoryAsync(again, token, leaves: leaves);
        Assert.Equal(LegVerdict.Passed, (await passing.BuildAsync(Config(), passingRequest, token)).Verdict.Verdict);
        var whole = BuildRecord.Parse(await File.ReadAllTextAsync(RecordOf(passingRequest, again), token)).Bytes;

        Assert.NotNull(whole);
        Assert.NotEqual(
            LegVerdict.Passed,
            (await Service(factory, exitCode: 2, leaves: [Path.Combine("obj", "a.o")]).BuildAsync(Config(), passingRequest, token)).Verdict.Verdict);
        Assert.True(BuildRecord.Parse(await File.ReadAllTextAsync(RecordOf(passingRequest, again), token)).Bytes >= whole);
    }

    /// <summary>
    /// A path an earlier build left is reported as a leftover, with the remedy for one, and never as
    /// something this build produced.
    /// </summary>
    /// <remarks>
    /// A directory kept between builds holds the objects of targets since renamed or removed, and the
    /// deepest path in it is often one of those. A consumer measured it: a test renamed shorter left its
    /// old object behind, four legs warned that "this build produced" it and told them to raise the
    /// reserve - which their own budget arithmetic had no room for - while the two legs that had rebuilt
    /// from clean, and so held only what they wrote, said nothing.
    /// </remarks>
    [Fact]
    public async Task APathAnEarlierBuildLeft_IsSaidAsALeftover_WithTheRemedyForOne()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var request = Request(temp, outputs: ["bin/app.dll"]);
        var (service, factory) = await TrackedWithFactoryAsync(temp, token, leaves: [Path.Combine("bin", "app.dll")]);

        var config = new HarnessConfig
        {
            Defaults = new HarnessDefaults { StallSeconds = 0 },
            Worktrees = new WorktreeSettings { PathBudgetReserve = 40 },
        };

        // A first build, so the directory is kept rather than started from clean for having no record.
        Assert.Equal(LegVerdict.Passed, (await service.BuildAsync(config, request, token)).Verdict.Verdict);

        // What an earlier build left: deeper than the reserve, and dated before this build begins.
        var leftover = Path.Combine(
            request.Variant.DirectoryUnder(temp.Path),
            "obj",
            "a-target-that-no-longer-exists",
            "with-a-very-long-name-indeed-left-behind.cpp.obj");

        Directory.CreateDirectory(Path.GetDirectoryName(leftover)!);
        await File.WriteAllTextAsync(leftover, "stale\n", token);
        File.SetLastWriteTimeUtc(leftover, DateTime.UtcNow.AddHours(-6));

        factory.StandardError.GetStringBuilder().Clear();

        Assert.Equal(LegVerdict.Passed, (await service.BuildAsync(config, request, token)).Verdict.Verdict);

        var said = factory.StandardError.ToString();

        // Said as a path this build did not write, with both readings a date can support and the remedy for
        // each - and never as something this build produced.
        Assert.Contains("the deepest path below this build directory is", said, StringComparison.Ordinal);
        Assert.Contains("with-a-very-long-name-indeed-left-behind.cpp.obj", said, StringComparison.Ordinal);
        Assert.Contains("This build did not write it", said, StringComparison.Ordinal);
        Assert.Contains("one that no longer exists", said, StringComparison.Ordinal);
        Assert.Contains("start this variant's build directory from clean", said, StringComparison.Ordinal);
        Assert.DoesNotContain("this build produced a path", said, StringComparison.Ordinal);
    }

    /// <summary>
    /// Where ninja says a leftover is an output no target of this build produces any more - the object of a
    /// target renamed away - it is left out of the reserve's check, which a new worktree's build, starting from
    /// clean, never holds it for; noted rather than warned about, naming what removes it, and only where it is
    /// deeper than the reserve. A consumer's incremental builds warned about one such object every time.
    /// </summary>
    [Fact]
    public async Task ALeftoverNinjaSaysIsDead_IsLeftOutOfTheCheck_AndNoted_NamingWhatRemovesIt()
    {
        var (said, noted) = await LeftoverAsync("Cleaning...\nRemove obj/a-target-that-no-longer-exists/with-a-very-long-name-indeed-left-behind.cpp.obj\n1 files.\n");

        Assert.DoesNotContain("worktrees.pathBudgetReserve declares", said, StringComparison.Ordinal);
        Assert.Contains("1 output(s) below this build directory are ones no target of this build produces any more", noted, StringComparison.Ordinal);
        Assert.Contains("with-a-very-long-name-indeed-left-behind.cpp.obj", noted, StringComparison.Ordinal);
        Assert.Contains("'ninja -t cleandead' in this build directory removes them", noted, StringComparison.Ordinal);
    }

    /// <summary>
    /// A leftover ninja did not call dead is still measured against the reserve - a target this build had no
    /// reason to rebuild wrote it, or something that is no target's output did - and said so, never as one that
    /// no longer exists; a ninja that could not say keeps the wording that says either.
    /// </summary>
    [Fact]
    public async Task ALeftoverNinjaDidNotCallDead_IsStillMeasured_AndSaidAsOneATargetOrSomethingElseWrote()
    {
        var (said, noted) = await LeftoverAsync("Cleaning...\n0 files.\n");

        Assert.Contains("worktrees.pathBudgetReserve declares", said, StringComparison.Ordinal);
        Assert.Contains("ninja counts it among no target's dead outputs", said, StringComparison.Ordinal);
        Assert.DoesNotContain("one that no longer exists", said, StringComparison.Ordinal);
        Assert.DoesNotContain("produces any more", noted, StringComparison.Ordinal);
    }

    /// <summary>
    /// Builds once, leaves an old object deeper than the reserve in a ninja build directory, builds again with
    /// ninja answering <paramref name="ninja"/>, and returns what the second build warned and noted.
    /// </summary>
    private static async Task<(string Warned, string Noted)> LeftoverAsync(string ninja)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var request = Request(temp, outputs: ["bin/app.dll"]);
        var (service, factory) = await TrackedWithFactoryAsync(temp, token, leaves: [Path.Combine("bin", "app.dll")], deadOutputs: new RecordingRunner(ninja));

        var config = new HarnessConfig
        {
            Defaults = new HarnessDefaults { StallSeconds = 0 },
            Worktrees = new WorktreeSettings { PathBudgetReserve = 40 },
        };

        Assert.Equal(LegVerdict.Passed, (await service.BuildAsync(config, request, token)).Verdict.Verdict);

        var directory = request.Variant.DirectoryUnder(temp.Path);
        var leftover = Path.Combine(directory, "obj", "a-target-that-no-longer-exists", "with-a-very-long-name-indeed-left-behind.cpp.obj");

        Directory.CreateDirectory(Path.GetDirectoryName(leftover)!);
        await File.WriteAllTextAsync(leftover, "stale\n", token);
        File.SetLastWriteTimeUtc(leftover, DateTime.UtcNow.AddHours(-6));
        await File.WriteAllTextAsync(Path.Combine(directory, NinjaDependencyCheck.ManifestFileName), string.Empty, token);

        factory.StandardError.GetStringBuilder().Clear();
        factory.StandardOutput.GetStringBuilder().Clear();

        Assert.Equal(LegVerdict.Passed, (await service.BuildAsync(config, request, token)).Verdict.Verdict);

        return (factory.StandardError.ToString(), factory.StandardOutput.ToString());
    }

    [Fact]
    public async Task ABuildThatExitedZeroAndProducedNothingItDeclared_IsUnwitnessed()
    {
        // The result that hands the tests a stale binary: the build system had nothing to do, said
        // so with a zero exit code, and the objects on disk are the previous build's.
        using var temp = new TempDirectory();

        var result = await (await TrackedAsync(temp, TestContext.Current.CancellationToken, leaves: [])).BuildAsync(
            Config(),
            Request(temp, outputs: ["bin/app.dll"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Unwitnessed, result.Verdict.Verdict);
        Assert.Contains("bin/app.dll", result.Verdict.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABuildThatProducedWhatItDeclared_Passes()
    {
        using var temp = new TempDirectory();
        var request = Request(temp, outputs: ["bin/app.dll"]);

        // Left where the build puts it, so the witness has something to find.
        var result = await (await TrackedAsync(temp, TestContext.Current.CancellationToken, leaves: ["bin/app.dll"])).BuildAsync(
            Config(),
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
    }

    [Fact]
    public async Task ABuildThatFailed_KeepsItsOwnVerdict_AndIsNeverAskedForOutputs()
    {
        using var temp = new TempDirectory();

        var result = await (await TrackedAsync(temp, TestContext.Current.CancellationToken, exitCode: 2)).BuildAsync(
            Config(),
            Request(temp, outputs: []),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
    }

    /// <summary>
    /// A build asked to keep going is refused before anything of it runs where the configuration it builds by - a copy's,
    /// which can differ from the tree's the run was weighed by - gives its tool no known way: never run as one that stops
    /// at its first failure while its line would say it went on.
    /// </summary>
    [Fact]
    public async Task ABuildAskedToKeepGoing_IsRefusedByTheConfigurationItBuildsBy_BeforeAnyPhase()
    {
        using var temp = new TempDirectory();
        var service = await TrackedAsync(temp, TestContext.Current.CancellationToken);
        var request = Request(temp, outputs: []) with { Project = new ProjectConfig { Name = "app", Type = "cmake", Path = "." }, KeepGoing = true };

        var refused = await Assert.ThrowsAsync<HarnessException>(() => service.BuildAsync(Config(), request, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith("--keep-going cannot be honoured for leg '", refused.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(request.Variant.DirectoryUnder(request.TreeRoot)));
    }

    /// <summary>
    /// The measurement that opened this: from a consumer's worktree, one markdown edit made two
    /// legs rebuild from clean, discarding a warm build directory that had cost eleven minutes.
    /// Neither named file is read by the build - so even an edit dated before the build, which would
    /// rebuild from clean were it an input, keeps the directory.
    /// </summary>
    [Fact]
    public async Task ADocumentationEdit_KeepsTheWarmBuildDirectory()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        await EditAsync(temp, "docs/guide.md", "rewritten\n", HoursFromNow(-2), token);

        var again = await BuildOnceAsync(factory, request, token);

        Assert.Null(again.RebuiltFromClean);
    }

    /// <summary>
    /// A build directory another variant built in last - a mutation worker's, named by the key two variants' names can
    /// come to alike - is that variant's, as its record says: the build starts it from clean, saying whose it was, and
    /// before the guard is asked, which would refuse the directory for the build type CMake cached for the other; a build
    /// of the variant the record names keeps it warm.
    /// </summary>
    [Fact]
    public async Task ADirectoryAnotherVariantBuiltInLast_IsStartedFromClean_BeforeTheGuardIsAsked()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var shared = temp.Combine(".m", tracked.Variant.CopyKey + "w-1", "build", tracked.Variant.CopyKey);
        var debug = tracked with { BuildDirectory = shared };
        var release = tracked with { Variant = tracked.Variant with { Config = "release" }, BuildDirectory = shared };
        var config = new HarnessConfig
        {
            Defaults = new HarnessDefaults { StallSeconds = 0 },
            BuildConfigs =
            {
                ["debug"] = new BuildConfiguration { CmakeBuildType = "Debug" },
                ["release"] = new BuildConfiguration { CmakeBuildType = "Release" },
            },
        };

        Task<BuildResult> BuildAsync(BuildRequest request) => Service(factory, exitCode: 0).BuildAsync(config, request, token);

        Assert.Equal(LegVerdict.Passed, (await BuildAsync(debug)).Verdict.Verdict);
        Assert.Null((await BuildAsync(debug)).RebuiltFromClean);
        Assert.Equal(tracked.Variant.DirectoryName, BuildRecord.VariantIn(factory.FileSystem, shared));

        // What CMake cached there for the variant that built last, which the guard refuses another build type over.
        await File.WriteAllTextAsync(
            Path.Combine(shared, BuildDirectoryGuard.CMakeCacheFileName),
            $"CMAKE_HOME_DIRECTORY:INTERNAL={temp.Path.Replace('\\', '/')}\nCMAKE_BUILD_TYPE:STRING=Debug\n",
            token);
        await File.WriteAllTextAsync(Path.Combine(shared, "debug.o"), "the other variant's object", token);

        var other = await BuildAsync(release);

        Assert.Equal(LegVerdict.Passed, other.Verdict.Verdict);
        Assert.Equal(
            $"another variant's build: the last build here was of '{tracked.Variant.DirectoryName}', and this one is of '{release.Variant.DirectoryName}'",
            other.RebuiltFromClean);
        Assert.False(File.Exists(Path.Combine(shared, "debug.o")), "the other variant's objects were kept");
        Assert.Equal(release.Variant.DirectoryName, BuildRecord.VariantIn(factory.FileSystem, shared));
        Assert.Null((await BuildAsync(release)).RebuiltFromClean);
    }

    /// <summary>
    /// A .NET build given otherwise than the last build there - in what its arguments choose, in a variable, in the response
    /// file MSBuild reads unasked, or by having one more or one less of them - starts from clean, saying what is not what
    /// it was, for MSBuild keeps nothing of it: what it made before was tested, and passed. One given the same keeps the
    /// directory, and what the developer environment set, which changes with where the command started, is none of it.
    /// </summary>
    [Fact]
    public async Task ADotnetBuildGivenOtherwise_StartsFromClean_SayingWhatChanged()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var project = new ProjectConfig { Name = "app", Type = "dotnet", Path = Path.Combine("src", "App.csproj"), BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] };
        var request = tracked with { Project = project };
        var config = new HarnessConfig
        {
            Defaults = new HarnessDefaults { StallSeconds = 0 },
            BuildConfigs = { [tracked.Variant.Config] = new BuildConfiguration { DotnetConfiguration = "Release" } },
        };
        var response = temp.Combine(MSBuildResponseFile.FileName);

        async Task<string?> BuildAsync(string path = "here")
        {
            var setUp = new Dictionary<string, string> { ["PATH"] = path };
            var built = await Service(factory, exitCode: 0).BuildAsync(
                config, request with { HostEnvironment = setUp, DeveloperEnvironment = setUp }, token);

            Assert.Equal(LegVerdict.Passed, built.Verdict.Verdict);

            return built.RebuiltFromClean;
        }

        async Task ExpectAsync(string changed)
        {
            Assert.Equal(
                $"a build given otherwise: {changed} is not what it was for the last build here, and the build system keeps "
                + "nothing of it, so it would take what that build made for this one's",
                await BuildAsync());
            Assert.Null(await BuildAsync());
        }

        Assert.Null(await BuildAsync());
        Assert.Null(await BuildAsync("there"));

        project.CacheVars["Marked"] = "secret-property";
        await ExpectAsync("what its arguments choose");

        project.Env["Flavor"] = "secret-variable";
        await ExpectAsync("the variable 'Flavor'");

        project.Env["Flavor"] = "another";
        await ExpectAsync("the variable 'Flavor'");

        project.Env.Remove("Flavor");
        await ExpectAsync("the variable 'Flavor'");

        await File.WriteAllTextAsync(response, "-p:Edition=pro", token);
        await ExpectAsync($"'{response}'");

        await File.WriteAllTextAsync(response, "-p:Edition=free", token);
        await ExpectAsync($"'{response}'");

        Assert.DoesNotContain("secret", await File.ReadAllTextAsync(RecordOf(request, temp), token), StringComparison.Ordinal);

        // What it holds is elsewhere, and nothing here can say it held still: each build starts from clean until it is said.
        await File.WriteAllTextAsync(response, "@elsewhere.rsp", token);

        foreach (var _ in new[] { 1, 2 })
        {
            Assert.Equal(
                $"a build given what cannot all be told: '{response}' cannot be read, or names another file or a variable, so "
                + "nothing here can say it is what the last build here was given",
                await BuildAsync());
        }

        File.Delete(response);
        Assert.Null(await BuildAsync());

        // A record an earlier version wrote says nothing of what its build was given: one build from clean, and no more.
        var record = RecordOf(request, temp);
        var lines = await File.ReadAllLinesAsync(record, token);

        await File.WriteAllTextAsync(record, string.Join('\n', lines.Where(line => !line.StartsWith("given ", StringComparison.Ordinal))) + "\n", token);

        Assert.Equal(
            "no record of what the last build here was given: an earlier version wrote none, so nothing here can say that what "
            + "it made is what this build would make",
            await BuildAsync());
        Assert.Null(await BuildAsync());
    }

    /// <summary>
    /// A tree git tracks nothing in - as a copy a sync made was, its files written and none staged - is
    /// said as that: nothing is watched while it builds, and the record it leaves holds no fingerprint,
    /// so the next build starts from clean and says why. Measured on a consumer's host copy: every build
    /// after the first rebuilt from clean, naming no cause but the empty record.
    /// </summary>
    [Fact]
    public async Task ATreeGitTracksNothingIn_IsSaidAsThat_AndItsNextBuildStartsFromClean()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        var emptied = await factory.GitClient.RunAsync(temp.Path, ["read-tree", "--empty"], cancellationToken: token);
        Assert.True(emptied.Succeeded, emptied.FailureMessage);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);
        Assert.Contains($"git tracks no file in '{temp.Path}'", factory.StandardError.ToString(), StringComparison.Ordinal);

        var again = await BuildOnceAsync(factory, request, token);

        Assert.NotNull(again.RebuiltFromClean);
        Assert.StartsWith(
            "no record to compare: the previous build recorded no input fingerprint - git tracked none of its inputs",
            again.RebuiltFromClean,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The same tree with its index put right, as each sync now puts a copy's: its build fingerprints its
    /// inputs, and the next build keeps the warm directory rather than starting from clean.
    /// </summary>
    [Fact]
    public async Task ATreeWhoseIndexWasPutRight_KeepsItsWarmBuildDirectory()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        IReadOnlyList<string> files = [.. (await factory.GitClient.ListIndexAsync(temp.Path, token)).Select(entry => entry.Path)];

        var emptied = await factory.GitClient.RunAsync(temp.Path, ["read-tree", "--empty"], cancellationToken: token);
        Assert.True(emptied.Succeeded, emptied.FailureMessage);

        await factory.GitClient.IndexExactlyAsync(temp.Path, files, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        var again = await BuildOnceAsync(factory, request, token);

        Assert.Null(again.RebuiltFromClean);
        Assert.DoesNotContain("git tracks no file", factory.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// An edit to something the build reads, dated after the build as an edit is, is the build
    /// system's to act on: newer than every output the build left, it rebuilds whatever reads it, and
    /// the warm directory is kept. Rebuilt from clean instead, one edit to one input cost a consumer
    /// 1,186 steps from nothing, and ran past its caller's time limit.
    /// </summary>
    [Theory]
    [InlineData("src/app.cpp")]
    [InlineData("VERSION")]
    public async Task AnEditDatedAfterTheBuild_KeepsTheWarmBuildDirectory_ForTheBuildSystemToAct(string edited)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        await EditAsync(temp, edited, "changed\n", HoursFromNow(1), token);

        var again = await BuildOnceAsync(factory, request, token);

        Assert.Null(again.RebuiltFromClean);
    }

    /// <summary>
    /// The half that must never be lost: a file whose content differs from what this directory was
    /// built from, dated no later than that build - as a stepped clock or a tool keeping a file's old
    /// time leaves it - is one a build system comparing times could miss, and the directory is
    /// rebuilt from clean, saying which file and which condition.
    /// </summary>
    [Theory]
    [InlineData("src/app.cpp")]
    [InlineData("VERSION")]
    public async Task AnEditDatedNoLaterThanTheBuild_DiscardsIt_AndSaysWhichConditionFired(string edited)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        await EditAsync(temp, edited, "changed\n", HoursFromNow(-2), token);

        var again = await BuildOnceAsync(factory, request, token);

        Assert.NotNull(again.RebuiltFromClean);
        Assert.Contains(edited, again.RebuiltFromClean, StringComparison.Ordinal);

        // Which condition fired, not only which file differed. A consumer measured their file against
        // the timestamp rule, found it did not hold, and could not tell from the line whether the
        // clock-step condition had fired instead.
        Assert.StartsWith("a change a build system could miss:", again.RebuiltFromClean, StringComparison.Ordinal);
    }

    /// <summary>
    /// A change is dated against the newest file the build left, not its record or its binary: a host
    /// whose clock steps forward for a moment and back stamps an object compiled in that moment ahead
    /// of everything written after it, and a phase that starts and ends outside the step measures no
    /// drift. An edit dated after the record, but not after that object, is one the build system could
    /// miss - and the line names the object and both dates, so whoever reads it can see what the
    /// change was held to.
    /// </summary>
    [Fact]
    public async Task AChange_IsDatedAgainstTheNewestFileTheBuildLeft_WhichTheLineNames()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var ahead = HoursFromNow(3);
        var edited = HoursFromNow(1);
        var stepped = Service(factory, exitCode: 0, phases: new ScriptedPhases(building: () => WriteBuilt(request, temp, "obj/app.o", ahead)));

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token, stepped)).Verdict.Verdict);

        await EditAsync(temp, "src/app.cpp", "changed\n", edited, token);

        var again = await BuildOnceAsync(factory, request, token);

        Assert.NotNull(again.RebuiltFromClean);
        Assert.StartsWith("a change a build system could miss: 'src/app.cpp'", again.RebuiltFromClean, StringComparison.Ordinal);
        Assert.Contains($"dated {edited:u}, no later than 'obj/app.o' at {ahead:u}, the newest file that build left", again.RebuiltFromClean, StringComparison.Ordinal);
    }

    /// <summary>
    /// What is written into the directory after the build ends is not what the build left: ctest writes
    /// its logs there as a suite ends, and an edit made while the suite ran is dated before them. Dated
    /// against the directory as it stands, that edit rebuilt everything from clean; dated against what
    /// the build left, it is the build system's to act on.
    /// </summary>
    [Fact]
    public async Task AnEditMadeWhileTheTestsRan_IsNotDatedAgainstWhatTheyWroteAfterTheBuild()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        await EditAsync(temp, "src/app.cpp", "changed\n", HoursFromNow(1), token);
        WriteBuilt(request, temp, "Testing/Temporary/LastTest.log", HoursFromNow(2));

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
    }

    /// <summary>
    /// A change dated to the same instant as the newest file in the directory is one a build system
    /// could miss: ninja and make rebuild what is older than an input, never what is as old, and a
    /// file system that keeps whole seconds dates an edit made in the second the build ended exactly
    /// so.
    /// </summary>
    [Fact]
    public async Task AChangeDatedTheSameInstantAsTheNewestFile_IsOneABuildSystemCouldMiss()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        var instant = HoursFromNow(1);
        var compiling = Service(factory, exitCode: 0, phases: new ScriptedPhases(building: () => WriteBuilt(request, temp, "obj/app.o", instant)));

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token, compiling)).Verdict.Verdict);

        await EditAsync(temp, "src/app.cpp", "changed\n", instant, token);

        var again = await BuildOnceAsync(factory, request, token);

        Assert.NotNull(again.RebuiltFromClean);
        Assert.StartsWith("a change a build system could miss: 'src/app.cpp'", again.RebuiltFromClean, StringComparison.Ordinal);
    }

    /// <summary>
    /// An input the record never held - new to the set since, as a file first committed after the
    /// build that compiled it is - is judged by the build system alone, as every file outside the set
    /// is, however it is dated: no recorded content says it changed.
    /// </summary>
    [Fact]
    public async Task AnInputNewToTheSetSinceTheBuild_IsJudgedByTheBuildSystemAlone()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        await EditAsync(temp, "src/extra.cpp", "int extra;\n", HoursFromNow(-2), token);
        await factory.RunGitAsync(temp.Path, ["add", "src/extra.cpp"], token);

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
    }

    /// <summary>
    /// A build that fails still leaves what it compiled, from the tree it was given, and the build
    /// after it dates its changes from that tree: a fix dated after what the failed build compiled
    /// keeps the directory, and one dated before it, which a build system would miss, does not.
    /// Dated from the last build that passed instead, every change made before the failure is older
    /// than what the failed build compiled, and fixing a compile error would rebuild everything from
    /// clean.
    /// </summary>
    [Theory]
    [InlineData(3, false)]
    [InlineData(1.5, true)]
    public async Task AFailedBuild_LeavesTheTreeItWasGiven_ForTheFixToBeDatedAgainst(double fixedAt, bool rebuilds)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        // Two edits, and a build that compiles one of them and fails on the other.
        await EditAsync(temp, "VERSION", "2.0.0\n", HoursFromNow(1), token);
        await EditAsync(temp, "src/app.cpp", "int main({}\n", HoursFromNow(1), token);

        var failing = Service(
            factory,
            exitCode: 0,
            phases: new ScriptedPhases(building: () => WriteBuilt(request, temp, "obj/version.o", HoursFromNow(2)), buildExitCode: 1));
        var failed = await failing.BuildAsync(Config(), request, token);

        Assert.Equal(LegVerdict.Failed, failed.Verdict.Verdict);

        await EditAsync(temp, "src/app.cpp", "int main(){}\n", HoursFromNow(fixedAt), token);

        var again = await BuildOnceAsync(factory, request, token);

        Assert.Equal(rebuilds, again.RebuiltFromClean is not null);
        Assert.True(!rebuilds || again.RebuiltFromClean!.StartsWith("a change a build system could miss: 'src/app.cpp'", StringComparison.Ordinal), again.RebuiltFromClean);
    }

    /// <summary>
    /// A CMake build under ninja that exits without ninja saying why - killed part way - is stopped, naming its exit
    /// code, which says nothing about the code. It is failed where ninja named a failed step, or where samurai, the
    /// program the cache records CMake running for ninja, said one failed under its own name; and so is a build under
    /// another generator, whose build tool cannot be read for it, and a configure that fails, which CMake ran rather than
    /// ninja, however silently.
    /// </summary>
    [Theory]
    [InlineData("Ninja", null, CMakeAdapter.BuildPhase, "", LegVerdict.Stopped, "build exited 1 without ninja saying why")]
    [InlineData("Ninja Multi-Config", null, CMakeAdapter.BuildPhase, "[2/9] Building CXX object obj/app.o\n", LegVerdict.Stopped, "build exited 1 without ninja saying why")]
    [InlineData("Ninja", null, CMakeAdapter.BuildPhase, "FAILED: obj/app.o\nninja: build stopped: subcommand failed.\n", LegVerdict.Failed, "build exited 1")]
    [InlineData("Ninja", "/usr/bin/samu", CMakeAdapter.BuildPhase, "samu: job failed with status 1: c++ -c app.cpp\nsamu: subcommand failed\n", LegVerdict.Failed, "build exited 1")]
    [InlineData("Ninja", "/usr/bin/samu", CMakeAdapter.BuildPhase, "[2/9] c++ -c app.cpp\n", LegVerdict.Stopped, "build exited 1 without samu saying why")]
    [InlineData("Unix Makefiles", null, CMakeAdapter.BuildPhase, "", LegVerdict.Failed, "build exited 1")]
    [InlineData("Ninja", null, CMakeAdapter.ConfigurePhase, "", LegVerdict.Failed, "configure exited 1")]
    public async Task ABuildNinjaDidNotEndItself_IsStopped_NotFailed(string generator, string? program, string failing, string output, LegVerdict verdict, string detail)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var buildDirectory = request.Variant.DirectoryUnder(temp.Path);

        var building = Service(
            factory,
            exitCode: 0,
            phases: new ScriptedPhases(
                configuring: () => File.WriteAllText(
                    Path.Combine(buildDirectory, BuildDirectoryGuard.CMakeCacheFileName),
                    $"CMAKE_GENERATOR:INTERNAL={generator}\nCMAKE_GENERATOR_INSTANCE:INTERNAL=\n"
                    + (program is null ? string.Empty : $"CMAKE_MAKE_PROGRAM:FILEPATH={program}\n")),
                buildExitCode: failing == CMakeAdapter.BuildPhase ? 1 : 0,
                buildOutput: output,
                configureExitCode: failing == CMakeAdapter.ConfigurePhase ? 1 : 0));

        var built = await building.BuildAsync(Config(), request, token);

        Assert.Equal((verdict, true), (built.Verdict.Verdict, built.Verdict.Detail.StartsWith(detail, StringComparison.Ordinal)));
    }

    /// <summary>
    /// A CMake build under ninja asked to keep going is given -k 0, and a failed step is then no end of it: it failed where
    /// ninja's last word says it ended the build, and was stopped from outside where ninja said nothing after the step
    /// failed - so the line never says that the steps it never ran need one that failed. Its units say ninja went on, as
    /// what the build phase ran with says.
    /// </summary>
    [Theory]
    [InlineData("FAILED: obj/app.o\n[2/9] Building CXX object obj/b.o\nninja: build stopped: cannot make progress due to previously encountered errors.\n", LegVerdict.Failed, "build exited 1")]
    [InlineData("FAILED: obj/app.o\n[2/9] Building CXX object obj/b.o\n", LegVerdict.Stopped, "build exited 1: ninja was told to go on past failing steps and never said it had ended the build")]
    public async Task ABuildNinjaWasToldToGoOn_EndedOnlyWhereNinjaSaidSo(string output, LegVerdict verdict, string detail)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var buildDirectory = request.Variant.DirectoryUnder(temp.Path);
        var config = Config();

        config.Toolchains[request.Variant.Toolchain] = new ToolchainConfig { Generator = "Ninja" };

        var building = Service(
            factory,
            exitCode: 0,
            phases: new ScriptedPhases(
                configuring: () => File.WriteAllText(
                    Path.Combine(buildDirectory, BuildDirectoryGuard.CMakeCacheFileName),
                    "CMAKE_GENERATOR:INTERNAL=Ninja\nCMAKE_GENERATOR_INSTANCE:INTERNAL=\n"),
                buildExitCode: 1,
                buildOutput: output));

        var built = await building.BuildAsync(config, request with { KeepGoing = true }, token);

        Assert.Equal((verdict, true), (built.Verdict.Verdict, built.Verdict.Detail.StartsWith(detail, StringComparison.Ordinal)));
        Assert.Equal(verdict == LegVerdict.Failed ? true : null, built.FailedUnits?.KeptGoing);
    }

    /// <summary>
    /// Only a CMake build is read for what ninja said: a dotnet build that exits 1 without a word is failed, though a
    /// CMake cache in the directory it builds in names ninja.
    /// </summary>
    [Fact]
    public async Task ABuildOfAnotherKind_IsFailed_ThoughACMakeCacheWhereItBuildsNamesNinja()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (_, factory) = await TrackedWithFactoryAsync(temp, token);
        var request = Request(temp, [App]);
        var buildDirectory = request.Variant.DirectoryUnder(temp.Path);

        // A dotnet build has no configure phase: its one phase, which is not cmake --build, is the one these phases call
        // configuring.
        var building = Service(
            factory,
            exitCode: 0,
            phases: new ScriptedPhases(
                configuring: () => File.WriteAllText(
                    Path.Combine(buildDirectory, BuildDirectoryGuard.CMakeCacheFileName),
                    "CMAKE_GENERATOR:INTERNAL=Ninja\n"),
                configureExitCode: 1));

        var built = await building.BuildAsync(Config(), request, token);

        Assert.Equal((LegVerdict.Failed, true), (built.Verdict.Verdict, built.Verdict.Detail.StartsWith("build exited 1", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A build stopped part way - by its caller's time limit, or anything else that ends it - reaches no
    /// verdict and leaves only what it compiled. The record written as it began is what the next
    /// build dates its changes from, so that build carries on from what the stopped one compiled,
    /// and still starts from clean for a change dated before it. Dated from the build before it
    /// instead, a build stopped for running long would start from clean every time, and never
    /// finish.
    /// </summary>
    [Theory]
    [InlineData(3, false)]
    [InlineData(1.5, true)]
    public async Task ABuildStoppedPartWay_LeavesTheRecordItBeganWith_ForTheNextToDateAgainst(double editedAt, bool rebuilds)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        await EditAsync(temp, "VERSION", "2.0.0\n", HoursFromNow(1), token);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        var stopping = Service(factory, exitCode: 0, phases: new ScriptedPhases(building: limit.Cancel));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopping.BuildAsync(Config(), request, limit.Token));

        // What the stopped build compiled before it was stopped.
        WriteBuilt(request, temp, "obj/version.o", HoursFromNow(2));
        await EditAsync(temp, "src/app.cpp", "int main(){ return 0; }\n", HoursFromNow(editedAt), token);

        var again = await BuildOnceAsync(factory, request, token);

        Assert.Equal(rebuilds, again.RebuiltFromClean is not null);
        Assert.True(!rebuilds || again.RebuiltFromClean!.StartsWith("a change a build system could miss: 'src/app.cpp'", StringComparison.Ordinal), again.RebuiltFromClean);
    }

    /// <summary>
    /// An input deleted since the build is left to the build system, which sees an input gone
    /// without asking its date. It is not asked here either: a file that is not there has no date to
    /// give.
    /// </summary>
    [Fact]
    public async Task AnInputDeletedSinceTheBuild_IsLeftToTheBuildSystem()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        File.Delete(temp.Combine("VERSION"));

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
    }

    /// <summary>
    /// After a build that never finished, and so recorded no newest file, the directory is read for its
    /// own; one that cannot be read leaves nothing to date a change against, which rebuilds from clean
    /// for that reason alone, and says so. The decision reads it only where an input changed, so where
    /// none did the directory is kept, and the one walk of it is the build's own, as it ends.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnUnreadableBuildDirectory_RebuildsFromClean_OnlyWhereAnInputChanged(bool changed)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);
        await StopPartWayAsync(factory, request, token);

        if (changed)
        {
            await EditAsync(temp, "src/app.cpp", "changed\n", HoursFromNow(1), token);
        }

        var unreadable = new UnreadableBuildDirectory(factory.FileSystem, request.Variant.DirectoryUnder(temp.Path));
        var again = await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, fileSystem: unreadable));

        if (changed)
        {
            Assert.NotNull(again.RebuiltFromClean);
            Assert.StartsWith("an unreadable build directory: 'src/app.cpp' changed", again.RebuiltFromClean, StringComparison.Ordinal);
            Assert.Contains(UnreadableBuildDirectory.Refusal.TrimEnd('.'), again.RebuiltFromClean, StringComparison.Ordinal);
        }
        else
        {
            Assert.Null(again.RebuiltFromClean);
        }

        // The decision's walk where an input changed, and the build's own as it ended.
        Assert.Equal(changed ? 2 : 1, unreadable.Walks);
    }

    /// <summary>
    /// A changed input whose date cannot be read leaves nothing to say whether the build system will
    /// see the change, which rebuilds from clean for that reason alone, and says so.
    /// </summary>
    [Fact]
    public async Task AChangedInputThatCannotBeDated_RebuildsFromClean_SayingSo()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        await EditAsync(temp, "src/app.cpp", "changed\n", HoursFromNow(1), token);

        var undatable = Service(factory, exitCode: 0, fileSystem: new UndatableInput(factory.FileSystem, "src/app.cpp"));
        var again = await BuildOnceAsync(factory, request, token, undatable);

        Assert.NotNull(again.RebuiltFromClean);
        Assert.StartsWith("an undated input: 'src/app.cpp' changed", again.RebuiltFromClean, StringComparison.Ordinal);
        Assert.Contains(UndatableInput.Refusal.TrimEnd('.'), again.RebuiltFromClean, StringComparison.Ordinal);
    }

    /// <summary>
    /// A link the build made to an input is dated as the link, when the build made it, never as the
    /// input it points at: a build that links its test data in from the source tree would otherwise
    /// date every edit to that data against the edit itself, and rebuild from clean for each one.
    /// Asked after a build that never finished, whose directory is read as it stands, which is where a
    /// link could be read as what it points at.
    /// </summary>
    [Fact]
    public async Task ALinkTheBuildMadeToAnInput_IsDatedAsTheLink_NotAsTheInput()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(request.Variant.DirectoryUnder(temp.Path), "VERSION"), temp.Combine("VERSION")));

        await StopPartWayAsync(factory, request, token);
        await EditAsync(temp, "VERSION", "2.0.0\n", HoursFromNow(1), token);

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
    }

    /// <summary>
    /// The guards open on the reading the decision took, not on another taken moments later: a file
    /// changed between two readings would be what the build records it was given, compared and dated
    /// by neither. So an input is read once as the build begins and once as it ends.
    /// </summary>
    [Fact]
    public async Task TheGuards_OpenOnTheReadingTheDecisionTook()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        var counting = new CountingReads(factory.FileSystem, "src/app.cpp");

        Assert.Null((await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, fileSystem: counting))).RebuiltFromClean);
        Assert.Equal(2, counting.Reads);
    }

    /// <summary>
    /// After a build that finished, its guards vouched for the tree while it ran, so an input written
    /// again since with the same content - dated before what the build left, as a tool that keeps a
    /// file's old time writes it - is no change at all, and keeps the directory.
    /// </summary>
    [Fact]
    public async Task AnInputRewrittenAsItWasAfterAFinishedBuild_IsNoChange()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        await EditAsync(temp, "src/app.cpp", await File.ReadAllTextAsync(temp.Combine("src", "app.cpp"), token), HoursFromNow(-2), token);

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
    }

    /// <summary>
    /// A build stopped part way says nothing of whether its tree held still, and one that moved and
    /// came back - a stash and its pop, the compiler reading the file in between and the object it
    /// wrote dated after both - leaves every input as the record has it. Written again since the build
    /// began, the file counts as changed, and is dated against what that build left.
    /// </summary>
    [Fact]
    public async Task AnInputWrittenAgainDuringABuildThatNeverFinished_CountsAsChanged()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        var app = temp.Combine("src", "app.cpp");
        var committed = await File.ReadAllTextAsync(app, token);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        var stashing = Service(factory, exitCode: 0, phases: new ScriptedPhases(building: () =>
        {
            File.WriteAllText(app, "int main(){ return 2; }\n");
            File.WriteAllText(app, committed);
            WriteBuilt(request, temp, "obj/app.o", DateTime.UtcNow.AddMinutes(1));
            limit.Cancel();
        }));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stashing.BuildAsync(Config(), request, limit.Token));

        var again = await BuildOnceAsync(factory, request, token);

        Assert.NotNull(again.RebuiltFromClean);
        Assert.StartsWith("a change a build system could miss: 'src/app.cpp' was written again after the last build began", again.RebuiltFromClean, StringComparison.Ordinal);
    }

    /// <summary>
    /// A phase that spans a clock step marks the record at once, not only as the build ends: a build
    /// stopped in the phase after it would otherwise leave a record saying nothing of the step, and
    /// the next build would carry on from objects that cannot be ordered.
    /// </summary>
    [Fact]
    public async Task AStepInAPhaseBeforeTheBuildIsStopped_StillStartsTheNextFromClean()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var clock = new SteppingClock();

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        var stepping = Service(
            factory,
            exitCode: 0,
            phases: new ScriptedPhases(configuring: () => clock.Step(TimeSpan.FromSeconds(25)), building: limit.Cancel),
            wallClock: clock);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stepping.BuildAsync(Config(), request, limit.Token));

        var again = await BuildOnceAsync(factory, request, token);

        Assert.NotNull(again.RebuiltFromClean);
        Assert.StartsWith("a clock step: the previous build's 'configure' phase spanned one", again.RebuiltFromClean, StringComparison.Ordinal);
    }

    /// <summary>
    /// A compiler updated in place - the same path, another version, as a Visual Studio update rewrites
    /// cl.exe where it stands - starts the directory from clean, naming both versions: CMake loads its
    /// record of the old one on every configure, and a consumer's first build after one failed every
    /// precompiled header it had. The version CMake recorded keeps the directory.
    /// </summary>
    [Theory]
    [InlineData("195136260", true)]
    [InlineData("195136257", false)]
    public async Task ACompilerUpdatedInPlace_StartsTheDirectoryFromClean_NamingBothVersions(string fullVersion, bool rebuilds)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var cl = temp.WriteFile(Path.Combine(ToolchainDirectory, "cl.exe"), "a compiler").Replace('\\', '/');

        await BuildOnceAsync(factory, request, token);
        IdentifiedAs(request, temp, cl, "19.51.36257.0");

        var answering = new VersionAnswering($"1951 {fullVersion} 0");
        var built = await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, compilers: answering));

        Assert.Equal(rebuilds, built.RebuiltFromClean is not null);
        Assert.True(
            !rebuilds || built.RebuiltFromClean!.StartsWith(
                $"a changed compiler: CMake identified CXX's compiler, '{cl}', as MSVC 19.51.36257.0, and it is 19.51.36260.0 now",
                StringComparison.Ordinal),
            built.RebuiltFromClean);

        // Asked as CMake runs it, in the build's environment, over a line written beside the leg's logs.
        var asked = Assert.Single(answering.Requests);
        Assert.Equal(cl, asked.FileName);
        Assert.Equal(["/nologo", "/EP", Path.Combine(request.RunDirectory, Leg, "compiler-version-CXX.cpp")], asked.Arguments);
    }

    /// <summary>
    /// A compiler CMake identified that is not there now - its toolset removed, or moved - starts the
    /// directory from clean too, since every configure would load a record of a program that is gone.
    /// </summary>
    [Fact]
    public async Task ACompilerThatIsGone_StartsTheDirectoryFromClean()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var gone = temp.Combine(ToolchainDirectory, "removed", "cl.exe").Replace('\\', '/');

        await BuildOnceAsync(factory, request, token);
        IdentifiedAs(request, temp, gone, "19.51.36257.0");

        var built = await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, compilers: new VersionAnswering("unused")));

        Assert.NotNull(built.RebuiltFromClean);
        Assert.StartsWith($"a changed compiler: CMake identified CXX's compiler, '{gone}', as MSVC 19.51.36257.0, and it is not there now", built.RebuiltFromClean, StringComparison.Ordinal);
    }

    /// <summary>
    /// A compiler that cannot be asked is said and passed over: the question names the cause of a failure
    /// the build would show anyway, and one that cannot be put is no reason to discard a warm directory.
    /// </summary>
    [Fact]
    public async Task ACompilerThatCannotBeAsked_IsSaid_AndKeepsTheDirectory()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var cl = temp.WriteFile(Path.Combine(ToolchainDirectory, "cl.exe"), "a compiler").Replace('\\', '/');

        await BuildOnceAsync(factory, request, token);
        IdentifiedAs(request, temp, cl, "19.51.36257.0");

        var built = await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, compilers: new QuietRunner(2)));

        Assert.Null(built.RebuiltFromClean);
        Assert.Contains("whether CXX's compiler is still the MSVC 19.51.36257.0 CMake identified could not be asked", factory.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A compiler CMake could not identify - recorded with no id and no version - is neither asked nor
    /// said: nothing it answered could be held to what CMake recorded, and a warning on every build would
    /// be about a question nobody puts.
    /// </summary>
    [Fact]
    public async Task ACompilerCMakeCouldNotIdentify_IsNeitherAskedNorSaid()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var cl = temp.WriteFile(Path.Combine(ToolchainDirectory, "cl.exe"), "a compiler").Replace('\\', '/');

        await BuildOnceAsync(factory, request, token);
        IdentifiedAs(request, temp, cl, version: string.Empty, id: string.Empty);

        var answering = new VersionAnswering("1951 195136260 0");
        var built = await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, compilers: answering));

        Assert.Null(built.RebuiltFromClean);
        Assert.Empty(answering.Requests);
        Assert.DoesNotContain("could not be asked", factory.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Only a project CMake configures is asked: nothing else keeps a record of a compiler it will not
    /// identify again, and a record lying in another kind's directory says nothing about its build.
    /// </summary>
    [Fact]
    public async Task AProjectCMakeDoesNotConfigure_NeverAsksAnyCompiler()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var request = Request(temp, outputs: ["bin/app.dll"]);
        var (_, factory) = await TrackedWithFactoryAsync(temp, token);
        var cl = temp.WriteFile(Path.Combine(ToolchainDirectory, "cl.exe"), "a compiler").Replace('\\', '/');

        IdentifiedAs(request, temp, cl, "19.51.36257.0");

        var answering = new VersionAnswering("1951 195136260 0");

        await Service(factory, exitCode: 0, compilers: answering).BuildAsync(Config(), request, token);

        Assert.Empty(answering.Requests);
    }

    /// <summary>
    /// A build during one of whose phases the wall clock stepped stamped objects that cannot be
    /// ordered against anything since, and the next build starts from clean, naming the phase.
    /// </summary>
    [Fact]
    public async Task ABuildThatSpannedAClockStep_StartsTheNextFromClean_NamingThePhase()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var clock = new SteppingClock();
        var stepping = Service(factory, exitCode: 0, phases: new ScriptedPhases(building: () => clock.Step(TimeSpan.FromSeconds(25))), wallClock: clock);

        Assert.Contains((await BuildOnceAsync(factory, request, token, stepping)).Phases, phase => phase.ClockStepped);

        var again = await BuildOnceAsync(factory, request, token);

        Assert.NotNull(again.RebuiltFromClean);
        Assert.StartsWith("a clock step: the previous build's 'build' phase spanned one", again.RebuiltFromClean, StringComparison.Ordinal);
    }

    /// <summary>
    /// A build whose inputs moved while it ran compiled a tree no record describes, and the next
    /// build starts from clean - saying that, and not a clock step that never happened.
    /// </summary>
    [Fact]
    public async Task ABuildWhoseInputsMovedWhileItRan_StartsTheNextFromClean_SayingWhy()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        var editing = Service(
            factory,
            exitCode: 0,
            phases: new ScriptedPhases(building: () => File.WriteAllText(temp.Combine("src", "app.cpp"), "int main(){ return 1; }\n")));

        Assert.Equal(LegVerdict.InputsMoved, (await BuildOnceAsync(factory, request, token, editing)).Verdict.Verdict);

        var again = await BuildOnceAsync(factory, request, token);

        Assert.NotNull(again.RebuiltFromClean);
        Assert.StartsWith("a moving tree:", again.RebuiltFromClean, StringComparison.Ordinal);
        Assert.Contains("src/app.cpp", again.RebuiltFromClean, StringComparison.Ordinal);
    }

    /// <summary>
    /// A build's sampling knows the repository's other trees on the machine, as the tests' does: a shared tool working in
    /// another tree's build directory of this leg's variant while the build runs is named as that tree's leg's, never
    /// warned of as one no declared leg accounts for.
    /// </summary>
    [Fact]
    public async Task ASharedToolWorkingInAnotherTreesBuildDirectory_IsNamedAsThatTreesLeg_WhileTheBuildRuns()
    {
        using var temp = new TempDirectory();
        using var other = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var config = Config();
        config.BuildConfigs["release"] = new BuildConfiguration();
        config.Legs[Leg] = new LegConfig { Os = PlatformNames.Windows, Processor = PlatformNames.X64, Config = "release" };
        config.Contention.SharedResourceTools.Add("toolcc");
        var theirs = VariantKey.For(config, config.Legs[Leg], PlatformNames.Windows).DirectoryUnder(other.Path);
        var table = new QuietProcessTable(new SampledProcess(7001, 9999, "toolcc", DateTimeOffset.UnixEpoch, $"toolcc \"{Path.Combine(theirs, "a.o")}\""));

        await factory.InitializeGitRepositoryAsync(temp.Path, token);
        await File.WriteAllTextAsync(temp.Combine("src.cs"), "class App;" + Environment.NewLine, token);
        await factory.CommitAllAsync(temp.Path, "initial", token);

        var result = await Service(factory, 0, processTable: table).BuildAsync(
            config,
            Request(temp, [App]) with { Beside = new RepositoryTreesFound([new RepositoryTree(other.Path, "worktree o1/xa")]) },
            token);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Contains($"working in the build directory of worktree o1/xa's leg '{Leg}'", factory.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A build that could not be shown to have had its directory to itself - here because the
    /// machine's process table could not be read - leaves objects nobody can vouch for, and the next
    /// build starts from clean, saying so rather than naming a clock step.
    /// </summary>
    [Fact]
    public async Task ABuildNotShownToHaveHadItsDirectoryToItself_StartsTheNextFromClean_SayingWhy()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var blind = Service(factory, exitCode: 0, processTable: new UnreadableProcessTable());

        Assert.Equal(LegVerdict.Unmeasured, (await BuildOnceAsync(factory, request, token, blind)).Verdict.Verdict);

        var again = await BuildOnceAsync(factory, request, token);

        Assert.NotNull(again.RebuiltFromClean);
        Assert.StartsWith("a shared build directory:", again.RebuiltFromClean, StringComparison.Ordinal);
        Assert.Contains(UnreadableProcessTable.Blocked, again.RebuiltFromClean, StringComparison.Ordinal);
    }

    /// <summary>
    /// An input that cannot be read says nothing about whether the tree held still, and the build
    /// starts from clean. The record it writes, having begun without reading that input, is marked,
    /// so the build after it starts from clean too: a record short of one input would compare that
    /// input as though it had held still. Marked as the build begins, so one stopped part way leaves
    /// the mark as surely as one that finished.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUnreadableInput_StartsFromClean_AndMarksTheRecordItBeganWithout(bool stopped)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        var unreadable = new UnreadableInput(factory.FileSystem, "src/app.cpp");

        if (stopped)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            var stopping = Service(factory, exitCode: 0, phases: new ScriptedPhases(building: limit.Cancel), fileSystem: unreadable);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopping.BuildAsync(Config(), request, limit.Token));
        }
        else
        {
            var unread = await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, fileSystem: unreadable));

            Assert.NotNull(unread.RebuiltFromClean);
            Assert.StartsWith("an unreadable input: 'src/app.cpp'", unread.RebuiltFromClean, StringComparison.Ordinal);
        }

        var again = await BuildOnceAsync(factory, request, token);

        Assert.NotNull(again.RebuiltFromClean);
        Assert.StartsWith("an unrecorded input: 'src/app.cpp'", again.RebuiltFromClean, StringComparison.Ordinal);
    }

    /// <summary>
    /// A record holding no fingerprint - written before fingerprinting was, or when nothing could be
    /// fingerprinted - says nothing about whether the tree held still, and the next build starts
    /// from clean.
    /// </summary>
    [Fact]
    public async Task ARecordWithNoFingerprint_StartsTheNextFromClean()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        await File.WriteAllTextAsync(RecordOf(request, temp), $"clean\n{request.Variant.DirectoryName}\n", token);

        var again = await BuildOnceAsync(factory, request, token);

        Assert.NotNull(again.RebuiltFromClean);
        Assert.StartsWith("no record to compare:", again.RebuiltFromClean, StringComparison.Ordinal);
    }

    /// <summary>
    /// A directory that holds files and no record starts from clean, naming one of them: a clean start
    /// stopped part way through its delete can take the record and leave the objects it was there to
    /// discard, and a configure run by hand leaves a build nothing recorded. One that holds nothing, or is
    /// not there, has nothing to discard.
    /// </summary>
    [Theory]
    [InlineData("a file", true)]
    [InlineData("nothing", false)]
    [InlineData("no directory", false)]
    public async Task ADirectoryWithNoRecord_StartsFromClean_WhereItHoldsFiles(string holds, bool rebuilds)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        if (holds != "no directory")
        {
            Directory.CreateDirectory(Path.Combine(request.Variant.DirectoryUnder(temp.Path), "obj"));
        }

        if (holds == "a file")
        {
            WriteBuilt(request, temp, "obj/app.o", HoursFromNow(-1));
        }

        var built = await BuildOnceAsync(factory, request, token);

        Assert.Equal(LegVerdict.Passed, built.Verdict.Verdict);
        Assert.Equal(rebuilds, built.RebuiltFromClean is not null);
        Assert.True(
            !rebuilds || built.RebuiltFromClean!.StartsWith(
                "no record to compare: the directory holds files - 'obj/app.o' among them - and no record of what they were built from",
                StringComparison.Ordinal),
            built.RebuiltFromClean);
    }

    /// <summary>
    /// A directory with no record that cannot be read for whether it holds anything leaves nothing to say
    /// it holds nothing, which starts it from clean for that reason alone, and says so.
    /// </summary>
    [Fact]
    public async Task ADirectoryWithNoRecordThatCannotBeRead_StartsFromClean_SayingSo()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var directory = request.Variant.DirectoryUnder(temp.Path);

        Directory.CreateDirectory(directory);

        var unreadable = new UnreadableBuildDirectory(factory.FileSystem, directory);
        var built = await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, fileSystem: unreadable));

        Assert.NotNull(built.RebuiltFromClean);
        Assert.StartsWith("an unreadable build directory: it holds no record, and whether it holds anything else could not be read", built.RebuiltFromClean, StringComparison.Ordinal);
        Assert.Contains(UnreadableBuildDirectory.Refusal.TrimEnd('.'), built.RebuiltFromClean, StringComparison.Ordinal);
    }

    /// <summary>
    /// Where the decision discards the directory, the guards read the tree afresh once it is gone, not
    /// on the decision's own reading: an input unreadable only as the decision read it - held open a
    /// moment by another process - is read for the clean build, which passes and leaves a record the next
    /// build keeps its directory by. On the decision's reading, the clean build was unmeasured and its
    /// record marked, and the next build started from clean again.
    /// </summary>
    [Fact]
    public async Task AnInputUnreadableOnlyAsTheDecisionReadIt_IsReadAfreshForTheCleanBuild()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        var once = new UnreadableInput(factory.FileSystem, "src/app.cpp", refusals: 1);
        var clean = await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, fileSystem: once));

        Assert.NotNull(clean.RebuiltFromClean);
        Assert.StartsWith("an unreadable input: 'src/app.cpp'", clean.RebuiltFromClean, StringComparison.Ordinal);
        Assert.Equal(LegVerdict.Passed, clean.Verdict.Verdict);
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
    }

    /// <summary>
    /// A record 0.5.8 marked unordered - which said so, and never why - still starts the next build
    /// from clean: whatever made it so stamped the objects it describes.
    /// </summary>
    [Fact]
    public async Task ARecordAnEarlierVersionMarkedUnordered_StillStartsTheNextFromClean()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        var record = RecordOf(request, temp);

        await File.WriteAllTextAsync(record, EarlierRecord.Written(await File.ReadAllTextAsync(record, token), unordered: true), token);

        var again = await BuildOnceAsync(factory, request, token);

        Assert.NotNull(again.RebuiltFromClean);
        Assert.StartsWith("an unordered build:", again.RebuiltFromClean, StringComparison.Ordinal);
    }

    /// <summary>
    /// A clean record 0.5.8 wrote, which says neither when each input was written nor which file its
    /// build left newest, is read as one a build that never finished left: an input whose content held
    /// keeps the directory, and one that changed is dated against the directory as it stands - kept where
    /// dated after it, started from clean where dated no later.
    /// </summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData(1.0, false)]
    [InlineData(-2.0, true)]
    public async Task ACleanRecordAnEarlierVersionWrote_IsReadAsOneABuildThatNeverFinishedLeft(double? editedAt, bool rebuilds)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        var record = RecordOf(request, temp);

        await File.WriteAllTextAsync(record, EarlierRecord.Written(await File.ReadAllTextAsync(record, token), unordered: false), token);

        if (editedAt is { } hours)
        {
            await EditAsync(temp, "src/app.cpp", "changed\n", HoursFromNow(hours), token);
        }

        var again = await BuildOnceAsync(factory, request, token);

        Assert.Equal(rebuilds, again.RebuiltFromClean is not null);
        Assert.True(
            !rebuilds || again.RebuiltFromClean!.StartsWith(
                "a change a build system could miss: 'src/app.cpp' differs from what this directory was last given to build",
                StringComparison.Ordinal),
            again.RebuiltFromClean);
        Assert.True(!rebuilds || again.RebuiltFromClean!.Contains("the newest file in the directory", StringComparison.Ordinal), again.RebuiltFromClean);
    }

    /// <summary>
    /// Only the record's first line says whether it is unordered. Every later one names an input,
    /// and an input can be called anything: read from the whole record, a source whose path held the
    /// mark rebuilt its variant from clean on every build.
    /// </summary>
    [Fact]
    public async Task AnInputNamedLikeTheMark_IsNotReadAsOne()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        await File.WriteAllTextAsync(temp.Combine("src", "clock-stepped.cpp"), "int stepped;\n", token);
        await factory.CommitAllAsync(temp.Path, "a source named like the mark", token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
    }

    /// <summary>
    /// Declared and non-empty, the project's own list replaces the one its type would use. Empty is
    /// "say nothing", not "match nothing": a list matching nothing compares equal every time, which
    /// is exactly the answer that keeps a stale binary.
    /// </summary>
    [Theory]
    [InlineData(new string[0], false)]
    [InlineData(new[] { ".md" }, true)]
    public async Task RebuildableFormats_ReplaceTheLanguageSet_OnlyWhenTheySaySomething(
        string[] formats,
        bool rebuilds)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token, formats);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        // Dated before the build, so only whether the file is an input decides.
        await EditAsync(temp, "docs/guide.md", "rewritten\n", HoursFromNow(-2), token);

        var again = await BuildOnceAsync(factory, request, token);

        Assert.Equal(rebuilds, again.RebuiltFromClean is not null);
    }

    /// <summary>
    /// A tree git tracks, holding one source, one document and one extensionless file a build
    /// reads, with a cmake project built out of source.
    /// </summary>
    private static async Task<(HarnessFactory Factory, BuildRequest Request)> TrackedTreeAsync(
        TempDirectory temp,
        CancellationToken cancellationToken,
        IReadOnlyList<string>? formats = null)
    {
        var factory = new HarnessFactory();

        Directory.CreateDirectory(temp.Combine("src"));
        Directory.CreateDirectory(temp.Combine("docs"));
        await File.WriteAllTextAsync(temp.Combine("src", "app.cpp"), "int main(){}\n", cancellationToken);
        await File.WriteAllTextAsync(temp.Combine("docs", "guide.md"), "how to\n", cancellationToken);
        await File.WriteAllTextAsync(temp.Combine("VERSION"), "1.0.0\n", cancellationToken);

        await factory.InitializeHarnessAsync(temp.Path, cancellationToken, new HarnessConfig());
        await factory.CommitAllAsync(temp.Path, "initial", cancellationToken);

        var request = new BuildRequest(
            Leg,
            temp.Path,
            new ProjectConfig
            {
                Name = "app",
                Type = "cmake",
                Path = ".",
                BuildOutputs = [(BuildOutput)"bin/app"],
                RebuildableFormats = [.. formats ?? []],
            },
            new VariantKey("x86_64", "gcc", "debug", null),
            PlatformNames.Linux,
            Cores: 2,
            RunDirectory: temp.Combine(".harness-config", "runs", "20260916-100000-0a1b2c3d"));

        return (factory, request);
    }

    /// <summary>
    /// Builds once, with the service given or else one whose every phase exits 0; either leaves the
    /// output as its build phase runs, unless told otherwise, so the build is witnessed.
    /// </summary>
    private static Task<BuildResult> BuildOnceAsync(
        HarnessFactory factory,
        BuildRequest request,
        CancellationToken cancellationToken,
        BuildService? service = null)
        => (service ?? Service(factory, exitCode: 0)).BuildAsync(Config(), request, cancellationToken);

    /// <summary>Now, moved by <paramref name="hours"/>: what a test dates an edit or an output by.</summary>
    private static DateTime HoursFromNow(double hours) => DateTime.UtcNow.AddHours(hours);

    /// <summary>
    /// Rewrites one tracked file and dates it: after the build it follows, as an edit is, or before
    /// it, as a stepped clock or a tool that keeps a file's old time leaves one.
    /// </summary>
    private static async Task EditAsync(
        TempDirectory temp,
        string relativePath,
        string content,
        DateTime dated,
        CancellationToken cancellationToken)
    {
        var path = Path.Combine(temp.Path, relativePath.Replace('/', Path.DirectorySeparatorChar));

        await File.WriteAllTextAsync(path, content, cancellationToken);
        File.SetLastWriteTimeUtc(path, dated);
    }

    /// <summary>
    /// Writes a file into the build directory, dated as whatever wrote it left it: a phase compiling it,
    /// or something run after the build.
    /// </summary>
    private static void WriteBuilt(BuildRequest request, TempDirectory temp, string relativePath, DateTime dated)
    {
        var path = Path.Combine(request.Variant.DirectoryUnder(temp.Path), relativePath.Replace('/', Path.DirectorySeparatorChar));

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "compiled");
        File.SetLastWriteTimeUtc(path, dated);
    }

    /// <summary>
    /// A build stopped as its build phase starts, as its caller's time limit stops one: it leaves the record
    /// it began with, and no newest file.
    /// </summary>
    private static async Task StopPartWayAsync(HarnessFactory factory, BuildRequest request, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Service(factory, exitCode: 0, phases: new ScriptedPhases(building: limit.Cancel)).BuildAsync(Config(), request, limit.Token));
    }

    /// <summary>
    /// Writes what CMake 4.3 leaves in a build directory it identified a C++ compiler for: the index of
    /// its answer, naming the version, and its record of identifying the compiler at
    /// <paramref name="program"/> as <paramref name="id"/> <paramref name="version"/> - both empty, as CMake
    /// records a compiler it could not identify.
    /// </summary>
    private static void IdentifiedAs(BuildRequest request, TempDirectory temp, string program, string version, string id = "MSVC")
    {
        var build = request.Variant.DirectoryUnder(temp.Path);
        var reply = Path.Combine(build, ".cmake", "api", "v1", "reply", "index-2026-09-23T08-00-00-0000.json");
        var record = Path.Combine(build, "CMakeFiles", "4.3.0", "CMakeCXXCompiler.cmake");

        Directory.CreateDirectory(Path.GetDirectoryName(reply)!);
        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        File.WriteAllText(reply, """{ "cmake": { "version": { "string": "4.3.0" } }, "reply": {} }""");
        File.WriteAllText(record, $"""
            set(CMAKE_CXX_COMPILER "{program}")
            set(CMAKE_CXX_COMPILER_ARG1 "")
            set(CMAKE_CXX_COMPILER_ID "{id}")
            set(CMAKE_CXX_COMPILER_VERSION "{version}")
            set(CMAKE_CXX_COMPILER_FRONTEND_VARIANT "{id}")
            """);
    }

    /// <summary>
    /// A heavy leg's build that leaves less room than its floor on the filesystem it fills is stopped - the room read again
    /// every 15 seconds while it builds - its verdict stopped, saying what was free and what the floor keeps, and what it
    /// built left for clean: a consumer's leg filled a 47 GiB disk to 79 MiB under two other legs, and died there.
    /// </summary>
    [Fact]
    public async Task AHeavyLegsBuild_ThatLeavesLessRoomThanItsFloor_IsStopped_AndWhatItBuiltLeftForClean()
    {
        using var temp = new TempDirectory();
        using var tick = new SemaphoreSlim(0);
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var rooms = new Rooms(factory.FileSystem);
        var waited = new List<TimeSpan>();
        var service = await FlooredAsync(
            temp,
            factory,
            rooms,
            new UntilStopped(() =>
            {
                rooms.Space = _ => new DiskSpace(1L << 30, 200L << 30, "/data");
                tick.Release();
            }),
            (wait, cancel) =>
            {
                lock (waited)
                {
                    waited.Add(wait);
                }

                return tick.WaitAsync(cancel);
            },
            token);
        var request = Request(temp, [App]) with { Floor = RoomFloor.Of(Leg, 2L << 30) };

        var result = await service.BuildAsync(Config(), request, token);

        Assert.Equal(
            (LegVerdict.Stopped,
                "stopped with 1 GiB free on '/data', under the 2 GiB admission.minFreeGiB keeps free for every leg there; what it "
                + $"built is left for 'dssharness clean --legs {Leg}'"),
            (result.Verdict.Verdict, result.Verdict.Detail));
        Assert.NotEmpty(waited);
        Assert.All(waited, wait => Assert.Equal(TimeSpan.FromSeconds(15), wait));
        Assert.True(File.Exists(RecordOf(request, temp)));
    }

    /// <summary>
    /// A build that fails while a filesystem it fills stands under its floor - filled between two readings, faster than the
    /// next came - failed for want of room, which says nothing about the code: it is stopped, as that reading would have
    /// stopped it, naming its leg as what cleans it though it builds as a sweep's worker does. One that fails with room to
    /// spare failed.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABuildThatFailsUnderItsFloor_IsStopped_ForWantOfRoom(bool full)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var rooms = new Rooms(factory.FileSystem);
        var service = await FlooredAsync(
            temp,
            factory,
            rooms,
            new FailingAfter(() => rooms.Space = _ => new DiskSpace(full ? 1L << 30 : 100L << 30, 200L << 30, "/data")),
            (_, cancel) => Task.Delay(Timeout.Infinite, cancel),
            token);
        var request = Request(temp, [App]) with { Leg = $"{Leg}/workers/1", Floor = RoomFloor.Of(Leg, 2L << 30) };

        var result = await service.BuildAsync(Config(), request, token);

        Assert.Equal(full ? LegVerdict.Stopped : LegVerdict.Failed, result.Verdict.Verdict);

        if (full)
        {
            Assert.Equal(
                "stopped with 1 GiB free on '/data', under the 2 GiB admission.minFreeGiB keeps free for every leg there; what it built is left for "
                + $"'dssharness clean --legs {Leg}'",
                result.Verdict.Detail);
        }
    }

    /// <summary>
    /// Every filesystem a build fills is held to its floor, not only its build directory's - the drive a WSL distribution's
    /// disk grows on, above all - and the one under it is named as what it is.
    /// </summary>
    [Fact]
    public async Task EachFilesystemABuildFills_IsHeldToItsFloor_AndTheOneUnderItNamedAsWhatItIs()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var rooms = new Rooms(factory.FileSystem)
        {
            Space = path => path == "/mnt/c"
                ? new DiskSpace(1L << 30, 200L << 30, "/mnt/c")
                : new DiskSpace(100L << 30, 200L << 30, "/data"),
        };
        var service = await FlooredAsync(temp, factory, rooms, new UntilStopped(() => { }), (_, cancel) => Task.Delay(Timeout.Infinite, cancel), token);
        var request = Request(temp, [App]) with { Floor = RoomFloor.Beside(Leg, 2L << 30, "/mnt/c", ", where WSL keeps its disk") };

        var result = await service.BuildAsync(Config(), request, token);

        Assert.Equal(LegVerdict.Stopped, result.Verdict.Verdict);
        Assert.StartsWith("stopped with 1 GiB free on '/mnt/c', where WSL keeps its disk, under the 2 GiB", result.Verdict.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A room that cannot be read stops no build: it is said once, with why, however often it is read again, and the build
    /// goes on - as a leg is admitted without a room it could not read.
    /// </summary>
    [Fact]
    public async Task ARoomThatCannotBeRead_IsSaidOnce_AndStopsNoBuild()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var rooms = new Rooms(factory.FileSystem) { Space = _ => throw new IOException("The volume went away.") };
        var service = await FlooredAsync(temp, factory, rooms, new ReadThrice(rooms), (_, cancel) => Task.Delay(1, cancel), token);
        var request = Request(temp, [App]) with { Floor = RoomFloor.Of(Leg, 2L << 30) };

        var result = await service.BuildAsync(Config(), request, token);
        var line = $"{Leg}: the room on '{request.Variant.DirectoryUnder(temp.Path)}' could not be read, so the build is not stopped for want of it: The volume went away";

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.True(rooms.Asked.Count >= 3, $"the room was read {rooms.Asked.Count} time(s)");
        Assert.Single(factory.StandardError.ToString().Split('\n'), said => said.Contains(line, StringComparison.Ordinal));
    }

    /// <summary>A filesystem the floor cannot watch is said as the build starts, with why, and the build goes on.</summary>
    [Fact]
    public async Task AFilesystemTheFloorCannotWatch_IsSaidAsTheBuildStarts()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var service = await FlooredAsync(temp, factory, new Rooms(factory.FileSystem), new QuietRunner(0), (_, cancel) => Task.Delay(Timeout.Infinite, cancel), token);
        var request = Request(temp, [App]) with { Floor = RoomFloor.Unwatching(Leg, 2L << 30, "the drive where WSL keeps its disk is mounted nowhere here") };

        Assert.Equal(LegVerdict.Passed, (await service.BuildAsync(Config(), request, token)).Verdict.Verdict);
        Assert.Contains($"{Leg}: the drive where WSL keeps its disk is mounted nowhere here", factory.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A write that fails while a filesystem the build fills stands under its floor - its phase's log, filled faster than the
    /// next reading came - failed for want of room: the build is stopped, as that reading would have stopped it, and a
    /// record of what it built it has no room to write is said, the one it wrote as it began standing - never a failure
    /// that ends every leg of its run. With room to spare, such a failure is what it is.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWriteThatFailsUnderItsFloor_StopsTheBuild_ForWantOfRoom(bool full)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var rooms = new Rooms(factory.FileSystem);
        var service = await FlooredAsync(
            temp,
            factory,
            rooms,
            new UnwrittenAfter(() =>
            {
                rooms.Space = _ => new DiskSpace(full ? 1L << 30 : 100L << 30, 200L << 30, "/data");
                rooms.Full = full;
            }),
            (_, cancel) => Task.Delay(Timeout.Infinite, cancel),
            token);
        var request = Request(temp, [App]) with { Floor = RoomFloor.Of(Leg, 2L << 30) };

        if (!full)
        {
            Assert.Equal(Unwritten, (await Assert.ThrowsAsync<IOException>(() => service.BuildAsync(Config(), request, token))).Message);

            return;
        }

        var result = await service.BuildAsync(Config(), request, token);

        Assert.Equal(LegVerdict.Stopped, result.Verdict.Verdict);
        Assert.StartsWith("stopped with 1 GiB free on '/data', under the 2 GiB admission.minFreeGiB", result.Verdict.Detail, StringComparison.Ordinal);
        Assert.Contains(
            $"{Leg}: the record of what it built could not be written with this little room, so the one it wrote as it began stands: "
            + Unwritten.TrimEnd('.'),
            factory.StandardError.ToString(),
            StringComparison.Ordinal);
        Assert.True(File.Exists(RecordOf(request, temp)));
    }

    /// <summary>
    /// A build that starts under its floor writes nothing - not its record, which would say its directory was built from a
    /// tree no phase of it read, and not on a disk with no room for it - and is stopped before its first phase.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABuildUnderItsFloorAsItStarts_WritesNothing_AndIsStopped(bool full)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var rooms = new Rooms(factory.FileSystem) { Space = _ => new DiskSpace(1L << 30, 200L << 30, "/data"), Full = full };
        var phases = new CountingRunner();
        var service = await FlooredAsync(temp, factory, rooms, phases, (_, cancel) => Task.Delay(Timeout.Infinite, cancel), token);
        var request = Request(temp, [App]) with { Floor = RoomFloor.Of(Leg, 2L << 30) };

        var result = await service.BuildAsync(Config(), request, token);

        Assert.Equal(LegVerdict.Stopped, result.Verdict.Verdict);
        Assert.StartsWith("stopped with 1 GiB free on '/data'", result.Verdict.Detail, StringComparison.Ordinal);
        Assert.Equal(0, phases.Started);
        Assert.False(File.Exists(RecordOf(request, temp)));
    }

    /// <summary>
    /// A build whose first write finds no room - the disk filled between the room's first reading and its record - is
    /// stopped as one under its floor from the start is, writing nothing and running no phase.
    /// </summary>
    [Fact]
    public async Task ABuildWhoseFirstWriteFindsNoRoom_IsStopped_WritingNothing()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var read = 0;
        var rooms = new Rooms(factory.FileSystem)
        {
            Space = _ => new DiskSpace(Interlocked.Increment(ref read) == 1 ? 100L << 30 : 1L << 30, 200L << 30, "/data"),
            Full = true,
        };
        var phases = new CountingRunner();
        var service = await FlooredAsync(temp, factory, rooms, phases, (_, cancel) => Task.Delay(Timeout.Infinite, cancel), token);
        var request = Request(temp, [App]) with { Floor = RoomFloor.Of(Leg, 2L << 30) };

        var result = await service.BuildAsync(Config(), request, token);

        Assert.Equal(LegVerdict.Stopped, result.Verdict.Verdict);
        Assert.StartsWith("stopped with 1 GiB free on '/data'", result.Verdict.Detail, StringComparison.Ordinal);
        Assert.Equal(0, phases.Started);
        Assert.False(File.Exists(RecordOf(request, temp)));
    }

    /// <summary>
    /// A phase that spanned a clock step is marked in the build's record at once; a mark with no room left to write it, on a
    /// filesystem under its floor, stops the build for want of room, as any write of its own failing then does.
    /// </summary>
    [Fact]
    public async Task AClockStepsMarkWithNoRoomLeftForIt_StopsTheBuild_ForWantOfRoom()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var rooms = new Rooms(factory.FileSystem);
        var clock = new SteppingClock();
        var service = await FlooredAsync(
            temp,
            factory,
            rooms,
            new PassingAfter(() =>
            {
                clock.Step(TimeSpan.FromSeconds(25));
                rooms.Space = _ => new DiskSpace(1L << 30, 200L << 30, "/data");
                rooms.Full = true;
            }),
            (_, cancel) => Task.Delay(Timeout.Infinite, cancel),
            token,
            clock);
        var request = Request(temp, [App]) with { Floor = RoomFloor.Of(Leg, 2L << 30) };

        var result = await service.BuildAsync(Config(), request, token);

        Assert.Equal(LegVerdict.Stopped, result.Verdict.Verdict);
        Assert.Contains(result.Phases, phase => phase.ClockStepped);
        Assert.StartsWith("stopped with 1 GiB free on '/data'", result.Verdict.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A filesystem with exactly as much room as the floor keeps is not under it: the floor is the least room a build
    /// leaves, and leaving that much stops nothing.
    /// </summary>
    [Fact]
    public async Task ARoomExactlyAtItsFloor_StopsNothing()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var rooms = new Rooms(factory.FileSystem) { Space = _ => new DiskSpace(2L << 30, 200L << 30, "/data") };
        var service = await FlooredAsync(temp, factory, rooms, new ReadThrice(rooms), (_, cancel) => Task.Delay(1, cancel), token);
        var request = Request(temp, [App]) with { Floor = RoomFloor.Of(Leg, 2L << 30) };

        Assert.Equal(LegVerdict.Passed, (await service.BuildAsync(Config(), request, token)).Verdict.Verdict);
        Assert.True(rooms.Asked.Count >= 3, $"the room was read {rooms.Asked.Count} time(s)");
    }

    /// <summary>
    /// A build its caller stops while its floor stops it too is its caller's to have stopped: the stop is raised, as any
    /// stop asked for is, never reported as a build stopped for want of room - whether or not anything the build closes as
    /// it ends asks after the stop again, as reading its inputs a last time does where it watched any.
    /// </summary>
    [Theory]
    [InlineData("src.cs")]
    [InlineData("notes.txt")]
    public async Task ACallersStop_WhileTheFloorStopsTheBuild_IsTheCallers(string tracked)
    {
        using var temp = new TempDirectory();
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var tick = new SemaphoreSlim(0);
        var factory = new HarnessFactory();
        var rooms = new Rooms(factory.FileSystem);
        var service = await FlooredAsync(
            temp,
            factory,
            rooms,
            new StoppedTwice(
                () =>
                {
                    rooms.Space = _ => new DiskSpace(1L << 30, 200L << 30, "/data");
                    tick.Release();
                },
                caller.Cancel),
            (_, cancel) => tick.WaitAsync(cancel),
            TestContext.Current.CancellationToken,
            tracked: tracked);
        var request = Request(temp, [App]) with { Floor = RoomFloor.Of(Leg, 2L << 30) };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.BuildAsync(Config(), request, caller.Token));
    }

    /// <summary>A build with no floor - a light leg, or one whose machine declares no admission - never reads the room.</summary>
    [Fact]
    public async Task ABuildWithNoFloor_NeverReadsTheRoom()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var rooms = new Rooms(factory.FileSystem);
        var service = await FlooredAsync(temp, factory, rooms, new QuietRunner(0), (_, cancel) => Task.Delay(Timeout.Infinite, cancel), token);

        Assert.Equal(LegVerdict.Passed, (await service.BuildAsync(Config(), Request(temp, [App]), token)).Verdict.Verdict);
        Assert.Empty(rooms.Asked);
    }

    /// <summary>
    /// A service over a tracked tree in <paramref name="temp"/>, its phases run by <paramref name="phases"/> - each leaving
    /// the app a build makes - its room read through <paramref name="rooms"/>, and each wait between readings of it as
    /// <paramref name="wait"/> waits. The tree tracks one file, <paramref name="tracked"/>: a source the build reads,
    /// unless a test says otherwise.
    /// </summary>
    private static async Task<BuildService> FlooredAsync(
        TempDirectory temp,
        HarnessFactory factory,
        Rooms rooms,
        IProcessRunner phases,
        Func<TimeSpan, CancellationToken, Task> wait,
        CancellationToken cancellationToken,
        TimeProvider? wallClock = null,
        string tracked = "src.cs")
    {
        await factory.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        await File.WriteAllTextAsync(temp.Combine(tracked), "class App;" + Environment.NewLine, cancellationToken);
        await factory.CommitAllAsync(temp.Path, "initial", cancellationToken);

        return Service(factory, 0, phases: phases, fileSystem: rooms, wallClock: wallClock, floorWait: wait);
    }

    /// <summary>What a write says where its disk has no room left.</summary>
    private const string Unwritten = "There is not enough space on the disk.";

    /// <summary>
    /// A file system whose room is what <see cref="Space"/> says of each path, every path asked about kept in order, and
    /// whose every write fails once it is <see cref="Full"/>.
    /// </summary>
    private sealed class Rooms(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>The room at a path: plenty on '/data', where a test says nothing.</summary>
        public Func<string, DiskSpace> Space { get; set; } = _ => new DiskSpace(100L << 30, 200L << 30, "/data");

        /// <summary>Whether a write fails, as one does on a disk with no room left.</summary>
        public bool Full { get; set; }

        /// <summary>Every path whose room was asked about, in order.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<string> Asked { get; } = new();

        public override DiskSpace SpaceAt(string path)
        {
            Asked.Enqueue(path);

            return Space(path);
        }

        public override void WriteAtomic(string path, Action<Stream> write)
        {
            if (Full)
            {
                throw new IOException(Unwritten);
            }

            base.WriteAtomic(path, write);
        }
    }

    /// <summary>The record a build leaves beside itself, which the next build reads.</summary>
    private static string RecordOf(BuildRequest request, TempDirectory temp)
        => Path.Combine(request.Variant.DirectoryUnder(temp.Path), ".harness-build");

    /// <summary>
    /// A service whose tree git can be asked about. A build reads the tree while it runs, so a tree
    /// nothing can list is a build nobody watched, and the leg is unmeasured rather than passed —
    /// the same rule the test verb has always applied. Every build here needs a repository for that
    /// reason and not because these tests are about git.
    /// </summary>
    private static async Task<BuildService> TrackedAsync(
        TempDirectory temp,
        CancellationToken cancellationToken,
        int exitCode = 0,
        IReadOnlyList<string>? leaves = null)
        => (await TrackedWithFactoryAsync(temp, cancellationToken, exitCode, leaves)).Service;

    /// <summary>The same, with the factory, for a test that reads what the build said.</summary>
    private static async Task<(BuildService Service, HarnessFactory Factory)> TrackedWithFactoryAsync(
        TempDirectory temp,
        CancellationToken cancellationToken,
        int exitCode = 0,
        IReadOnlyList<string>? leaves = null,
        IProcessRunner? deadOutputs = null)
    {
        var factory = new HarnessFactory();

        await factory.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        // A source the project's own type reads, so the guards are actually on in these tests: a
        // tree tracking nothing this build reads has nothing to watch and would exercise none of it.
        await File.WriteAllTextAsync(temp.Combine("src.cs"), "class App;" + Environment.NewLine, cancellationToken);
        await factory.CommitAllAsync(temp.Path, "initial", cancellationToken);

        return (Service(factory, exitCode, leaves: leaves, deadOutputs: deadOutputs), factory);
    }

    /// <summary>
    /// A compiler a survey found off the PATH is the one the build starts, from the directory
    /// appended to it, so that is the file the directory is held to: one configured with a gcc
    /// elsewhere is refused, though the names match.
    /// </summary>
    [Fact]
    public async Task ACompilerFoundInAProgramDirectory_IsTheOneTheDirectoryIsHeldTo()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (factory, tracked) = await TrackedTreeAsync(temp, cancellationToken);

        temp.WriteProgram(ToolchainDirectory, "gcc");
        var elsewhere = temp.WriteProgram("elsewhere-bin", "gcc");
        Directory.CreateDirectory(temp.Combine("empty-path"));

        var request = tracked with
        {
            HostEnvironment = new Dictionary<string, string> { ["CC"] = "gcc", ["PATH"] = temp.Combine("empty-path") },
            ProgramDirectories = ProgramDirectories.After([temp.Combine(ToolchainDirectory)]),
        };

        var buildDirectory = request.Variant.DirectoryUnder(temp.Path);
        Directory.CreateDirectory(buildDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(buildDirectory, BuildDirectoryGuard.CMakeCacheFileName),
            $"CMAKE_HOME_DIRECTORY:INTERNAL={temp.Path.Replace('\\', '/')}\nCMAKE_C_COMPILER:FILEPATH={elsewhere.Replace('\\', '/')}\n",
            cancellationToken);

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Service(factory, exitCode: 0).BuildAsync(Config(), request, cancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains($"which starts '{temp.Combine(ToolchainDirectory, OperatingSystem.IsWindows() ? "gcc.exe" : "gcc")}' now", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every configure is asked which compilers it resolved, and the build names what it answered:
    /// the compilers the leg's verdict came from, whatever that verdict is.
    /// </summary>
    [Fact]
    public async Task TheBuild_AsksCMakeWhichCompilersItResolved_AndNamesThem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (factory, request) = await TrackedTreeAsync(temp, cancellationToken);
        var configure = new ConfiguringRunner("GNU", "13.2.0");

        var result = await Service(factory, exitCode: 0, phases: configure).BuildAsync(Config(), request, cancellationToken);

        Assert.True(configure.Asked, "configure ran without the query that makes CMake answer");
        Assert.Equal([new CompilerFact("C", "GNU", "13.2.0"), new CompilerFact("CXX", "GNU", "13.2.0")], result.Compilers);
    }

    /// <summary>
    /// A compiler CMake configured the build with that contradicts the toolchain's compilerId fails
    /// the leg before anything is built with it, naming both.
    /// </summary>
    [Fact]
    public async Task ACompilerContradictingTheToolchain_FailsTheLeg_BeforeAnythingIsBuilt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (factory, request) = await TrackedTreeAsync(temp, cancellationToken);
        var configure = new ConfiguringRunner("GNU", "13.2.0");

        var result = await Service(factory, exitCode: 0, phases: configure).BuildAsync(Declaring(("C", "MSVC"), ("CXX", "MSVC")), request, cancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.Contains(
            "CMake configured this build with another compiler than toolchain 'gcc' declares: C with GNU 13.2.0, not MSVC; CXX with GNU 13.2.0, not MSVC",
            result.Verdict.Detail,
            StringComparison.Ordinal);
        Assert.DoesNotContain(configure.Started, arguments => arguments.Contains("--build"));
        Assert.NotEmpty(result.Compilers);
    }

    /// <summary>
    /// A declared compiler CMake named nothing for is a fact nothing established, never a pass: the
    /// leg is unwitnessed, naming the language and why CMake said nothing.
    /// </summary>
    [Fact]
    public async Task ADeclaredCompilerCMakeNamedNothingFor_IsUnwitnessed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (factory, request) = await TrackedTreeAsync(temp, cancellationToken);

        var result = await Service(factory, exitCode: 0).BuildAsync(Declaring(("C", "GNU")), request, cancellationToken);

        Assert.Equal(LegVerdict.Unwitnessed, result.Verdict.Verdict);
        Assert.Contains(
            "toolchain 'gcc' declares the compiler for C, and CMake named none for it: this configure wrote no file API answer",
            result.Verdict.Detail,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A configure that fails names no compiler an earlier configure resolved. CMake leaves that answer
    /// where it was and writes an error index of its own; read as the newest answer, the earlier one
    /// named a leg whose compiler had changed by the compiler before it.
    /// </summary>
    [Fact]
    public async Task AFailedConfigure_NamesNoCompilerAnEarlierConfigureResolved()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (factory, request) = await TrackedTreeAsync(temp, cancellationToken);

        var first = await Service(factory, exitCode: 0, phases: new ConfiguringRunner("GNU", "13.2.0")).BuildAsync(Config(), request, cancellationToken);
        var failed = await Service(factory, exitCode: 1, phases: new ConfiguringRunner("Clang", "17.0.6", exitCode: 1))
            .BuildAsync(Declaring(("C", "Clang")), request, cancellationToken);

        Assert.NotEmpty(first.Compilers);
        Assert.Equal(LegVerdict.Failed, failed.Verdict.Verdict);
        Assert.Empty(failed.Compilers);
    }

    /// <summary>
    /// A build asked to unset cache entries first removes them before it sets its own, in the one configure: what an
    /// earlier configure of the directory was given, and this one is not, is the project's own default again, never
    /// what the cache still held. A build asked to unset nothing removes none.
    /// </summary>
    [Fact]
    public async Task ABuildAskedToUnsetCacheEntriesFirst_RemovesThemBeforeItSetsItsOwn()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (factory, request) = await TrackedTreeAsync(temp, cancellationToken);
        var runner = new ConfiguringRunner("GNU", "13.2.0");
        var asked = request with
        {
            Project = request.Project.WithCacheVarsBeneath(new Dictionary<string, string> { ["FETCHCONTENT_SOURCE_DIR_JSON"] = "/w/json" }),
            UnsetFirst = ["FETCHCONTENT_SOURCE_DIR_*", "FETCHCONTENT_FULLY_DISCONNECTED"],
        };

        await Service(factory, exitCode: 0, phases: runner).BuildAsync(Config(), asked, cancellationToken);

        var configure = runner.Started.Single(arguments => arguments is ["-S", ..]).ToList();

        Assert.Equal(["-UFETCHCONTENT_SOURCE_DIR_*", "-UFETCHCONTENT_FULLY_DISCONNECTED"], configure.Where(argument => argument.StartsWith("-U", StringComparison.Ordinal)));
        Assert.Contains("-DFETCHCONTENT_SOURCE_DIR_JSON=/w/json", configure);
        Assert.True(
            configure.FindLastIndex(argument => argument.StartsWith("-U", StringComparison.Ordinal)) < configure.FindIndex(argument => argument.StartsWith("-D", StringComparison.Ordinal)),
            string.Join(' ', configure));

        var plain = new ConfiguringRunner("GNU", "13.2.0");

        await Service(factory, exitCode: 0, phases: plain).BuildAsync(Config(), request, cancellationToken);

        Assert.DoesNotContain(plain.Started.Single(arguments => arguments is ["-S", ..]), argument => argument.StartsWith("-U", StringComparison.Ordinal));
    }

    /// <summary>The compiler the toolchain declares, as CMake spells it or not, passes the build through.</summary>
    [Fact]
    public async Task TheDeclaredCompiler_PassesTheBuildThrough()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (factory, request) = await TrackedTreeAsync(temp, cancellationToken);

        var result = await Service(factory, exitCode: 0, phases: new ConfiguringRunner("GNU", "13.2.0"))
            .BuildAsync(Declaring(("C", "gnu"), ("CXX", "GNU")), request, cancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
    }

    /// <summary>
    /// A language only a subproject enables - C, where a C++ project's dependency declares it in a <c>project()</c> of its
    /// own - is held to the toolchain as the others are, and passes where its compiler is the one declared: in a build whose
    /// phase spanned a clock step, and in the one after, rebuilt from clean for it. CMake's answer names that compiler's path
    /// and no id, and its record of identifying it, dated after the answer, names the same compiler. Told apart by when each
    /// was written, the record was taken for a later configure's, and a consumer's leg rebuilt after a step was unwitnessed.
    /// </summary>
    [Fact]
    public async Task ALanguageOnlyASubprojectEnables_PassesAfterAClockStep_ThoughItsRecordIsDatedAfterTheAnswer()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (factory, request) = await TrackedTreeAsync(temp, cancellationToken);
        var gcc = temp.WriteFile(Path.Combine(ToolchainDirectory, "gcc"), "a compiler").Replace('\\', '/');
        var clock = new SteppingClock();
        var declared = Declaring(("C", "GNU"), ("CXX", "GNU"));

        // The compiler there now is the one CMake identified, so nothing but the step starts the next build from clean.
        var gnu = new VersionAnswering("_MSC_VER _MSC_FULL_VER _MSC_BUILD", gnu: "13 __GNUG__ 2 0");

        var stepped = await Service(
                factory,
                exitCode: 0,
                phases: new ConfiguringRunner("GNU", "13.2.0", onlyASubprojectEnablesC: gcc, building: () => clock.Step(TimeSpan.FromSeconds(25))),
                wallClock: clock,
                compilers: gnu)
            .BuildAsync(declared, request, cancellationToken);
        var again = await Service(factory, exitCode: 0, phases: new ConfiguringRunner("GNU", "13.2.0", onlyASubprojectEnablesC: gcc), compilers: gnu)
            .BuildAsync(declared, request, cancellationToken);

        Assert.Contains(stepped.Phases, phase => phase.ClockStepped);
        Assert.StartsWith("a clock step: the previous build's 'build' phase spanned one", again.RebuiltFromClean, StringComparison.Ordinal);

        foreach (var result in new[] { stepped, again })
        {
            Assert.True(result.Verdict.Verdict == LegVerdict.Passed, result.Verdict.Detail);
            Assert.Equal([new CompilerFact("C", "GNU", "13.2.0"), new CompilerFact("CXX", "GNU", "13.2.0")], result.Compilers);
        }
    }

    /// <summary>A configuration whose gcc toolchain declares <paramref name="ids"/> as its compilerId.</summary>
    private static HarnessConfig Declaring(params (string Language, string Id)[] ids)
    {
        var config = Config();
        var toolchain = new ToolchainConfig { Env = { ["CC"] = "gcc" } };

        foreach (var (language, id) in ids)
        {
            toolchain.CompilerId[language] = id;
        }

        config.Toolchains["gcc"] = toolchain;

        return config;
    }

    /// <summary>
    /// A CMake that answers the file API query on configure, as CMake 4.3 does, with
    /// <paramref name="id"/> for C and C++ - or, where it fails with <paramref name="exitCode"/>, with
    /// the error index CMake 4.3 writes in its place - and every other phase starts nothing but
    /// <paramref name="building"/>, as the build phase starts.
    /// </summary>
    /// <remarks>
    /// Given <paramref name="onlyASubprojectEnablesC"/>, it answers for a C++ project whose C only a subproject's own
    /// <c>project()</c> enables: C with that compiler's path and no id, and CMake's record of identifying it, naming the same
    /// compiler, dated 24 seconds after the answer - as a clock that stepped forward for a moment dated one on a consumer's
    /// WSL host.
    /// </remarks>
    private sealed class ConfiguringRunner(string id, string version, int exitCode = 0, string? onlyASubprojectEnablesC = null, Action? building = null) : IProcessRunner
    {
        /// <summary>The CMake version a subproject's answer names, under which its record of identifying C is kept.</summary>
        private const string CMakeVersion = "4.3.2";

        /// <summary>How many answers every configure so far wrote, which names each one, as CMake's moment of writing does.</summary>
        private static int _written;

        private readonly List<IReadOnlyList<string>> _started = [];

        /// <summary>The arguments of every phase started, in order.</summary>
        public IReadOnlyList<IReadOnlyList<string>> Started => _started;

        /// <summary>Whether configure found the query in its build directory when it ran.</summary>
        public bool Asked { get; private set; }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            _started.Add(request.Arguments);

            if (request.Arguments is ["--build", ..])
            {
                building?.Invoke();
            }

            if (request.Arguments is ["-S", _, "-B", var build, ..])
            {
                Asked = File.Exists(Path.Combine(build, ".cmake", "api", "v1", "query", "toolchains-v1"));

                var replies = Path.Combine(build, ".cmake", "api", "v1", "reply");
                var moment = $"2026-09-19T16-16-05-{Interlocked.Increment(ref _written):D4}";
                Directory.CreateDirectory(replies);

                if (exitCode != 0)
                {
                    File.WriteAllText(
                        Path.Combine(replies, $"error-{moment}.json"),
                        """{ "reply": { "toolchains-v1": { "error": "no buildsystem generated" } } }""");
                }
                else if (onlyASubprojectEnablesC is { } c)
                {
                    var index = Path.Combine(replies, $"index-{moment}.json");
                    var record = Path.Combine(build, "CMakeFiles", CMakeVersion, "CMakeCCompiler.cmake");

                    File.WriteAllText(
                        index,
                        $$"""{ "cmake": { "version": { "string": "{{CMakeVersion}}" } }, "reply": { "toolchains-v1": { "jsonFile": "toolchains-v1-{{moment}}.json" } } }""");
                    File.WriteAllText(
                        Path.Combine(replies, $"toolchains-v1-{moment}.json"),
                        $$"""{ "toolchains": [ { "language": "C", "compiler": { "path": "{{c}}" } }, { "language": "CXX", "compiler": { "id": "{{id}}", "version": "{{version}}" } } ] }""");
                    Directory.CreateDirectory(Path.GetDirectoryName(record)!);
                    File.WriteAllText(record, $"set(CMAKE_C_COMPILER \"{c}\")\nset(CMAKE_C_COMPILER_ID \"{id}\")\nset(CMAKE_C_COMPILER_VERSION \"{version}\")\n");
                    File.SetLastWriteTimeUtc(record, File.GetLastWriteTimeUtc(index).AddSeconds(24));
                }
                else
                {
                    File.WriteAllText(
                        Path.Combine(replies, $"index-{moment}.json"),
                        $$"""{ "reply": { "toolchains-v1": { "jsonFile": "toolchains-v1-{{moment}}.json" } } }""");
                    File.WriteAllText(
                        Path.Combine(replies, $"toolchains-v1-{moment}.json"),
                        $$"""{ "toolchains": [ { "language": "C", "compiler": { "id": "{{id}}", "version": "{{version}}" } }, { "language": "CXX", "compiler": { "id": "{{id}}", "version": "{{version}}" } } ] }""");
                }
            }

            return Task.FromResult(new ProcessResult(exitCode, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public string? FindExecutable(string command) => command;
    }

    /// <summary>Where a test puts the compilers its build's PATH names, outside anything the build reads.</summary>
    private const string ToolchainDirectory = "toolchain-bin";

    /// <summary>What a tracked tree's project declares its build produces, and what a build leaves unless told otherwise.</summary>
    private const string App = "bin/app";

    /// <summary>
    /// A build service over <paramref name="factory"/>, whose phases exit with
    /// <paramref name="exitCode"/> unless another runner is given, and whose build phase leaves
    /// <paramref name="leaves"/> - <see cref="App"/> unless told otherwise - below the directory it
    /// builds; <paramref name="fileSystem"/> is what the service and its fingerprints read the tree and
    /// the build directory through, <paramref name="wallClock"/> the clock its phases are timed against,
    /// <paramref name="compilers"/> what answers a compiler asked its version, and
    /// <paramref name="processTable"/> the machine its guards find - a quiet one unless told otherwise.
    /// </summary>
    /// <remarks>
    /// The phases are timed against a clock that steps only when a test steps it, never this machine's
    /// own. Every test here but the two about a step is about some other reason to start a build
    /// directory from clean, and on a host whose wall clock steps - WSL's stepped back 24.8 seconds and
    /// forward again every five - a phase is recorded as having spanned a step, which starts the next
    /// build from clean for that reason and tells the test nothing about the one it is checking.
    /// </remarks>
    private static BuildService Service(
        HarnessFactory factory,
        int exitCode,
        IProcessRunner? dependencies = null,
        IProcessRunner? phases = null,
        IProcessTable? processTable = null,
        IFileSystem? fileSystem = null,
        TimeProvider? wallClock = null,
        IProcessRunner? compilers = null,
        IReadOnlyList<string>? leaves = null,
        IProcessRunner? deadOutputs = null,
        Func<TimeSpan, CancellationToken, Task>? floorWait = null,
        IWatchKind? watch = null)
        => new(
            new PhaseRunner(new Leaving(phases ?? new QuietRunner(exitCode), leaves ?? [App]), factory.FileSystem, factory.Output, wallClock ?? new SteppingClock()),
            new BuildDirectoryGuard(factory.FileSystem, factory.Platform, factory.FilePermissions),
            new CMakeToolchainReader(factory.FileSystem),
            new NinjaDependencyCheck(dependencies ?? new QuietRunner(exitCode), factory.FileSystem),

            // Asked of its own runner: the dependency check's is counted by tests that ask it alone.
            new NinjaDeadOutputCheck(deadOutputs ?? new QuietRunner(1), factory.FileSystem),
            new CompilerVersionProbe(compilers ?? new QuietRunner(exitCode), fileSystem ?? factory.FileSystem),

            // This machine's own watcher, unless a test says what watches: one that will not start, say.
            watch is null
                ? new InputFingerprint(fileSystem ?? factory.FileSystem, factory.Platform, factory.Output)
                : new InputFingerprint(fileSystem ?? factory.FileSystem, factory.Platform, watch),
            new ProcessSampler(processTable ?? new QuietProcessTable(), factory.Platform, factory.Output),
            factory.GitClient,
            fileSystem ?? factory.FileSystem,
            factory.Output,

            // The same clock its phases are timed against, so which build wrote a file is decided here by a
            // clock that steps only when a test steps it, never by this machine's own.
            wallClock ?? new SteppingClock(),
            floorWait);

    private static HarnessConfig Config() => new()
    {
        Defaults = new HarnessDefaults { StallSeconds = 0 },
    };

    /// <summary>
    /// The same target is not the same file everywhere, and a witness had to be able to say so:
    /// with one flat path per entry, a leg set spanning Windows and POSIX could not name a program
    /// that existed on both, so no build on any of those legs could be witnessed at all.
    /// </summary>
    [Theory]
    [InlineData("windows", "bin/app.exe")]
    [InlineData("linux", "bin/posix-app")]
    [InlineData("macos", "bin/posix-app")]
    public async Task AKeyedOutput_IsLookedForUnderThePlatformTheBuildRanOn(string platformKey, string expected)
    {
        using var temp = new TempDirectory();

        var result = await (await TrackedAsync(temp, TestContext.Current.CancellationToken, leaves: [])).BuildAsync(
            Config(),
            Request(
                temp,
                [Keyed(("windows", "bin/app.exe"), ("all", "bin/posix-app"))],
                platformKey),
            TestContext.Current.CancellationToken);

        // Nothing was produced, so the refusal names the path it looked for — which is the point:
        // the reader has to be able to see which platform's spelling was checked.
        Assert.Equal(LegVerdict.Unwitnessed, result.Verdict.Verdict);
        Assert.Contains(expected, result.Verdict.Detail, StringComparison.Ordinal);

        // And only that platform's spelling: naming both would leave the reader to work out which
        // of them this leg was actually missing. The two stems differ so that this discriminates on
        // every row — 'bin/app' is a prefix of 'bin/app.exe', so it never could.
        Assert.DoesNotContain(
            platformKey == "windows" ? "bin/posix-app" : "bin/app.exe",
            result.Verdict.Detail,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An output that resolves to nothing here is dropped from the list this build is held to. All
    /// of them resolving to nothing passes having looked for no file at all; some of them doing so
    /// passes having checked part of the evidence the file declares, with nothing saying which part
    /// went unchecked. Two things stop a configuration reaching either, and this refuses both
    /// anyway: a green build nobody witnessed is what the whole mechanism exists to prevent.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOutputNamingNoPathForThisPlatform_IsUnwitnessed_NotSilentlyDropped(bool alsoDeclaresOneThatResolves)
    {
        using var temp = new TempDirectory();

        BuildOutput[] outputs = alsoDeclaresOneThatResolves
            ? [Keyed(("windows", "bin/app.exe")), (BuildOutput)"compile_commands.json"]
            : [Keyed(("windows", "bin/app.exe"))];

        // The second entry resolves and is found, so only the unresolved one can decide this.
        var result = await (await TrackedAsync(temp, TestContext.Current.CancellationToken, leaves: ["compile_commands.json"])).BuildAsync(
            Config(),
            Request(temp, outputs, "linux"),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Unwitnessed, result.Verdict.Verdict);
        Assert.Contains("naming no path for 'linux'", result.Verdict.Detail, StringComparison.Ordinal);

        // The entry that went unchecked is named, because which one it was is the first thing to ask.
        Assert.Contains("windows: bin/app.exe", result.Verdict.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APlainOutput_StillAppliesOnEveryPlatform()
    {
        using var temp = new TempDirectory();

        var result = await (await TrackedAsync(temp, TestContext.Current.CancellationToken, leaves: ["compile_commands.json"])).BuildAsync(
            Config(),
            Request(temp, [(BuildOutput)"compile_commands.json"], "macos"),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
    }

    [Fact]
    public async Task AKeyedOutput_IsWitnessed_WhenThePlatformsOwnFileIsThere()
    {
        using var temp = new TempDirectory();

        var result = await (await TrackedAsync(temp, TestContext.Current.CancellationToken, leaves: ["bin/app.exe"])).BuildAsync(
            Config(),
            Request(temp, [Keyed(("windows", "bin/app.exe"), ("all", "bin/app"))], "windows"),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
    }

    /// <summary>
    /// The first build in a copy says it starts from nothing - a copy is expected to keep a warm build, and this one is
    /// cold - and only that first one does: a directory the copy already holds builds on as ever, and a first build in a
    /// tree itself is ordinary, said by nothing.
    /// </summary>
    [Fact]
    public async Task TheFirstBuildInACopy_SaysItStartsFromNothing()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var request = Request(temp, outputs: ["bin/app.dll"]) with { CopyOf = temp.Path };
        var (service, factory) = await TrackedWithFactoryAsync(temp, token, leaves: [Path.Combine("bin", "app.dll")]);

        Assert.Equal(LegVerdict.Passed, (await service.BuildAsync(Config(), request, token)).Verdict.Verdict);
        Assert.Contains($"{request.Leg}: nothing is built in its copy yet, so this build starts from nothing", factory.StandardOutput.ToString(), StringComparison.Ordinal);

        factory.StandardOutput.GetStringBuilder().Clear();

        Assert.Equal(LegVerdict.Passed, (await service.BuildAsync(Config(), request, token)).Verdict.Verdict);
        Assert.DoesNotContain("starts from nothing", factory.StandardOutput.ToString(), StringComparison.Ordinal);

        using var plain = new TempDirectory();
        var inPlace = Request(plain, outputs: ["bin/app.dll"]);
        var (tree, treeFactory) = await TrackedWithFactoryAsync(plain, token, leaves: [Path.Combine("bin", "app.dll")]);

        Assert.Equal(LegVerdict.Passed, (await tree.BuildAsync(Config(), inPlace, token)).Verdict.Verdict);
        Assert.DoesNotContain("starts from nothing", treeFactory.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A build whose directory another tree's leg removed to make room says so as it starts again from nothing - in a copy
    /// in place of the copy's own first-build line - and only once: the note is taken by that build, and one left where a
    /// build has stood again since is dropped unsaid.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ABuildAnotherTreesLegRemoved_SaysSoOnce_AsItStartsFromNothing(bool copy, bool builtSince)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var request = copy ? Request(temp, outputs: ["bin/app.dll"]) with { CopyOf = temp.Path } : Request(temp, outputs: ["bin/app.dll"]);
        var (service, factory) = await TrackedWithFactoryAsync(temp, token, leaves: [Path.Combine("bin", "app.dll")]);
        var buildDirectory = request.Variant.DirectoryUnder(temp.Path);
        var said = "its build directory was removed 2026-11-15 10:02 UTC, to make room for leg 'linux' of worktree o1/xa";

        if (builtSince)
        {
            Assert.Equal(LegVerdict.Passed, (await service.BuildAsync(Config(), request, token)).Verdict.Verdict);
            factory.StandardOutput.GetStringBuilder().Clear();
        }

        Directory.CreateDirectory(Path.GetDirectoryName(buildDirectory)!);
        ReclaimedBuildNote.Write(new PhysicalFileSystem(FilePermissionsFactory.Create()), buildDirectory, said);

        Assert.Equal(LegVerdict.Passed, (await service.BuildAsync(Config(), request, token)).Verdict.Verdict);

        var output = factory.StandardOutput.ToString();

        Assert.Equal(builtSince ? 0 : 1, output.Split("starts from nothing").Length - 1);
        Assert.True(builtSince || output.Contains($"{request.Leg}: {said}, so this build starts from nothing", StringComparison.Ordinal), output);
        Assert.False(File.Exists(ReclaimedBuildNote.PathOf(buildDirectory)));

        factory.StandardOutput.GetStringBuilder().Clear();

        Assert.Equal(LegVerdict.Passed, (await service.BuildAsync(Config(), request, token)).Verdict.Verdict);
        Assert.DoesNotContain("starts from nothing", factory.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    private static BuildRequest Request(TempDirectory temp, IReadOnlyList<string> outputs)
        => Request(temp, [.. outputs.Select(output => (BuildOutput)output)], "windows");

    private static BuildRequest Request(TempDirectory temp, IReadOnlyList<BuildOutput> outputs, string platformKey)
        => new(
            Leg,
            temp.Path,
            new ProjectConfig
            {
                Name = "app",
                Type = "dotnet",
                Path = "src/app",
                BuildOutputs = [.. outputs],
            },
            new VariantKey("x86_64", "msvc", "release", null),
            platformKey,
            Cores: 2,
            RunDirectory: temp.Combine(".harness-config", "runs", "20260916-100000-0a1b2c3d"));

    /// <summary>An entry naming one path per platform.</summary>
    private static BuildOutput Keyed(params (string Platform, string Path)[] paths)
        => BuildOutput.Keyed(paths.Select(entry => new KeyValuePair<string, string>(entry.Platform, entry.Path)));

    /// <summary>
    /// The dependency records are read by the ninja the build ran, as its configuration recorded it:
    /// one only the build's own environment could find is found all the same, and reads the records
    /// the way it wrote them. Looked up by name instead, it was not there, and a green build failed.
    /// </summary>
    [Fact]
    public async Task TheDependencyRecords_AreReadByTheNinjaTheBuildRan()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (factory, request) = await TrackedTreeAsync(temp, cancellationToken);
        var buildDirectory = request.Variant.DirectoryUnder(temp.Path);

        // Whole on the machine that ran the build, written the way CMake writes it.
        var recorded = temp.Combine("toolchain", "bin", "ninja").Replace('\\', '/');

        // Built once, and configured as CMake would have configured it then: the directory is kept for
        // the build that follows, which reads what that configure wrote.
        await BuildOnceAsync(factory, request, cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(buildDirectory, NinjaDependencyCheck.ManifestFileName), string.Empty, cancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(buildDirectory, BuildDirectoryGuard.CMakeCacheFileName),
            $"CMAKE_HOME_DIRECTORY:INTERNAL={temp.Path}\nCMAKE_MAKE_PROGRAM:FILEPATH={recorded}\n",
            cancellationToken);

        var dependencies = new RecordingRunner("app.o: #deps 1, deps mtime 1 (VALID)\n    app.h\n");

        _ = await Service(factory, exitCode: 0, dependencies).BuildAsync(Config(), request, cancellationToken);

        Assert.Equal(recorded, Assert.Single(dependencies.Started).FileName);
    }

    /// <summary>
    /// A host's own environment reaches every phase of the build and the ninja that reads its
    /// records, beneath the variant's: a name only the host sets is the host's, one the toolchain
    /// sets too is the toolchain's, and a compiler cache the host declares is keyed against the leg's
    /// own tree.
    /// </summary>
    [Fact]
    public async Task TheHostsEnvironment_ReachesEveryPhaseAndTheCheck_BeneathTheVariants()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (factory, tracked) = await TrackedTreeAsync(temp, cancellationToken);
        var request = tracked with
        {
            HostEnvironment = new Dictionary<string, string>
            {
                ["RH_HOST"] = "host",
                ["RH_BOTH"] = "host",
                ["CCACHE_DIR"] = temp.Combine("cache"),
            },
        };
        var buildDirectory = request.Variant.DirectoryUnder(temp.Path);

        // Built once, and configured as CMake would have configured it then: the directory is kept for
        // the build that follows, whose dependency records are read.
        await BuildOnceAsync(factory, request, cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(buildDirectory, NinjaDependencyCheck.ManifestFileName), string.Empty, cancellationToken);

        var config = Config();
        config.Toolchains["gcc"] = new ToolchainConfig { Platforms = [PlatformNames.Linux], Env = { ["RH_BOTH"] = "variant" } };

        var phases = new RecordingRunner(string.Empty);
        var dependencies = new RecordingRunner("app.o: #deps 1, deps mtime 1 (VALID)\n    app.h\n");

        _ = await Service(factory, exitCode: 0, dependencies, phases).BuildAsync(config, request, cancellationToken);

        Assert.NotEmpty(phases.Started);
        Assert.Single(dependencies.Started);

        foreach (var started in phases.Started.Concat(dependencies.Started))
        {
            Assert.Equal("host", started.Environment["RH_HOST"]);
            Assert.Equal("variant", started.Environment["RH_BOTH"]);
            Assert.Equal(temp.Path, started.Environment["CCACHE_BASEDIR"]);
        }
    }

    /// <summary>
    /// A compiler the host's env names is the one the build uses wherever the variant names none, so
    /// a directory CMake configured with another is refused, as it is for a variant's compiler -
    /// never reused with the compiler CMake cached, the leg passing on a compiler nobody chose.
    /// </summary>
    [Fact]
    public async Task ADirectoryConfiguredWithAnotherCompilerThanTheHostNames_IsRefused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (factory, tracked) = await TrackedTreeAsync(temp, cancellationToken);
        var request = tracked with { HostEnvironment = new Dictionary<string, string> { ["CC"] = "clang-17" } };
        var buildDirectory = request.Variant.DirectoryUnder(temp.Path);

        Directory.CreateDirectory(buildDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(buildDirectory, BuildDirectoryGuard.CMakeCacheFileName),
            $"CMAKE_HOME_DIRECTORY:INTERNAL={temp.Path.Replace('\\', '/')}\nCMAKE_C_COMPILER:FILEPATH=/usr/bin/gcc\n",
            cancellationToken);

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory, exitCode: 0).BuildAsync(Config(), request, cancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("clang-17", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A compiler the host names with words after it rebuilds the directory it configured: CMake
    /// cached ccache as the compiler and clang as its argument, and the guard reads the value the
    /// same way. Compared whole, 'ccache clang' against '/usr/bin/ccache' refused every rebuild, and
    /// the refusal ended the whole run.
    /// </summary>
    [Fact]
    public async Task ACompilerTheHostNamesWithWordsAfterIt_RebuildsTheDirectoryItConfigured()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (factory, tracked) = await TrackedTreeAsync(temp, cancellationToken);

        // The ccache the build's PATH starts is the one the directory was configured with, so the
        // question is only what was recorded after it.
        var ccache = temp.WriteProgram(ToolchainDirectory, "ccache");
        var request = tracked with
        {
            HostEnvironment = new Dictionary<string, string> { ["CC"] = "ccache clang", ["PATH"] = temp.Combine(ToolchainDirectory) },
        };
        var buildDirectory = request.Variant.DirectoryUnder(temp.Path);

        // Built once, and configured as CMake would have configured it then.
        await BuildOnceAsync(factory, request, cancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(buildDirectory, BuildDirectoryGuard.CMakeCacheFileName),
            $"CMAKE_HOME_DIRECTORY:INTERNAL={temp.Path.Replace('\\', '/')}\nCMAKE_C_COMPILER:FILEPATH={ccache.Replace('\\', '/')}\nCMAKE_C_COMPILER_ARG1:STRING= clang\n",
            cancellationToken);

        var result = await Service(factory, exitCode: 0).BuildAsync(Config(), request, cancellationToken);

        Assert.NotEqual(LegVerdict.Poisoned, result.Verdict.Verdict);
        Assert.Null(result.RebuiltFromClean);
    }

    /// <summary>
    /// A toolchain that gives CMake its compiler as a cache variable builds with that one, whatever
    /// the host's env names, so its directory rebuilds: compared with the host's CC, which CMake never
    /// used, every rebuild was refused.
    /// </summary>
    [Fact]
    public async Task ACompilerGivenAsACacheVariable_RebuildsTheDirectoryItConfigured_WhateverTheHostNames()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (factory, tracked) = await TrackedTreeAsync(temp, cancellationToken);

        // The gcc the build starts is the one the directory was configured with, found where a survey
        // found it: off a PATH that holds none, in the directory appended to it.
        var gcc = temp.WriteProgram(ToolchainDirectory, "gcc");
        Directory.CreateDirectory(temp.Combine("empty-path"));
        var request = tracked with
        {
            HostEnvironment = new Dictionary<string, string> { ["CC"] = "clang", ["PATH"] = temp.Combine("empty-path") },
            ProgramDirectories = ProgramDirectories.After([temp.Combine(ToolchainDirectory)]),
        };
        var buildDirectory = request.Variant.DirectoryUnder(temp.Path);
        var config = Config();
        config.Toolchains["gcc"] = new ToolchainConfig { Platforms = [PlatformNames.Linux], CacheVars = { ["CMAKE_C_COMPILER"] = "gcc" } };

        // Built once, and configured as CMake would have configured it then.
        await Service(factory, exitCode: 0).BuildAsync(config, request, cancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(buildDirectory, BuildDirectoryGuard.CMakeCacheFileName),
            $"CMAKE_HOME_DIRECTORY:INTERNAL={temp.Path.Replace('\\', '/')}\nCMAKE_C_COMPILER:STRING={gcc.Replace('\\', '/')}\n",
            cancellationToken);

        var result = await Service(factory, exitCode: 0).BuildAsync(config, request, cancellationToken);

        Assert.NotEqual(LegVerdict.Poisoned, result.Verdict.Verdict);
        Assert.Null(result.RebuiltFromClean);
    }

    /// <summary>
    /// A relative program the build recorded is read from the build directory, where the check starts,
    /// never from wherever this process began.
    /// </summary>
    [Fact]
    public async Task ARelativeRecordedNinja_IsReadFromTheBuildDirectory()
    {
        using var temp = new TempDirectory();
        var buildDirectory = temp.Combine("build", "x86_64-gcc-debug");
        Directory.CreateDirectory(buildDirectory);
        await File.WriteAllTextAsync(Path.Combine(buildDirectory, NinjaDependencyCheck.ManifestFileName), string.Empty, TestContext.Current.CancellationToken);

        var runner = new RecordingRunner("app.o: #deps 1, deps mtime 1 (VALID)\n    app.h\n");

        _ = await new NinjaDependencyCheck(runner, new HarnessFactory().FileSystem)
            .CheckAsync(buildDirectory, ProgramDirectories.None, UnreachedSaid.Nowhere, "tools/ninja", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(Path.Combine(buildDirectory, "tools", "ninja"), Assert.Single(runner.Started).FileName);
    }

    /// <summary>
    /// A check that could not start says so as a check that did not run - never as the build failing,
    /// and never as a pass.
    /// </summary>
    [Fact]
    public async Task ADependencyCheckThatCouldNotStart_IsACheckThatDidNotRun()
    {
        using var temp = new TempDirectory();
        var buildDirectory = temp.Combine("build", "x86_64-gcc-debug");
        Directory.CreateDirectory(buildDirectory);
        await File.WriteAllTextAsync(Path.Combine(buildDirectory, NinjaDependencyCheck.ManifestFileName), string.Empty, TestContext.Current.CancellationToken);

        var runner = Substitute.For<IProcessRunner>();
        runner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ProgramStartException("/opt/arm/bin/ninja", "'/opt/arm/bin/ninja' could not be started: Text file busy"));

        var failure = await Assert.ThrowsAsync<HarnessException>(() => new NinjaDependencyCheck(runner, new HarnessFactory().FileSystem)
            .CheckAsync(buildDirectory, ProgramDirectories.None, UnreachedSaid.Nowhere, "/opt/arm/bin/ninja", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, failure.ExitCode);
        Assert.Contains("could not be started", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>Answers every program with <paramref name="output"/>, recording what it was asked to start.</summary>
    private sealed class RecordingRunner(string output) : IProcessRunner
    {
        public List<ProcessRequest> Started { get; } = [];

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Started.Add(request);
            return Task.FromResult(new ProcessResult(0, output, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public string? FindExecutable(string command) => command;
    }

    /// <summary>Each phase does <paramref name="starting"/> as it starts, and then runs until it is stopped - for 30 seconds at most.</summary>
    private sealed class UntilStopped(Action starting) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            starting();
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);

            throw new TimeoutException("A phase that runs until it is stopped ran 30 seconds, and nothing stopped it.");
        }

        public string? FindExecutable(string command) => command;
    }

    /// <summary>
    /// Each phase ends, having printed nothing, once the room of <paramref name="rooms"/> has been read three times - or
    /// 30 seconds have passed without it.
    /// </summary>
    private sealed class ReadThrice(Rooms rooms) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var started = System.Diagnostics.Stopwatch.StartNew();

            while (rooms.Asked.Count < 3 && started.Elapsed < TimeSpan.FromSeconds(30))
            {
                await Task.Delay(1, cancellationToken);
            }

            return new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false);
        }

        public string? FindExecutable(string command) => command;
    }

    /// <summary>Each phase does <paramref name="happening"/>, then fails, having printed nothing.</summary>
    private sealed class FailingAfter(Action happening) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            happening();

            return Task.FromResult(new ProcessResult(1, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public string? FindExecutable(string command) => command;
    }

    /// <summary>
    /// Each phase does <paramref name="happening"/>, then fails to write what it printed, as one whose log is on a disk with
    /// no room left does: the failure is raised once the child ends.
    /// </summary>
    private sealed class UnwrittenAfter(Action happening) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            happening();

            throw new IOException(Unwritten);
        }

        public string? FindExecutable(string command) => command;
    }

    /// <summary>Each phase does <paramref name="happening"/>, then passes, having printed nothing.</summary>
    private sealed class PassingAfter(Action happening) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            happening();

            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public string? FindExecutable(string command) => command;
    }

    /// <summary>A runner that starts nothing, counts how many phases it was asked to run, and passes each.</summary>
    private sealed class CountingRunner : IProcessRunner
    {
        private int _started;

        /// <summary>How many phases it was asked to run.</summary>
        public int Started => Volatile.Read(ref _started);

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _started);

            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public string? FindExecutable(string command) => command;
    }

    /// <summary>
    /// Each phase does <paramref name="starting"/>, runs until something stops it - for 30 seconds at most - then does
    /// <paramref name="stopped"/>, and is stopped: a caller asking to stop a build its floor stopped first.
    /// </summary>
    private sealed class StoppedTwice(Action starting, Action stopped) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            starting();

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            }
            catch (OperationCanceledException)
            {
                stopped();
                throw;
            }

            throw new TimeoutException("A phase that runs until it is stopped ran 30 seconds, and nothing stopped it.");
        }

        public string? FindExecutable(string command) => command;
    }

    /// <summary>A runner that starts nothing, prints nothing, and exits as it was told to.</summary>
    private sealed class QuietRunner(int exitCode) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new ProcessResult(exitCode, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));

        public string? FindExecutable(string command) => command;
    }

    /// <summary>Every phase prints <paramref name="output"/> and exits as told: a failing phase whose log says why.</summary>
    private sealed class Printing(int exitCode, string output) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            foreach (var line in output.TrimEnd('\n').Split('\n'))
            {
                request.OnOutputLine?.Invoke(line.TrimEnd('\r'));
            }

            return Task.FromResult(new ProcessResult(exitCode, output, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public string? FindExecutable(string command) => command;
    }

    /// <summary>
    /// Every phase starts nothing. As configure starts, <paramref name="configuring"/> happens, and as
    /// the build starts, <paramref name="building"/> - an input rewritten, as an editor saving mid-build
    /// does; an object compiled; the clock stepped; the run stopped, as its caller's time limit stops one -
    /// and each goes on only if the run still wants it, configure exiting <paramref name="configureExitCode"/>
    /// and the build <paramref name="buildExitCode"/>, having printed <paramref name="buildOutput"/>.
    /// </summary>
    private sealed class ScriptedPhases(
        Action? configuring = null,
        Action? building = null,
        int buildExitCode = 0,
        string buildOutput = "",
        int configureExitCode = 0) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var build = request.Arguments is ["--build", ..];

            (build ? building : configuring)?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();

            // Each line as it would arrive, which is the only way a phase reads what was printed.
            foreach (var line in build && buildOutput.Length > 0 ? buildOutput.TrimEnd('\n').Split('\n') : [])
            {
                request.OnOutputLine?.Invoke(line.TrimEnd('\r'));
            }

            return Task.FromResult(
                new ProcessResult(build ? buildExitCode : configureExitCode, build ? buildOutput : string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public string? FindExecutable(string command) => command;
    }

    /// <summary>
    /// A build system's leavings: as the build phase starts, <paramref name="files"/> are written below the
    /// directory it builds - what <c>cmake --build</c> names, or a dotnet build's artifacts path - before
    /// <paramref name="inner"/> runs it. Written while the build runs, never before it: a directory holding
    /// files and no record is one nothing says what was built from, and it starts from clean.
    /// </summary>
    private sealed class Leaving(IProcessRunner inner, IReadOnlyList<string> files) : IProcessRunner
    {
        /// <summary>What a dotnet build names the directory it builds in with.</summary>
        private const string ArtifactsPath = "--artifacts-path:";

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            var directory = request.Arguments is ["--build", var built, ..]
                ? built
                : request.Arguments.FirstOrDefault(argument => argument.StartsWith(ArtifactsPath, StringComparison.Ordinal))?[ArtifactsPath.Length..];

            foreach (var file in directory is null ? [] : files)
            {
                var path = Path.Combine(directory!, file);

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "built");
            }

            return inner.RunAsync(request, cancellationToken);
        }

        public string? FindExecutable(string command) => inner.FindExecutable(command);
    }

    /// <summary>A file system that refuses a walk of one build directory, as one it may not read refuses.</summary>
    private sealed class UnreadableBuildDirectory(IFileSystem inner, string buildDirectory) : PassThroughFileSystem(inner)
    {
        /// <summary>What the refusal says.</summary>
        public const string Refusal = "Access to the path is denied to this test.";

        /// <summary>How often the build directory was walked.</summary>
        public int Walks { get; private set; }

        public override IEnumerable<WrittenFile> EnumerateWrittenFiles(string path)
        {
            if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(buildDirectory), StringComparison.Ordinal))
            {
                return base.EnumerateWrittenFiles(path);
            }

            Walks++;

            return Enumerable.Range(0, 1).Select<int, WrittenFile>(_ => throw new UnauthorizedAccessException(Refusal));
        }
    }

    /// <summary>A file system that counts how often one input is opened for its content.</summary>
    private sealed class CountingReads(IFileSystem inner, string input) : PassThroughFileSystem(inner)
    {
        /// <summary>How often the input was opened.</summary>
        public int Reads { get; private set; }

        public override Stream OpenRead(string path)
        {
            if (path.Replace('\\', '/').EndsWith(input, StringComparison.Ordinal))
            {
                Reads++;
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>
    /// A file system that cannot open one input, as one held open by another process cannot be: the
    /// first <paramref name="refusals"/> times it is asked, or every time.
    /// </summary>
    private sealed class UnreadableInput(IFileSystem inner, string input, int refusals = int.MaxValue) : PassThroughFileSystem(inner)
    {
        private int _refused;

        public override Stream OpenRead(string path)
            => path.Replace('\\', '/').EndsWith(input, StringComparison.Ordinal) && _refused++ < refusals
                ? throw new IOException($"'{path}' is held open by another process.")
                : base.OpenRead(path);
    }

    /// <summary>A file system that cannot say when one input was written, as one gone since it was read cannot.</summary>
    private sealed class UndatableInput(IFileSystem inner, string input) : PassThroughFileSystem(inner)
    {
        /// <summary>What the refusal says.</summary>
        public const string Refusal = "The input could not be asked when it was last written.";

        public override DateTime LastWriteTimeUtc(string path)
            => path.Replace('\\', '/').EndsWith(input, StringComparison.Ordinal)
                ? throw new IOException(Refusal)
                : base.LastWriteTimeUtc(path);
    }

    /// <summary>
    /// A compiler that preprocesses the probed line into MSVC's <paramref name="msvc"/> - _MSC_VER,
    /// _MSC_FULL_VER and _MSC_BUILD - and GNU's <paramref name="gnu"/> - __GNUC__, __GNUG__,
    /// __GNUC_MINOR__ and __GNUC_PATCHLEVEL__ - defining nothing else, and remembers every request.
    /// </summary>
    private sealed class VersionAnswering(string msvc, string gnu = "__GNUC__ __GNUG__ __GNUC_MINOR__ __GNUC_PATCHLEVEL__") : IProcessRunner
    {
        private readonly List<ProcessRequest> _requests = [];

        /// <summary>Every request it was given.</summary>
        public IReadOnlyList<ProcessRequest> Requests => _requests;

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            _requests.Add(request);

            return Task.FromResult(new ProcessResult(
                0,
                $"dssharness_compiler_version {msvc} {gnu} __clang_major__ __clang_minor__ __clang_patchlevel__ __apple_build_version__\n",
                "compiler-version-CXX.cpp\n",
                TimeSpan.Zero,
                TimedOut: false));
        }

        public string? FindExecutable(string command) => command;
    }

    /// <summary>A process table this machine will not let anybody read.</summary>
    private sealed class UnreadableProcessTable : IProcessTable
    {
        /// <summary>Why every reading comes back empty.</summary>
        public const string Blocked = "the process query is blocked on this machine";

        public Task<ProcessTableReading> ReadAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new ProcessTableReading([], Blocked));
    }
}
