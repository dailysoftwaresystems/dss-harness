using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Mutations;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// What a worker's build says of how it builds each target, read from its own manifest, dependency records and log: the
/// files a target builds, the program a runner builds or why it builds none, the objects depending on a site within what
/// a build builds, and the steps a failed build named.
/// </summary>
public sealed class ArmBuilderTests
{
    private const string FixtureObject = "CMakeFiles/fixture.dir/src/fixture.cpp.o";
    private const string TestsObject = "CMakeFiles/fixture_tests.dir/tests/fixture_tests.cpp.o";

    /// <summary>The one unit of a shared library whose target is named as a rule that links a program is.</summary>
    private const string OddObject = "CMakeFiles/odd__EXECUTABLE_LINKER__name.dir/src/odd.cpp.o";

    private static readonly VariantKey Variant = new("x86_64", "gcc", "debug", null);

    /// <summary>
    /// What a stop of ninja listing a worker's dependency records could not reach or end is said under the sweep, on the
    /// worker's own line, once (<see cref="UnreachedSaying"/>).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatAStopOfTheRecordsListingCouldNotReachOrEnd_IsSaidOnTheWorkersLine(bool stopped)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var worker = MutationWorkers.PathOf(temp.Combine("tree"), Variant, 1);
        var build = MutationWorkers.BuildDirectoryOf(worker);

        WriteBuild(temp, build);

        var request = new BuildRequest("native/workers/1", worker, new ProjectConfig { Name = "app", Type = "cmake" }, Variant, harness.Platform.PlatformKey, 2, temp.Combine("runs"))
        {
            BuildDirectory = build,
        };
        var records = $"{FixtureObject}: #deps 1, deps mtime 1 (VALID)\n    {temp.Combine("src", "fixture.cpp").Replace('\\', '/')}\n";

        var (said, _) = await UnreachedSaid.ByAsync(
            harness,
            stopped,
            (stop, token) => new ArmBuilder(
                    NSubstitute.Substitute.For<IBuildService>(),
                    UnreachingRunner.For(stop, _ => HostResults.Ok(records)),
                    new BuildDirectoryGuard(harness.FileSystem, harness.Platform, harness.FilePermissions),
                    harness.FileSystem,
                    harness.Platform,
                    harness.Output)
                .ReadGraphAsync(new HarnessConfig(), request, token));

        Assert.Equal([UnreachedSaid.Warned(MutationService.CommandName, "native/workers/1: 'ninja -t deps'")], said);
    }

    /// <summary>
    /// A target builds the file it names, through however many phony names stand for it; a target standing for several
    /// builds each that is built, and one standing for a source, or that nothing builds, builds none.
    /// </summary>
    [Theory]
    [InlineData("fixture", new[] { "libfixture.a" })]
    [InlineData("fixture_tests", new[] { "bin/fixture_tests" })]
    [InlineData("all", new[] { "libfixture.a", "bin/fixture_tests" })]
    [InlineData("edit_template", new string[0])]
    [InlineData("no-such-target", new string[0])]
    public void ATarget_BuildsTheFileItNames_OrEachOfThoseItStandsFor(string target, string[] outputs)
    {
        using var temp = new TempDirectory();

        Assert.Equal(outputs, Graph(temp).OutputsOf(target));
    }

    /// <summary>
    /// A runner builds a program where the file it names is linked as one; otherwise it says why it builds none it could
    /// run: a library - one whose own name reads as a rule that links a program too - several files, or nothing the
    /// build builds.
    /// </summary>
    [Theory]
    [InlineData("fixture_tests", "bin/fixture_tests", null)]
    [InlineData("fixture", null, "runner 'fixture' builds 'libfixture.a', which its build makes as no program")]
    [InlineData("odd", null, "runner 'odd' builds 'libodd.so', which its build makes as no program")]
    [InlineData("all", null, "runner 'all' stands for several files, so it names no one program to run")]
    [InlineData("no-such-target", null, "runner 'no-such-target' is built by no line of the leg's build")]
    public void ARunner_BuildsAProgram_OrSaysWhyItBuildsNone(string runner, string? program, string? problem)
    {
        using var temp = new TempDirectory();

        var found = Graph(temp).ProgramOf(runner);

        // One of the two, never both and never neither.
        Assert.Equal((program, problem), (found.Path, found.Problem));
        Assert.Equal(program is null ? WorkerProgram.None(problem!) : WorkerProgram.Of(program), found);
        Assert.Throws<ArgumentException>(() => WorkerProgram.Of(" "));
        Assert.Throws<ArgumentException>(() => WorkerProgram.None(" "));
    }

    /// <summary>
    /// The objects depending on a site are those what the build builds reaches: the target's own, a runner's linking the
    /// target's library, and none the build does not build - and never the program or the library linking them, whose
    /// linker recorded what it read.
    /// </summary>
    [Fact]
    public void TheObjectsDependingOnASite_AreThoseWhatTheBuildBuildsReaches()
    {
        using var temp = new TempDirectory();
        var graph = Graph(temp);
        var fixture = temp.Combine("src", "fixture.cpp");
        var tests = temp.Combine("tests", "fixture_tests.cpp");

        Assert.Equal([FixtureObject], graph.DependentObjects(["fixture"], [fixture]));
        Assert.Equal([FixtureObject], graph.DependentObjects(["fixture_tests"], [fixture]));
        Assert.Empty(graph.DependentObjects(["fixture"], [tests]));
        Assert.Equal([TestsObject], graph.DependentObjects(["fixture", "fixture_tests"], [tests]));
        Assert.Equal([OddObject], graph.DependentObjects(["odd"], [temp.Combine("src", "odd.cpp")]));
    }

    /// <summary>
    /// A mutation that compiles and no longer links failed at its link, which is no object depending on the site though
    /// its linker recorded what it read, as a compiler does: the build failed, and the mutation is never said not to
    /// compile.
    /// </summary>
    [Fact]
    public void ABuildThatFailedAtItsLink_FailedAtNoObjectDependingOnTheSite_ThoughItsLinkerRecordedWhatItRead()
    {
        using var temp = new TempDirectory();
        var graph = Graph(temp);
        var arm = new MutationArm
        {
            Id = "depth-unlinked",
            Line = 3,
            Own = new MutationSite("src/fixture.cpp", "texts/unlinked.before", "texts/unlinked.after", 3),
            Kind = RedKind.TestRed,
            Target = "fixture",
            Runner = "fixture_tests",
            Cases = 3,
            Diagnostic = "texts/unlinked.diag",
            Why = "a depth nothing defines does not link",
            Reds = ["Fixture.Depth"],
        };
        var preflight = new ArmPreflight
        {
            Counts = [new TextCount("texts/unlinked.before", "src/fixture.cpp", 1)],
            Dependents = graph.DependentObjects(["fixture", "fixture_tests"], [temp.Combine("src", "fixture.cpp")]),
        };
        var failed = graph.FailedOutputs(
        [
            "[3/3] Linking CXX executable bin/fixture_tests",
            "FAILED: bin/fixture_tests ",
            ": && g++ " + TestsObject + " -o bin/fixture_tests libfixture.a && :",
            "fixture_tests.cpp: undefined reference to 'depth_of()'",
            "ninja: build stopped: subcommand failed.",
        ]);

        var reached = ArmJudge.Judge(arm, new ArmObservation(preflight) { Build = new ArmBuild(ReachedVerdict.Of(LegVerdict.Failed, "exited 1"), failed, []) });

        Assert.Equal(["bin/fixture_tests"], failed);
        Assert.Equal(
            (LegVerdict.Failed, "the mutated build failed at bin/fixture_tests, which is no object that depends on the site"),
            (reached?.Verdict, reached?.Detail));
    }

    /// <summary>The steps a failed build named are read from its lines, as its manifest names each.</summary>
    [Fact]
    public void TheStepsAFailedBuildNamed_AreReadFromItsLines()
    {
        using var temp = new TempDirectory();

        Assert.Equal(
            [FixtureObject],
            Graph(temp).FailedOutputs(["[1/3] Building CXX object " + FixtureObject, "FAILED: " + FixtureObject, "fixture.cpp:1: error: no integer", "ninja: build stopped: subcommand failed."]));
    }

    /// <summary>
    /// A worker's graph is read from the build directory its build was given - its own build/&lt;key&gt;, never the
    /// directory the variant's name gives a tree's build: the records ninja answers for, asked with the ninja its CMake
    /// recorded, and the manifest beside them.
    /// </summary>
    [Fact]
    public async Task AWorkersGraph_IsReadFromItsBuildDirectory_AskingTheNinjaItsCMakeRecorded()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var worker = MutationWorkers.PathOf(temp.Combine("tree"), Variant, 1);
        var build = MutationWorkers.BuildDirectoryOf(worker);
        var ninja = temp.Combine("tools", "ninja");

        WriteBuild(temp, build);
        File.WriteAllText(Path.Combine(build, BuildDirectoryGuard.CMakeCacheFileName), $"CMAKE_MAKE_PROGRAM:FILEPATH={ninja.Replace('\\', '/')}\n");

        var asked = new Answering($"{FixtureObject}: #deps 1, deps mtime 1 (VALID)\n    {temp.Combine("src", "fixture.cpp").Replace('\\', '/')}\n");
        var builder = new ArmBuilder(
            NSubstitute.Substitute.For<IBuildService>(),
            asked,
            new BuildDirectoryGuard(harness.FileSystem, harness.Platform, harness.FilePermissions),
            harness.FileSystem,
            harness.Platform);
        var request = new BuildRequest("native/workers/1", worker, new ProjectConfig { Name = "app", Type = "cmake" }, Variant, harness.Platform.PlatformKey, 2, temp.Combine("runs"))
        {
            BuildDirectory = build,
        };

        var graph = await builder.ReadGraphAsync(new HarnessConfig(), request, TestContext.Current.CancellationToken);

        Assert.Equal(["libfixture.a"], graph.OutputsOf("fixture"));
        Assert.Equal([FixtureObject], graph.DependentObjects(["fixture"], [temp.Combine("src", "fixture.cpp")]));

        var sent = Assert.Single(asked.Requests);

        Assert.Equal(["-C", build, "-t", "deps"], sent.Arguments.TakeLast(4));
        Assert.Equal(Path.GetFullPath(ninja), Path.GetFullPath(sent.FileName));
    }

    /// <summary>
    /// A worker's graph whose manifest could not be read whole - <c>build.ninja</c>, or the rules it includes, held by
    /// another process the instant after the build, or not there - is no graph: it ends naming each file and why. Read with
    /// what was left, it said the build builds less than it does, and every arm the worker drew was violated for a target no
    /// line builds or a site nothing depends on - the registry blamed for a file this could not read. A file held ends in
    /// the code of a file failure the harness met (16); one not there is the build's, which failed (20).
    /// </summary>
    [Theory]
    [InlineData("build.ninja", true, "'build.ninja' could not be read: it is held by another process", HarnessExit.FileFailed)]
    [InlineData("CMakeFiles/rules.ninja", true, "'CMakeFiles/rules.ninja' could not be read: it is held by another process", HarnessExit.FileFailed)]
    [InlineData("CMakeFiles/rules.ninja", false, "'CMakeFiles/rules.ninja' is not there", HarnessExit.CommandFailed)]
    public async Task AWorkersGraphWhoseManifestCouldNotBeReadWhole_EndsNamingEachFileAndWhy_InTheCodeOfWhatItMet(string file, bool held, string said, int code)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var worker = MutationWorkers.PathOf(temp.Combine("tree"), Variant, 1);
        var build = MutationWorkers.BuildDirectoryOf(worker);
        var path = Path.Combine(build, file.Replace('/', Path.DirectorySeparatorChar));

        WriteBuild(temp, build);
        File.WriteAllText(
            Path.Combine(build, NinjaDependencyCheck.ManifestFileName),
            "include CMakeFiles/rules.ninja\n" + File.ReadAllText(Path.Combine(build, NinjaDependencyCheck.ManifestFileName)));

        if (held || file == NinjaDependencyCheck.ManifestFileName)
        {
            Directory.CreateDirectory(Path.Combine(build, "CMakeFiles"));
            File.WriteAllText(Path.Combine(build, "CMakeFiles", "rules.ninja"), "rule extra\n  command = true\n");
        }

        IFileSystem files = held ? new Held(harness.FileSystem, path) : harness.FileSystem;
        var builder = new ArmBuilder(
            NSubstitute.Substitute.For<IBuildService>(),
            new Answering($"{FixtureObject}: #deps 1, deps mtime 1 (VALID)\n    {temp.Combine("src", "fixture.cpp").Replace('\\', '/')}\n"),
            new BuildDirectoryGuard(harness.FileSystem, harness.Platform, harness.FilePermissions),
            files,
            harness.Platform);
        var request = new BuildRequest("native/workers/1", worker, new ProjectConfig { Name = "app", Type = "cmake" }, Variant, harness.Platform.PlatformKey, 2, temp.Combine("runs"))
        {
            BuildDirectory = build,
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => builder.ReadGraphAsync(new HarnessConfig(), request, TestContext.Current.CancellationToken));

        Assert.Equal(code, refusal.ExitCode);
        Assert.Equal($"ninja's manifest in '{build}' could not be read whole, so what the build there builds is not known: {said}.", refusal.Message);
    }

    /// <summary>
    /// A worker's manifest of which several files the disk would not give - one held by another process, one not this
    /// user's to read - ends naming each, in the code the one reader of what was met together gives them all
    /// (<see cref="KnownCauses.MeaningAmong"/>), each kept as it was met: never the first's alone, the rest dropped.
    /// </summary>
    [Fact]
    public async Task AWorkersManifestWithSeveralFilesUnread_EndsInTheCodeTheyComeToTogether_KeepingEach()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var worker = MutationWorkers.PathOf(temp.Combine("tree"), Variant, 1);
        var build = MutationWorkers.BuildDirectoryOf(worker);
        var held = Path.Combine(build, "CMakeFiles", "rules.ninja");
        var denied = Path.Combine(build, "CMakeFiles", "more.ninja");

        WriteBuild(temp, build);
        File.WriteAllText(
            Path.Combine(build, NinjaDependencyCheck.ManifestFileName),
            "include CMakeFiles/rules.ninja\ninclude CMakeFiles/more.ninja\n" + File.ReadAllText(Path.Combine(build, NinjaDependencyCheck.ManifestFileName)));
        Directory.CreateDirectory(Path.Combine(build, "CMakeFiles"));
        File.WriteAllText(held, "rule extra\n  command = true\n");
        File.WriteAllText(denied, "rule more\n  command = true\n");

        var builder = new ArmBuilder(
            NSubstitute.Substitute.For<IBuildService>(),
            new Answering($"{FixtureObject}: #deps 1, deps mtime 1 (VALID)\n    {temp.Combine("src", "fixture.cpp").Replace('\\', '/')}\n"),
            new BuildDirectoryGuard(harness.FileSystem, harness.Platform, harness.FilePermissions),
            new Held(new Held(harness.FileSystem, held), denied, denied: true),
            harness.Platform);
        var request = new BuildRequest("native/workers/1", worker, new ProjectConfig { Name = "app", Type = "cmake" }, Variant, harness.Platform.PlatformKey, 2, temp.Combine("runs"))
        {
            BuildDirectory = build,
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => builder.ReadGraphAsync(new HarnessConfig(), request, TestContext.Current.CancellationToken));
        var each = KnownCauses.EachKept(refusal.InnerException!).ToList();

        Assert.Equal(HarnessExit.FileFailed, refusal.ExitCode);
        Assert.Equal(
            $"ninja's manifest in '{build}' could not be read whole, so what the build there builds is not known: "
                + $"'CMakeFiles/rules.ninja' could not be read: {Held.Why}; 'CMakeFiles/more.ninja' could not be read: {Held.Why}.",
            refusal.Message);
        Assert.Equal(
            [
                $"'CMakeFiles/rules.ninja' could not be read: {Held.Why}.",
                $"'CMakeFiles/more.ninja' could not be read: {Held.Why}.",
            ],
            each.Select(part => part.Message));
        Assert.Equal([typeof(IOException), typeof(UnauthorizedAccessException)], each.Select(part => part.InnerException!.GetType()));
    }

    /// <summary>
    /// A worker's manifest whose included files are each reached through a link, which the tool never follows, is the
    /// build's own work failing: it ends in the code a link means wherever it is met (20, failed), each named - read
    /// together as each reads alone, never as the file failure the harness met (16) that a link's type is raised as. Red
    /// where several links read together come to another code than one alone.
    /// </summary>
    [Fact]
    public async Task AWorkersManifestWhoseFilesAreReachedThroughLinks_FailsTheBuild_AsOneLinkAloneDoes()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var worker = MutationWorkers.PathOf(temp.Combine("tree"), Variant, 1);
        var build = MutationWorkers.BuildDirectoryOf(worker);
        var rules = Path.Combine(build, "CMakeFiles", "rules.ninja");
        var more = Path.Combine(build, "CMakeFiles", "more.ninja");

        WriteBuild(temp, build);
        File.WriteAllText(
            Path.Combine(build, NinjaDependencyCheck.ManifestFileName),
            "include CMakeFiles/rules.ninja\ninclude CMakeFiles/more.ninja\n" + File.ReadAllText(Path.Combine(build, NinjaDependencyCheck.ManifestFileName)));
        Directory.CreateDirectory(Path.Combine(build, "CMakeFiles"));
        File.WriteAllText(rules, "rule extra\n  command = true\n");
        File.WriteAllText(more, "rule more\n  command = true\n");

        var builder = new ArmBuilder(
            NSubstitute.Substitute.For<IBuildService>(),
            new Answering($"{FixtureObject}: #deps 1, deps mtime 1 (VALID)\n    {temp.Combine("src", "fixture.cpp").Replace('\\', '/')}\n"),
            new BuildDirectoryGuard(harness.FileSystem, harness.Platform, harness.FilePermissions),
            new LinkedAtOpen(new LinkedAtOpen(harness.FileSystem, rules), more),
            harness.Platform);
        var request = new BuildRequest("native/workers/1", worker, new ProjectConfig { Name = "app", Type = "cmake" }, Variant, harness.Platform.PlatformKey, 2, temp.Combine("runs"))
        {
            BuildDirectory = build,
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => builder.ReadGraphAsync(new HarnessConfig(), request, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refusal.ExitCode);
        Assert.Equal(ReachedVerdict.Of(LegVerdict.Failed, refusal.Message), Verdicts.ForFailure(refusal));
        Assert.Equal([typeof(LinkOnTheWayException), typeof(LinkOnTheWayException)], KnownCauses.EachKept(refusal.InnerException!).Select(part => part.InnerException!.GetType()));
    }

    /// <summary>A worker's ninja log is read as ninja wrote it; one it did not write, or of a version not read, is none.</summary>
    [Fact]
    public void AWorkersNinjaLog_IsReadAsNinjaWroteIt_AndAnyOtherIsNone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var builder = new ArmBuilder(NSubstitute.Substitute.For<IBuildService>(), new Answering(string.Empty), new BuildDirectoryGuard(harness.FileSystem, harness.Platform, harness.FilePermissions), harness.FileSystem, harness.Platform);

        Assert.Null(builder.ReadLog(temp.Combine("none")));

        temp.WriteFile(Path.Combine("v5", NinjaLog.FileName), $"# ninja log v5\n0\t10\t1000\t{FixtureObject}\tabc123\n");
        temp.WriteFile(Path.Combine("v4", NinjaLog.FileName), $"# ninja log v4\n0\t10\t1000\t{FixtureObject}\n");

        Assert.Equal(new NinjaLogEntry(FixtureObject, "0", "10", "1000", "abc123"), builder.ReadLog(temp.Combine("v5"))?.Entries[FixtureObject]);
        Assert.Null(builder.ReadLog(temp.Combine("v4")));
    }

    /// <summary>
    /// A worker's build as CMake lays one out where the linker writes what it read, so the program and the shared library
    /// record their dependencies as an object does: a library, a test program linking it, a group of both, a shared
    /// library whose target is named as a rule that links a program is, and a phony name for a template no step builds.
    /// </summary>
    private static NinjaWorkerGraph Graph(TempDirectory temp)
    {
        var build = temp.Combine("build");

        WriteBuild(temp, build);

        var records = NinjaRebuildGraph.ReadRecords(
        [
            $"{FixtureObject}: #deps 1, deps mtime 1 (VALID)",
            $"    {temp.Combine("src", "fixture.cpp").Replace('\\', '/')}",
            string.Empty,
            $"{TestsObject}: #deps 1, deps mtime 1 (VALID)",
            $"    {temp.Combine("tests", "fixture_tests.cpp").Replace('\\', '/')}",
            string.Empty,
            "bin/fixture_tests: #deps 2, deps mtime 1 (VALID)",
            $"    {TestsObject}",
            "    libfixture.a",
            string.Empty,
            $"{OddObject}: #deps 1, deps mtime 1 (VALID)",
            $"    {temp.Combine("src", "odd.cpp").Replace('\\', '/')}",
            string.Empty,
            "libodd.so: #deps 1, deps mtime 1 (VALID)",
            $"    {OddObject}",
        ]);
        var fileSystem = new PhysicalFileSystem(FilePermissionsFactory.Create());

        return new NinjaWorkerGraph(new NinjaRebuildGraph(build, NinjaManifest.Read(fileSystem, build, new HostPlatform().Current), records, fileSystem, PathCase.In(fileSystem, build)), null);
    }

    /// <summary>Writes the sources, and the manifest of a build of them in <paramref name="build"/>.</summary>
    private static void WriteBuild(TempDirectory temp, string build)
    {
        foreach (var source in new[] { Path.Combine("src", "fixture.cpp"), Path.Combine("tests", "fixture_tests.cpp"), Path.Combine("src", "odd.cpp"), Path.Combine("src", "config.h.in") })
        {
            temp.WriteFile(source, "// " + source + "\n");
        }

        string Source(params string[] parts) => temp.Combine(parts).Replace("$", "$$", StringComparison.Ordinal).Replace(" ", "$ ", StringComparison.Ordinal).Replace(":", "$:", StringComparison.Ordinal);

        Directory.CreateDirectory(build);
        File.WriteAllText(
            Path.Combine(build, NinjaDependencyCheck.ManifestFileName),
            "rule CXX_COMPILER__fixture_\n  deps = gcc\n  command = g++ -c $in -o $out\n"
            + "rule CXX_STATIC_LIBRARY_LINKER__fixture_\n  command = ar qc $out $in\n"
            + "rule CXX_EXECUTABLE_LINKER__fixture_tests_\n  deps = gcc\n  command = g++ $in -o $out\n"
            + "rule CXX_COMPILER__odd__EXECUTABLE_LINKER__name_\n  deps = gcc\n  command = g++ -c $in -o $out\n"
            + "rule CXX_SHARED_LIBRARY_LINKER__odd__EXECUTABLE_LINKER__name_\n  deps = gcc\n  command = g++ -shared $in -o $out\n"
            + $"build {FixtureObject}: CXX_COMPILER__fixture_ {Source("src", "fixture.cpp")}\n"
            + $"build libfixture.a: CXX_STATIC_LIBRARY_LINKER__fixture_ {FixtureObject}\n"
            + "build fixture: phony libfixture.a\n"
            + $"build {TestsObject}: CXX_COMPILER__fixture_ {Source("tests", "fixture_tests.cpp")}\n"
            + $"build bin/fixture_tests: CXX_EXECUTABLE_LINKER__fixture_tests_ {TestsObject} | libfixture.a\n"
            + "build fixture_tests: phony bin/fixture_tests\n"
            + "build all: phony libfixture.a bin/fixture_tests\n"
            + $"build {OddObject}: CXX_COMPILER__odd__EXECUTABLE_LINKER__name_ {Source("src", "odd.cpp")}\n"
            + $"build libodd.so: CXX_SHARED_LIBRARY_LINKER__odd__EXECUTABLE_LINKER__name_ {OddObject}\n"
            + "build odd: phony libodd.so\n"
            + $"build edit_template: phony {Source("src", "config.h.in")}\n");
    }

    /// <summary>The real file system, save that <paramref name="path"/> is reached through a link, which a read never follows.</summary>
    /// <param name="inner">The file system every member passes through to.</param>
    /// <param name="path">The file reached through a link.</param>
    private sealed class LinkedAtOpen(IFileSystem inner, string path) : OpeningFileSystem(inner)
    {
        protected override void Opening(string open)
        {
            if (Path.GetFullPath(open) == Path.GetFullPath(path))
            {
                throw new LinkOnTheWayException(Path.GetDirectoryName(path)!, path);
            }
        }
    }

    /// <summary>A ninja whose every answer is <paramref name="output"/>, recording what it was asked.</summary>
    private sealed class Answering(string output) : IProcessRunner
    {
        public List<ProcessRequest> Requests { get; } = [];

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(new ProcessResult(0, output, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }
}
