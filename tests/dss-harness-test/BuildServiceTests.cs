using System.Text;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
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
public sealed partial class BuildServiceTests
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
        Assert.Equal(
            "project 'app' declares no buildOutputs, and MSBuild said nothing of what it makes, so nothing established that this build produced "
            + "anything; a zero exit code is not that evidence. Declare a file it makes, by its path in the build directory, in that project's "
            + "entry of config.json: \"buildOutputs\": [\"bin/app\"]",
            result.Verdict.Detail);
        Assert.Equal(BuildLacks.Undeclared, result.Line("here", emulated: false, TimeSpan.Zero).Lacks);
    }

    /// <summary>
    /// A CMake build whose project declares nothing is held to the files CMake names for what it makes: passed where each is
    /// there, unwitnessed naming the one that is not, and unwitnessed with why where the build makes none - and one whose
    /// project declares its own is held to those alone, whatever CMake names.
    /// </summary>
    [Theory]
    [InlineData("there", LegVerdict.Passed, "")]
    [InlineData("missing", LegVerdict.Unwitnessed, "the build exited 0 and 1 of the 1 file(s) CMake names for what it builds are not there: ")]
    [InlineData("none", LegVerdict.Unwitnessed, "project 'app' declares no buildOutputs, and no target it builds makes a program or a library, by what CMake says of each, so nothing established ")]
    [InlineData("declared", LegVerdict.Passed, "")]
    public async Task ACMakeBuildThatDeclaresNoOutputs_IsHeldToTheFilesCMakeNames(string which, LegVerdict verdict, string said)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var named = which is "missing" or "declared" ? "bin/other" : App;
        var declares = which == "declared";
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "cmake", Path = ".", BuildOutputs = declares ? tracked.Project.BuildOutputs : [] } };
        var phases = new ConfiguringRunner("GNU", "13.2.0")
        {
            Reads = [],
            Target = which == "none" ? "{}" : $$"""{ "nameOnDisk": "{{named[4..]}}", "artifacts": [ { "path": "{{named}}" } ] }""",
            Configuring = () => temp.WriteFile(
                Path.GetRelativePath(temp.Path, Path.Combine(tracked.BuildDirectory, "build.ninja")),
                $"rule link\n  command = link\nbuild {named}: link app.o\nbuild all: phony {named}\n"),
        };

        var dependencies = new RecordingRunner("app.o: #deps 1, deps mtime 1 (VALID)\n    app.h\n");
        var result = await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, dependencies: dependencies, phases: phases));

        Assert.Equal(verdict, result.Verdict.Verdict);
        Assert.StartsWith(said, result.Verdict.Detail, StringComparison.Ordinal);
        Assert.Equal(which == "there" ? [App] : [], result.Witnessed);
        Assert.Equal(which switch { "missing" => BuildLacks.Missing, "none" => BuildLacks.Undeclared, _ => null }, result.Verdict.Lacks);

        if (which == "missing")
        {
            Assert.EndsWith(Path.Combine(tracked.BuildDirectory, named).Replace('/', Path.DirectorySeparatorChar), result.Verdict.Detail.Replace('/', Path.DirectorySeparatorChar), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A Dart build whose project declares nothing is held to the file its own command names, and a .NET build to the assembly
    /// the SDK said each of its projects put in place, whatever their files, frameworks and configurations are called: passed
    /// where each is there, unwitnessed naming the one that is not - and, where no project put one in place, undeclared.
    /// </summary>
    [Theory]
    [InlineData("dart", "there", LegVerdict.Passed, "witnessed by 1 file(s) dart compile's own command names for what it builds")]
    [InlineData("dart", "missing", LegVerdict.Unwitnessed, "the build exited 0 and 1 of the 1 file(s) dart compile's own command names for what it builds are not there: ")]
    [InlineData("dotnet", "there", LegVerdict.Passed, "witnessed by 2 file(s) MSBuild names for what it builds")]
    [InlineData("dotnet", "missing", LegVerdict.Unwitnessed, "the build exited 0 and 1 of the 2 file(s) MSBuild names for what it builds are not there: ")]
    [InlineData("dotnet", "none", LegVerdict.Unwitnessed, "project 'app' declares no buildOutputs, and no project of it put an assembly in place, by what MSBuild says of each, so nothing established ")]
    public async Task ABuildThatDeclaresNoOutputs_IsHeldToWhatItsOwnToolSaysItMakes(string type, string which, LegVerdict verdict, string said)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = type, Path = type == "dart" ? "." : "App.slnx", Targets = type == "dart" ? ["bin/app.dart"] : null } };
        string[] files = type == "dart" ? ["out"] : ["bin/App/debug_net10.0/App.dll", "bin/Lib/debug/Other.dll"];
        var runner = new Seeing(started =>
        {
            foreach (var (file, at) in files.Select((file, at) => (Path.GetFullPath(Path.Combine(request.BuildDirectory, file)), at)))
            {
                if (which == "there" || (which == "missing" && at > 0))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    File.WriteAllText(file, "built");
                }

                if (type == "dotnet")
                {
                    MSBuildWords.Say(
                        MSBuildWords.In(request.BuildDirectory, started.Arguments.Single(argument => argument.StartsWith("-p:DssHarnessMade=", StringComparison.Ordinal))),
                        temp.Combine("src", $"P{at}", $"P{at}.csproj"),
                        file,
                        calibration: string.Empty,
                        shown: string.Empty,
                        hooks: string.Empty,
                        built: "||",
                        main: which == "none" ? string.Empty : file);
                }
            }
        });

        var result = await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: runner, leaves: []));

        Assert.Equal(verdict, result.Verdict.Verdict);
        Assert.StartsWith(said, verdict == LegVerdict.Passed ? result.WitnessedSaid : result.Verdict.Detail, StringComparison.Ordinal);
        Assert.Equal(which switch { "missing" => BuildLacks.Missing, "none" => BuildLacks.Undeclared, _ => null }, result.Verdict.Lacks);
    }

    /// <summary>
    /// A Dart project that names no targets has no program to compile: its build is its packages resolved, by the program of
    /// the SDK its pubspec takes, passes saying that nothing was compiled - on a leg's line too, whatever that leg ran - and
    /// fails where that fails. One that names a target is compiled as it was, whichever SDK it takes.
    /// </summary>
    /// <param name="flutter">Whether its pubspec takes the Flutter SDK.</param>
    /// <param name="target">The target it names; none where it names none.</param>
    /// <param name="exitCode">What each phase ends with.</param>
    [Theory]
    [InlineData(false, null, 0)]
    [InlineData(true, null, 0)]
    [InlineData(false, null, 69)]
    [InlineData(true, null, 69)]
    [InlineData(false, "bin/app.dart", 0)]
    [InlineData(true, "bin/app.dart", 0)]
    public async Task ADartBuildWithNoTargets_ResolvesItsPackagesAlone_AndSaysNothingWasCompiled(bool flutter, string? target, int exitCode)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);

        temp.WriteFile("app/pubspec.yaml", $"name: units\n{(flutter ? "dev_dependencies:\n  flutter_test:\n    sdk: flutter\n" : string.Empty)}");

        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dart", Path = "app", Targets = target is null ? null : [target] } };
        var runner = new Seeing(started =>
        {
            if (started.Arguments[0] == "compile")
            {
                Directory.CreateDirectory(request.BuildDirectory);
                File.WriteAllText(Path.Combine(request.BuildDirectory, "out"), "built");
            }
        })
        {
            ExitCode = exitCode,
            Last = "Because units depends on nothing there is, version solving failed.",
        };
        var result = await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: runner, leaves: []));
        var pub = flutter && target is null ? DartAdapter.FlutterProgram(request.PlatformKey) : "dart";

        Assert.Equal(
            target is null ? [$"{pub} pub get"] : new[] { "dart pub get", $"dart compile exe {target}" },
            runner.Started.Select(started => string.Join(' ', [started.FileName, .. started.Arguments.TakeWhile(argument => argument != "--output")])));
        Assert.All(runner.Started, started => Assert.Equal(temp.Combine("app"), started.WorkingDirectory));

        if (exitCode != 0)
        {
            Assert.Equal((LegVerdict.Failed, $"pub-get exited {exitCode}"), (result.Verdict.Verdict, result.Verdict.Detail));
            Assert.Null(result.WitnessedSaid);
            return;
        }

        var said = target is null ? $"compiled nothing, for project 'app' names no targets: {pub} pub get was all of it" : "witnessed by 1 file(s) dart compile's own command names for what it builds";

        Assert.Equal((LegVerdict.Passed, said), (result.Verdict.Verdict, result.WitnessedSaid));
        Assert.Equal($"its build {said}", result.SaidOn(new LegEntry { Leg = "a", Verdict = LegVerdict.Passed }).Detail);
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

        var phases = new PhasesAsked();
        using var watching = PhaseWatch.Enter(phases);
        var result = await service.BuildAsync(Config(), Request(temp, [App]), cancellationToken);

        Assert.NotEqual(LegVerdict.Passed, result.Verdict.Verdict);

        // Each phase says the parsers its log is read by, for whoever reads it as it runs.
        Assert.NotEmpty(phases.Begun);
        Assert.All(phases.Begun, phase => Assert.Contains("msbuild", phase.Reads!.Select(parser => parser.Name)));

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

        // And recorded, as long as it was, whatever is declared: what a build of the variant in another tree is counted by.
        Assert.Equal(deepest.Length, BuildRecord.DeepestIn(factory.FileSystem, request.BuildDirectory));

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
    /// Where ninja says a leftover is an output no target of this build produces any more, as one a configure run
    /// outside this tool left behind after a target was renamed away - one of this tool's own has the build start
    /// from clean instead - it is left out of the reserve's check, which a new worktree's build, starting from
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

    /// <summary>
    /// A CMake build goes on from an output that no rule of its manifest makes and was there as the build began, as one a
    /// configure run outside this tool left behind: nothing says a rule ever made it, so what no rule makes any more after
    /// a phase is not it (<see cref="WhatNoRuleMakesAnyMore_IsNotBuiltOn"/>), and it is neither started from clean for nor
    /// removed, object or not. It stands, and the reserve's check leaves it out and notes it where ninja says it is dead.
    /// So the note is reached by what was dead as the build began, and by nothing a phase of this tool leaves, which is
    /// gone by then.
    /// </summary>
    [Theory]
    [InlineData("obj/a-target-that-no-longer-exists/with-a-very-long-name-indeed-left-behind.cpp.obj")]
    [InlineData("CMakeFiles/a-target-that-no-longer-exists/with-a-very-long-name-indeed-left-behind.cpp.o")]
    public async Task AnOutputNoRuleOfTheManifestMakes_ACMakeBuildGoesOnFromIt_AndNotesItWhereNinjaSaysItIsDead(string dead)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var leftover = Path.GetFullPath(dead, request.BuildDirectory);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [], Configuring = () => LeaveCache(request) };
        var config = new HarnessConfig
        {
            Defaults = new HarnessDefaults { StallSeconds = 0 },
            Worktrees = new WorktreeSettings { PathBudgetReserve = 70 },
        };

        var service = Service(
            factory,
            exitCode: 0,
            phases: phases,
            dependencies: new RecordingRunner(Compiled(request, "app.o", "src/app.cpp")),
            deadOutputs: new RecordingRunner($"Cleaning...\nRemove {dead}\n1 files.\n"));

        Assert.Equal(LegVerdict.Passed, (await service.BuildAsync(config, request, token)).Verdict.Verdict);
        LeaveCache(request);
        LeaveRules(request, "Ninja", ["gen/now.h"]);

        // As a configure run outside this tool leaves it: there, and in no rule of the manifest as the next build begins.
        Directory.CreateDirectory(Path.GetDirectoryName(leftover)!);
        await File.WriteAllTextAsync(leftover, "stale\n", token);
        File.SetLastWriteTimeUtc(leftover, DateTime.UtcNow.AddHours(-6));

        factory.StandardError.GetStringBuilder().Clear();
        factory.StandardOutput.GetStringBuilder().Clear();

        var second = await service.BuildAsync(config, request, token);
        var said = factory.StandardOutput.ToString() + factory.StandardError;

        Assert.Equal((LegVerdict.Passed, (string?)null), (second.Verdict.Verdict, second.RebuiltFromClean));
        Assert.Equal("stale\n", await File.ReadAllTextAsync(leftover, token));
        Assert.DoesNotContain("rebuilding from clean", said, StringComparison.Ordinal);

        // The reserve's warning is not given, which is looked for by its own words: the note names the reserve too.
        Assert.DoesNotContain("the deepest path below this build directory is", said, StringComparison.Ordinal);
        Assert.Contains(
            $"{Leg}: 1 output(s) below this build directory are ones no target of this build produces any more, the deepest {dead.Length} characters long ('",
            said,
            StringComparison.Ordinal);
        Assert.Contains(
            $"{Path.GetFileName(dead)}'), past the 70 worktrees.pathBudgetReserve declares; they were left out of that check, since a new "
            + "worktree's build never holds them, and 'ninja -t cleandead' in this build directory removes them.",
            said,
            StringComparison.Ordinal);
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

    /// <summary>
    /// A declared output that is there and cannot be looked at is not one the build did not produce: the build ends in the
    /// failure the look met, a file failure of the harness's (16), never unwitnessed. Red where the look that failed is read
    /// as no file there.
    /// </summary>
    [Fact]
    public async Task AnOutputThatCannotBeLookedAt_IsNeverSaidNotToBeProduced()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var output = Path.Combine(request.Variant.DirectoryUnder(temp.Path), "bin", "app");

        var raised = await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => Service(factory, exitCode: 0, fileSystem: new UnlookedAt(factory.FileSystem, output, () => File.Exists(output))).BuildAsync(Config(), request, token));

        Assert.Equal((HarnessExit.FileFailed, $"{UnlookedAt.Why}."), (KnownCauses.Meaning(raised).ExitCode, raised.Message));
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
    /// A .NET or CMake build given otherwise than the last build there - in what its arguments choose, in a variable its
    /// project or its host sets, or in its developer environment, set, changed or no longer given - starts from clean,
    /// saying what is not what it was: its build system would take some of what that build made for this one's. One given
    /// the same keeps the directory, and what else its host gives it, which changes with where the command was started, is
    /// none of it. The record holds none of what it was given but its hash, and the name of the configuration it was told,
    /// which the build's own directories and cache are named by.
    /// </summary>
    [Theory]
    [InlineData("dotnet")]
    [InlineData("cmake")]
    public async Task ABuildGivenOtherwise_StartsFromClean_SayingWhatChanged(string type)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var project = new ProjectConfig { Name = "app", Type = type, Path = "app", BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] };
        var request = tracked with { Project = project };
        var config = new HarnessConfig { Defaults = new HarnessDefaults { StallSeconds = 0 } };
        var declared = new Dictionary<string, string>();
        DeveloperEnvironmentFact? developer = null;

        async Task<string?> BuildAsync(string path = "here")
        {
            var built = await Service(factory, exitCode: 0).BuildAsync(
                config,
                request with
                {
                    LegEnvironment = new LegEnvironment(declared, new Dictionary<string, string> { ["PATH"] = path }),
                    DeveloperEnvironment = developer,
                },
                token);

            Assert.Equal(LegVerdict.Passed, built.Verdict.Verdict);

            return built.RebuiltFromClean;
        }

        async Task ExpectAsync(string changed)
        {
            Assert.Equal(
                $"a build given otherwise: {changed} is not as the last build here recorded it, and the build system does not "
                + "work out again all that came of it, so it would take what that build made for this one's",
                await BuildAsync());
            Assert.Null(await BuildAsync());
        }

        Assert.Null(await BuildAsync());
        Assert.Null(await BuildAsync("there"));

        foreach (var value in new[] { "secret-one", "secret-two", null })
        {
            Set(project.CacheVars, "Marked", value);
            await ExpectAsync("what its arguments choose");

            Set(project.Env, "Flavor", value);
            await ExpectAsync($"the variable '{EnvironmentVariables.NameOn(new HostPlatform().Current, "Flavor")}'");

            Set(declared, "Region", value);
            await ExpectAsync($"the variable '{EnvironmentVariables.NameOn(new HostPlatform().Current, "Region")}'");

            developer = value is null ? null : new DeveloperEnvironmentFact("vs", "D:/VS", "17.1", value, "amd64");
            await ExpectAsync("its developer environment");

            config.BuildConfigs[request.Variant.Config] = new BuildConfiguration { CmakeBuildType = value is null ? null : $"Kind{value.Length}{value[^1]}", DotnetConfiguration = value };
            await ExpectAsync("what its arguments choose");

            Assert.DoesNotContain("secret", await File.ReadAllTextAsync(RecordOf(request, temp), token), StringComparison.Ordinal);
        }

        static void Set(IDictionary<string, string> among, string name, string? value)
        {
            if (value is null)
            {
                among.Remove(name);
            }
            else
            {
                among[name] = value;
            }
        }
    }

    /// <summary>
    /// A record an earlier version wrote says nothing of what its build was given, so a .NET or CMake build starts from
    /// clean once for it, whatever it is given, and no more. A Dart one, which compiles its program whole, goes on.
    /// </summary>
    [Theory]
    [InlineData("dotnet", true)]
    [InlineData("cmake", true)]
    [InlineData("dart", false)]
    public async Task ABuildAfterAnEarlierVersions_StartsFromCleanOnce_WhereNothingTellsWhatThatWasGiven(string type, bool rebuilds)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var project = new ProjectConfig { Name = "app", Type = type, Path = "app", BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] };
        var request = tracked with { Project = project };

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        var record = RecordOf(request, temp);
        var lines = await File.ReadAllLinesAsync(record, token);

        await File.WriteAllTextAsync(record, string.Join('\n', lines.Where(line => !line.StartsWith("given ", StringComparison.Ordinal))) + "\n", token);

        Assert.Equal(
            rebuilds
                ? "no record of what the last build here was given: an earlier version wrote none, so nothing here can say that "
                    + "what it made is what this build would make"
                : null,
            (await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        project.CacheVars["Marked"] = "yes";

        var otherwise = (await BuildOnceAsync(factory, request, token)).RebuiltFromClean;

        Assert.Equal(rebuilds, otherwise?.StartsWith("a build given otherwise: what its arguments choose ", StringComparison.Ordinal) == true);
        Assert.Equal(rebuilds, otherwise is not null);
    }

    /// <summary>
    /// A build starts from clean where a variable that a file of its tree names - one git tracks, or one it would add - is
    /// not what it was, wherever it is set: what came of it the first time is not worked out again. What names them cannot
    /// all be told where one of those files cannot be read, and each build starts from clean until it can be. A CMake file
    /// names one in a command's argument, as cmake-language(7) reads it: a reference outside every command is no CMake.
    /// </summary>
    [Theory]
    [InlineData("dotnet", "Directory.Build.props", "$(NAME)")]
    [InlineData("cmake", "cmake/Find.cmake", "set(Found \"$ENV{NAME}\")")]
    public async Task ABuildWhoseFilesNameAVariableThatChanged_StartsFromClean(string type, string naming, string written)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var project = new ProjectConfig { Name = "app", Type = type, Path = "app", BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] };
        var request = tracked with { Project = project };
        // Which the process of these tests has, and the configuration does not set: a developer environment sets it otherwise,
        // for a variable the host declares is what a build records it was given, whether or not a file names it.
        const string Variable = "PATHEXT";
        var named = Environment.GetEnvironmentVariable(Variable) is null ? "HOME" : Variable;

        Assert.SkipWhen(Environment.GetEnvironmentVariable(named) is null, $"this process has no variable '{named}'");

        async Task<string?> BuildAsync(string? value = null, IFileSystem? fileSystem = null) => (await Service(factory, exitCode: 0, fileSystem: fileSystem).BuildAsync(
            Config(),
            request with { LegEnvironment = new LegEnvironment([], value is null ? new Dictionary<string, string>() : new Dictionary<string, string> { [named] = value }) },
            token)).RebuiltFromClean;

        Assert.Null(await BuildAsync());
        Assert.Null(await BuildAsync("another"));

        temp.WriteFile(naming.Replace('/', Path.DirectorySeparatorChar), written.Replace("NAME", named.ToLowerInvariant(), StringComparison.Ordinal));

        foreach (var value in new[] { null, "another" })
        {
            Assert.StartsWith($"a build given otherwise: the variable '{named}' is not as the last build here recorded it", await BuildAsync(value), StringComparison.Ordinal);
            Assert.Null(await BuildAsync(value));
        }

        foreach (var _ in new[] { 1, 2 })
        {
            Assert.Equal(
                "a build given what cannot all be told: every variable its files name, as a file that says it cannot be read, so "
                + "nothing here can say it is what the last build here was given",
                await BuildAsync("another", new UnreadableInput(factory.FileSystem, naming)));
        }

        Assert.StartsWith("a build given otherwise: every variable its files name ", await BuildAsync("another"), StringComparison.Ordinal);
        Assert.Null(await BuildAsync("another"));
    }

    /// <summary>
    /// A build whose files read every variable starts from clean where any the build is given is another, and says which read
    /// of which file has that one count, though no file names it; so does what says that tests run without building are of
    /// another build. A secret-looking one counts as any other, and no value of one is said.
    /// </summary>
    /// <param name="variable">The variable another value of which is given: named before every other this process has, so it is the one said.</param>
    [Theory]
    [InlineData("0_ANY")]
    [InlineData("0_DEPLOY_TOKEN")]
    public async Task ABuildWhoseFilesReadEveryVariable_StartsFromCleanWhereAnyIsAnother_SayingWhichReadIs(string variable)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "app", BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] } };
        const string Every = " - its files read every variable, by '$([System.Environment]::GetEnvironmentVariables())' in 'Directory.Build.props', so another value of any one counts";

        BuildRequest Given(string value) => request with { LegEnvironment = new LegEnvironment([], new Dictionary<string, string> { [variable] = value }) };

        temp.WriteFile("Directory.Build.props", "<Project><A>$([System.Environment]::GetEnvironmentVariables())</A></Project>");
        await Service(factory, exitCode: 0).BuildAsync(Config(), Given("value-1"), token);

        var unproved = await Service(factory, exitCode: 0).UnprovedAsync(Config(), Given("value-2"), token);
        var rebuilt = (await Service(factory, exitCode: 0).BuildAsync(Config(), Given("value-2"), token)).RebuiltFromClean;

        Assert.StartsWith($"the variable '{variable}' is not as ", unproved, StringComparison.Ordinal);
        Assert.Contains(Every, unproved, StringComparison.Ordinal);
        Assert.StartsWith($"a build given otherwise: the variable '{variable}' is not as the last build here recorded it", rebuilt, StringComparison.Ordinal);
        Assert.Contains(Every, rebuilt, StringComparison.Ordinal);
        Assert.DoesNotContain("value-", unproved + rebuilt, StringComparison.Ordinal);
    }

    /// <summary>
    /// A read of a CMake file whose variable nothing tells is said by each build, once however often the file makes it, and
    /// starts none from clean whatever variable is another; what says that tests run without building are of another build
    /// says none of it. One whose name the files give has another value of its variable start the build from clean.
    /// </summary>
    [Fact]
    public async Task ACMakeReadNothingTells_IsSaidOnceByEachBuild_AndStartsNoneFromClean()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "cmake", Path = "app", BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] } };
        const string Untold = $"{Leg}: which variable '$ENV{{${{Unknown}}_HOME}}' in 'cmake/Find.cmake' reads cannot all be told, so one that changes starts no build from clean by it";

        BuildRequest Given(string told, string untold)
            => request with { LegEnvironment = new LegEnvironment([], new Dictionary<string, string> { ["0_MY_HOME"] = told, ["0_OUR_HOME"] = untold }) };

        int Said()
        {
            var said = factory.StandardOutput.ToString() + factory.StandardError;

            factory.StandardOutput.GetStringBuilder().Clear();
            factory.StandardError.GetStringBuilder().Clear();

            return said.Split(Untold).Length - 1;
        }

        async Task<string?> BuildAsync(string told, string untold)
        {
            var rebuilt = (await Service(factory, exitCode: 0).BuildAsync(Config(), Given(told, untold), token)).RebuiltFromClean;

            Assert.Equal(1, Said());
            return rebuilt;
        }

        temp.WriteFile(Path.Combine("cmake", "Find.cmake"), "set(A $ENV{${Unknown}_HOME} $ENV{${Unknown}_HOME})\nset(X 0_MY)\nset(B $ENV{${X}_HOME})\n");

        Assert.Null(await BuildAsync("1", "1"));
        Assert.Null(await BuildAsync("1", "2"));
        await Service(factory, exitCode: 0).UnprovedAsync(Config(), Given("1", "2"), token);
        Assert.Equal(0, Said());
        Assert.StartsWith("a build given otherwise: the variable '0_MY_HOME' is not as the last build here recorded it", await BuildAsync("2", "2"), StringComparison.Ordinal);
    }

    /// <summary>
    /// A read of a .NET file by a name made of what a build gives a project beside the tree's files - the name of each
    /// project of the tree, and where the file that reads it is - has another value of each such variable start the build from
    /// clean, and no other's: the first build too, whose own restore writes what the packages of the project give it, has the
    /// next go on from it, as what it read is told again once it ends. Red where the service does not say where each file it
    /// reads is, looks for the build's <c>dotnet</c> elsewhere than its phases find it, or keeps what was told before the
    /// restore: every variable then counts.
    /// </summary>
    /// <param name="onPath">Whether that <c>dotnet</c> is on the PATH; else in a directory a survey found it in off it.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADotnetReadMadeOfAProjectsOwnName_StartsABuildFromCleanByThatVariableAlone(bool onPath)
    {
        using var temp = new TempDirectory();
        using var tools = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "app", BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] } };
        var toolset = BuildVariantTests.Toolset(tools);

        async Task<string?> BuildAsync(string project, string file, string other) => (await Service(factory, exitCode: 0, leaves: [App, "obj/Acme/Acme.csproj.nuget.g.props"]).BuildAsync(
            Config(),
            request with
            {
                LegEnvironment = new LegEnvironment([], new Dictionary<string, string> { ["0_Acme.props"] = project, ["0_Directory.Build.props"] = file, ["0_OUR.props"] = other, ["PATH"] = onPath ? toolset : tools.Path }),
                ProgramDirectories = ProgramDirectories.After(onPath ? [] : [toolset]),
            },
            token)).RebuiltFromClean;

        temp.WriteFile(Path.Combine("src", "Acme.csproj"), "<Project />");
        temp.WriteFile(
            "Directory.Build.props",
            "<Project><Import Project=\"eng/common.tasks\" /><A>$([System.Environment]::GetEnvironmentVariable('0_$(MSBuildProjectName).props'))$([System.Environment]::GetEnvironmentVariable('0_$(MSBuildThisFile)'))</A></Project>");
        temp.WriteFile(Path.Combine("eng", "common.tasks"), "<Project />");

        Assert.Null(await BuildAsync("1", "1", "1"));
        Assert.Null(await BuildAsync("1", "1", "2"));
        // Named as the build's system keeps a variable's one name, in capitals where it takes any case for the same one.
        var system = new HostPlatform().Current;

        Assert.StartsWith($"a build given otherwise: the variable '{EnvironmentVariables.NameOn(system, "0_Acme.props")}' is not as the last build here recorded it", await BuildAsync("2", "1", "2"), StringComparison.Ordinal);
        Assert.StartsWith($"a build given otherwise: the variable '{EnvironmentVariables.NameOn(system, "0_Directory.Build.props")}' is not as the last build here recorded it", await BuildAsync("2", "2", "2"), StringComparison.Ordinal);
    }

    /// <summary>
    /// A file of the tree that a .NET project's file imports by another kind of name is read as any other: another value of a
    /// variable it names starts the next build from clean, as does another content of it. One of its kind that none imports
    /// does neither. Red where the service reads the files of the kinds it knows alone.
    /// </summary>
    [Fact]
    public async Task AFileADotnetProjectImportsByAnotherKindOfName_IsReadAsAnyOther()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "app", BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] } };

        async Task<string?> BuildAsync(string imported, string other) => (await Service(factory, exitCode: 0).BuildAsync(
            Config(),
            request with { LegEnvironment = new LegEnvironment([], new Dictionary<string, string> { ["0_IMPORTED"] = imported, ["0_OTHER"] = other }) },
            token)).RebuiltFromClean;

        void Write(string name, string variable, string more = "")
            => temp.WriteFile(Path.Combine("eng", name), $"<Project><A>$([System.Environment]::GetEnvironmentVariable('{variable}'))</A>{more}</Project>");

        temp.WriteFile("Directory.Build.props", "<Project><Import Project=\"eng/common.tasks\" /></Project>");
        Write("common.tasks", "0_IMPORTED");
        Write("other.tasks", "0_OTHER");

        Assert.Null(await BuildAsync("1", "1"));
        Assert.Null(await BuildAsync("1", "2"));
        Assert.StartsWith("a build given otherwise: the variable '0_IMPORTED' is not as the last build here recorded it", await BuildAsync("2", "2"), StringComparison.Ordinal);

        Write("other.tasks", "0_OTHER", "<B />");
        Assert.Null(await BuildAsync("2", "2"));

        Write("common.tasks", "0_IMPORTED", "<B />");
        Assert.Equal(SaidOtherwise("eng/common.tasks"), await BuildAsync("2", "2"));
    }

    /// <summary>
    /// The file a task of a .NET project's says its code is in is read as that code: another value of a variable it names
    /// starts the next build from clean, as does another content of it, which MSBuild compares with nothing. One like it that
    /// no task names does neither. Red where the service reads the files MSBuild loads alone.
    /// </summary>
    [Fact]
    public async Task TheFileATasksCodeIsIn_IsReadAsAnyOther()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "app", BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] } };

        async Task<string?> BuildAsync(string stamp, string other) => (await Service(factory, exitCode: 0).BuildAsync(
            Config(),
            request with { LegEnvironment = new LegEnvironment([], new Dictionary<string, string> { ["0_STAMP"] = stamp, ["0_OTHER"] = other }) },
            token)).RebuiltFromClean;

        void Write(string name, string variable, string more = "")
            => temp.WriteFile(Path.Combine("eng", name), $"class A {{ string B => Environment.GetEnvironmentVariable(\"{variable}\"); }}{more}\n");

        temp.WriteFile("Directory.Build.props", "<Project><UsingTask TaskName=\"A\" TaskFactory=\"RoslynCodeTaskFactory\"><Task><Code Type=\"Class\" Language=\"cs\" Source=\"$(MSBuildThisFileDirectory)eng/Stamp.cs\" /></Task></UsingTask></Project>");
        Write("Stamp.cs", "0_STAMP");
        Write("Other.cs", "0_OTHER");

        Assert.Null(await BuildAsync("1", "1"));
        Assert.Null(await BuildAsync("1", "2"));
        Assert.StartsWith("a build given otherwise: the variable '0_STAMP' is not as the last build here recorded it", await BuildAsync("2", "2"), StringComparison.Ordinal);

        Write("Other.cs", "0_OTHER", " // more");
        Assert.Null(await BuildAsync("2", "2"));

        Write("Stamp.cs", "0_STAMP", " // more");
        Assert.Equal(SaidOtherwise("eng/Stamp.cs"), await BuildAsync("2", "2"));
    }

    /// <summary>
    /// A .NET build starts from clean where a file that says what there is to build is not what it was - came, changed or is
    /// gone, whatever its date and whether git tracks it or not: MSBuild keeps what it made by it. One git only began to
    /// track was there, as is one git is told to ignore by itself; one it is told to ignore with its directory, which it
    /// then lists nothing of, is told of no more. A source or data that comes or goes is MSBuild's to see, and a CMake build
    /// keeps nothing of either. What a build makes, though git is told to ignore none of it, is no file of the tree's. A
    /// build whose last recorded no list of the tree's files starts from clean.
    /// </summary>
    [Theory]
    [InlineData("dotnet")]
    [InlineData("cmake")]
    public async Task WhatSaysWhatThereIsToBuild_StartsADotnetBuildFromClean_WhereItIsNotWhatItWas(string type)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = type, Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs } };

        async Task ExpectAsync(string? changed)
        {
            LeaveCache(request);
            Assert.Equal(
                type == "cmake" || changed is null ? null : SaidOtherwise(changed),
                (await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
            Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        }

        string Added(string name, int hours, string content = "<Project />")
        {
            var file = temp.WriteFile(name.Replace('/', Path.DirectorySeparatorChar), content);

            File.SetLastWriteTimeUtc(file, HoursFromNow(hours));

            return file;
        }

        async Task GoneAsync(string name)
        {
            File.Delete(temp.Combine(name.Split('/')));
            await ExpectAsync(name);
        }

        await ExpectAsync(null);

        Added("late.props", 1);
        await ExpectAsync("late.props");

        Added("src/early.targets", -2);
        await ExpectAsync("src/early.targets");

        await factory.RunGitAsync(temp.Path, ["add", "--", "late.props", "src/early.targets"], token);
        await ExpectAsync(null);

        await GoneAsync("src/early.targets");
        await GoneAsync("late.props");

        Added("src/App.csproj.user", 1);
        await ExpectAsync("src/App.csproj.user");

        Added("kept/Kept.props", 1);
        await ExpectAsync("kept/Kept.props");

        temp.WriteFile(".gitignore", File.ReadAllText(temp.Combine(".gitignore")) + "\n*.user\nkept/\n");
        await ExpectAsync("kept/Kept.props");

        Added("kept/Kept.props", 2, "<Project></Project>");
        await ExpectAsync(null);

        await GoneAsync("src/App.csproj.user");

        foreach (var (hours, content) in new[] { (-2, "1"), (-1, "2"), (2, "3") })
        {
            Added("src/App.csproj.user", hours, content);
            await ExpectAsync("src/App.csproj.user");
        }

        foreach (var name in new[] { "src/Lib.csproj", "src/my.ruleset", "global.json" })
        {
            Added(name, 1);
            await ExpectAsync(name);
            await GoneAsync(name);
        }

        var beside = Added("src/App_k2v1x0qz_wpftmp.csproj", -2);

        Added("App.sln.DotSettings.user", -2);
        await ExpectAsync(null);

        File.Delete(beside);
        File.Delete(temp.Combine("App.sln.DotSettings.user"));
        await ExpectAsync(null);

        File.Delete(Added("src/Early.cs", -2));
        Added("src/Other.cs", -2);
        Added("src/Other.resx", -2);
        Added("src/.editorconfig", -2);
        Added("build/" + request.Variant.DirectoryName + "/obj/App.csproj.nuget.g.props", -2);
        Added(".harness-config/Directory.Build.props", -2);
        await ExpectAsync(null);

        await KeepInRecordAsync(RecordOf(request, temp), line => !line.StartsWith("tree ", StringComparison.Ordinal), token);
        Assert.Equal(
            "no list to compare: the last build here recorded none of its tree's files, so nothing here can say which are gone, or came",
            (await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        await ExpectAsync(null);
    }

    /// <summary>What is said of a .NET build that starts from clean as <paramref name="changed"/> is not what it was.</summary>
    private static string SaidOtherwise(string changed)
        => $"what there is to build is said otherwise: '{changed}' is not as the last build here read it, and what that build "
            + "made by what it said can stand, however new it is";

    /// <summary>
    /// A .NET build that goes on from one that never finished starts from clean where a file that says what there is to
    /// build, though git does not track it, was written again since that one began, whatever its date and though it says
    /// the same: that one may have read it saying something else. So it does where that cannot be told.
    /// </summary>
    [Fact]
    public async Task AnImportWrittenAgainSinceABuildThatNeverFinished_StartsTheNextFromClean()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs } };
        var own = temp.WriteFile(Path.Combine("src", "App.csproj.user"), "<Project />");

        async Task StopAsync()
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => Service(factory, exitCode: 0, phases: new Seeing(_ => limit.Cancel())).BuildAsync(Config(), request, limit.Token));
        }

        File.SetLastWriteTimeUtc(own, HoursFromNow(-3));
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        foreach (var hours in new[] { -2, 2 })
        {
            await StopAsync();
            File.SetLastWriteTimeUtc(own, HoursFromNow(hours));

            Assert.Equal(
                "what there is to build may have been said otherwise: 'src/App.csproj.user' was written again after the last "
                + "build began, which never finished and may have read it in between, and what that build made by what it said "
                + "can stand, however new it is",
                (await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
            Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        }

        await StopAsync();
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        // After one that finished, what it says is all that counts.
        File.SetLastWriteTimeUtc(own, HoursFromNow(-1));
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        await StopAsync();

        var undated = new UndatedFile(factory.FileSystem, own);

        Assert.Equal(
            $"an undated input: whether 'src/App.csproj.user' was written again since the last build began could not be told: {UndatedFile.Refusal.TrimEnd('.')}",
            (await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, fileSystem: undated))).RebuiltFromClean);
    }

    /// <summary>Answers everything but when one file was written.</summary>
    private sealed class UndatedFile(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        public const string Refusal = "Its date is out of reach.";

        public override DateTime LastWriteTimeUtc(string path) => Path.GetFullPath(path) == file ? throw new IOException(Refusal) : base.LastWriteTimeUtc(path);
    }

    /// <summary>
    /// A build starts from clean where a link of its tree leads elsewhere than it did, to a file or a directory, or where one
    /// took the place of what was there or left another in its own, whatever any date says: a build system asks the date
    /// of what is there now, and no more. One to a file that came, or is gone, is told of as any other file is; and so is
    /// one to a directory but where CMake builds, for nothing lists what a compile there can find below it.
    /// </summary>
    [Theory]
    [InlineData("cmake")]
    [InlineData("dotnet")]
    public async Task ALinkThatLeadsElsewhere_StartsItsBuildFromClean(string type)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = type, Path = ".", BuildOutputs = tracked.Project.BuildOutputs } };
        var link = temp.Combine("src", "impl.txt");
        var directory = temp.Combine("src", "chosen");

        foreach (var name in new[] { "a", "b" })
        {
            File.SetLastWriteTimeUtc(temp.WriteFile(name + ".txt", "impl"), HoursFromNow(2));
            File.SetLastWriteTimeUtc(outside.WriteFile(Path.Combine(name, "impl.txt"), "impl"), HoursFromNow(2));
        }

        void Leads(string to)
        {
            File.Delete(link);
            TestLinks.OrSkip(() => File.CreateSymbolicLink(link, to));
        }

        Task ExpectAsync(string? link) => ExpectWhyAsync(
            link is null
                ? null
                : $"a link that leads elsewhere: '{link}' was not the link it is as the last build here began, or is none now, "
                    + "and a build system asks only the date of what is there");

        async Task ExpectWhyAsync(string? why)
        {
            LeaveCache(request);
            Assert.Equal(why, (await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
            Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        }

        await ExpectAsync(null);

        Leads(temp.Combine("a.txt"));
        await ExpectAsync(null);

        Leads(temp.Combine("b.txt"));
        await ExpectAsync("src/impl.txt");

        // The same file, by another path.
        Leads(Path.Combine("..", "b.txt"));
        await ExpectAsync(null);

        File.Delete(link);
        File.WriteAllText(link, "impl");
        await ExpectAsync("src/impl.txt");

        Leads(temp.Combine("nothing.txt"));
        await ExpectAsync("src/impl.txt");
        await factory.RunGitAsync(temp.Path, ["add", "--", "src"], token);
        await ExpectAsync(null);

        Leads(outside.Combine("a", "impl.txt"));
        await ExpectAsync("src/impl.txt");

        // Round to itself, which leads nowhere.
        Leads(link);
        await ExpectAsync("src/impl.txt");

        File.Delete(link);
        await ExpectAsync(null);

        TestLinks.DirectoryLink(directory, outside.Combine("a"));
        await ExpectWhyAsync(
            type == "cmake"
                ? "a link to a directory that came, or is gone: 'src/chosen', and nothing lists what can be found below one"
                : null);

        Directory.Delete(directory);
        TestLinks.DirectoryLink(directory, outside.Combine("b"));
        await ExpectAsync("src/chosen");

        Directory.Delete(directory);
        temp.WriteFile(Path.Combine("src", "chosen", "impl.txt"), "impl");
        await ExpectAsync("src/chosen");

        // To nothing, until a directory comes there, and once it is gone.
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(temp.Combine("src", "later"), outside.Combine("later")));
        await ExpectAsync(null);

        outside.WriteFile(Path.Combine("later", "impl.txt"), "impl");
        await ExpectAsync("src/later");

        Directory.Delete(outside.Combine("later"), recursive: true);
        await ExpectAsync("src/later");
    }

    /// <summary>
    /// A link of the tree whose walk meets a place it could not see past is never recorded as leading nowhere - a change
    /// behind it would then be missed by every build after - nor built from clean through it: the build raises it, naming
    /// the place, for the leg to refuse the run.
    /// </summary>
    [Fact]
    public async Task ALinkOfTheTreeUntoldPastAPlace_IsRaised_NeverRecordedAsLeadingNowhere()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var link = temp.Combine("src", "impl.txt");

        TestLinks.OrSkip(() => File.CreateSymbolicLink(link, outside.WriteFile("impl.txt", "impl")));

        var untold = new UntoldPast(factory.FileSystem, link);
        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, fileSystem: untold)));

        Assert.Equal(untold.Message(Path.Combine(temp.Path, "src/impl.txt")), raised.Message);
        Assert.Null(BuildRecord.In(factory.FileSystem, request.BuildDirectory));
    }

    /// <summary>
    /// A link in the build directory whose walk meets a place it could not see past is never read as an unreadable build
    /// directory, to start from clean through it: the build that would go on from the last one raises it, naming the place,
    /// for the leg to refuse the run, and leaves what the last one built as it was.
    /// </summary>
    [Fact]
    public async Task ALinkInTheBuildDirectoryUntoldPastAPlace_IsRaised_NeverReadAsAnUnreadableDirectory()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        var link = Path.Combine(request.BuildDirectory, "deps");
        TestLinks.DirectoryLink(link, outside.Path);
        var untold = new UntoldPast(factory.FileSystem, link);
        var recorded = File.ReadAllText(Path.Combine(request.BuildDirectory, BuildRecord.FileName));

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, fileSystem: untold)));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Place, raised.Place);
        Assert.Equal(recorded, File.ReadAllText(Path.Combine(request.BuildDirectory, BuildRecord.FileName)));
    }

    /// <summary>
    /// A file a step of the last build reads, where a link on the way to it leads past a place the walk could not see past,
    /// is never read as what was built here could not be told, to start from clean through it: the build that goes on from
    /// the last one raises it once it has read the build directory, naming the place, for the leg to refuse the run - and
    /// leaves what the last one built as it was.
    /// </summary>
    [Fact]
    public async Task AFileAStepReadsUntoldPastAPlace_IsRaisedByTheBuildThatGoesOn_NeverBuiltFromCleanThrough()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [], Configuring = () => LeaveCache(request) };
        var link = outside.Combine("linked");

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases))).Verdict.Verdict);

        outside.WriteFile(Path.Combine("real", "x.h"), "x");
        TestLinks.DirectoryLink(link, outside.Combine("real"));
        Leave(request, NinjaDependencyCheck.ManifestFileName, $"rule make\n  command = make\nbuild out: make {NinjaSpelt(Path.Combine(link, "x.h"))}\n");
        Leave(request, "out", "made");

        var untold = new UntoldPast(factory.FileSystem, link);
        var recorded = File.ReadAllText(Path.Combine(request.BuildDirectory, BuildRecord.FileName));
        var started = phases.Started.Count;
        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, fileSystem: untold)));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Place, raised.Place);
        Assert.Equal(started, phases.Started.Count);
        Assert.Equal(recorded, File.ReadAllText(Path.Combine(request.BuildDirectory, BuildRecord.FileName)));
    }

    /// <summary>
    /// A link that comes in the build directory as a build that goes on from the last one configures, and whose walk meets
    /// a place it could not see past, is never read as what this build made could not be told, to start from clean through
    /// it: the build raises it as it holds what the last one made to what the configure left, naming the place, for the leg
    /// to refuse the run - and builds nothing.
    /// </summary>
    [Fact]
    public async Task ALinkThatCameInTheBuildDirectoryUntoldPastAPlace_IsRaisedAsTheBuildSettles_NeverBuiltFromCleanThrough()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [], Configuring = () => LeaveCache(request) };
        var link = Path.Combine(request.BuildDirectory, "deps");
        var linked = false;

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases))).Verdict.Verdict);

        phases.Configuring = () =>
        {
            LeaveCache(request);

            // Once: what a build from clean through it configures finds none there.
            if (!linked)
            {
                linked = true;
                TestLinks.DirectoryLink(link, outside.Path);
            }
        };

        var untold = new UntoldPast(factory.FileSystem, link);
        var started = phases.Started.Count;
        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, fileSystem: untold)));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Place, raised.Place);
        Assert.Equal(["-S"], phases.Started.Skip(started).Select(arguments => arguments[0]));
    }

    /// <summary>
    /// What a CMake build says it makes, where a link on the way to it leads past a place the walk could not see past, is
    /// never read as what could not be read, to warn of and pass: the build that passed raises it, naming the place, for
    /// the leg to refuse the run.
    /// </summary>
    [Fact]
    public async Task WhatABuildMakesUntoldPastAPlace_IsRaisedOnceItPassed_NeverWarnedOfAsUnread()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var link = outside.Combine("linked");
        var phases = new ConfiguringRunner("GNU", "13.2.0")
        {
            Reads = [],
            Target = $$"""{ "artifacts": [ { "path": "{{Path.Combine(link, "app").Replace('\\', '/')}}" } ] }""",
        };

        TestLinks.DirectoryLink(link, Directory.CreateDirectory(outside.Combine("real")).FullName);

        var untold = new UntoldPast(factory.FileSystem, link);
        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, fileSystem: untold)));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Place, raised.Place);
        Assert.Equal(["-S", "--build"], phases.Started.Select(arguments => arguments[0]));
    }

    /// <summary>
    /// What a configure read that is a link of the tree, whose walk meets a place it could not see past, is never taken for
    /// what was written since the build began - which would have the next build configure without its cache through it:
    /// the build raises it as the configure passed, naming the place, for the leg to refuse the run - and builds nothing.
    /// </summary>
    [Fact]
    public async Task WhatTheConfigureReadUntoldPastAPlace_IsRaised_NeverTakenForWrittenSince()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        // Below the build directory, which the tree's own walk leaves to the build: made by the configure, as one it fetches.
        var link = Path.Combine(request.BuildDirectory, "vendor");
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [link.Replace('\\', '/')], Configuring = () => TestLinks.DirectoryLink(link, outside.Path) };

        var untold = new UntoldPast(factory.FileSystem, link);
        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, fileSystem: untold)));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Place, raised.Place);
        Assert.Equal(["-S"], phases.Started.Select(arguments => arguments[0]));
    }

    /// <summary>
    /// An input that changed since the last build, where the link it now is leads past a place the walk could not see
    /// past, is never read as an input that could not be dated, to start from clean through it: the build that would go on
    /// from the last one raises it as it dates the change, naming the place, for the leg to refuse the run - and leaves what
    /// the last one built as it was.
    /// </summary>
    [Fact]
    public async Task AChangedInputUntoldPastAPlace_IsRaisedAsItIsDated_NeverReadAsUndated()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var input = temp.Combine("src", "app.cpp");

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);
        await EditAsync(temp, "src/app.cpp", "int main(){ return 1; }\n", HoursFromNow(2), token);

        var untold = new UntoldPast(factory.FileSystem, input);
        var recorded = File.ReadAllText(Path.Combine(request.BuildDirectory, BuildRecord.FileName));
        var raised = await Assert.ThrowsAsync<UntoldPathException>(
            () => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, fileSystem: new SaidALink(untold, input))));

        // Once: dated as the change, and never again by a build from clean that the undated input would have started.
        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Message(Path.Combine(temp.Path, "src/app.cpp")), raised.Message);
        Assert.Equal(recorded, File.ReadAllText(Path.Combine(request.BuildDirectory, BuildRecord.FileName)));
    }

    /// <summary>
    /// A file that says what there is to build, where the link it now is leads past a place the walk could not see past,
    /// is never read as one whose writing since a build that never finished could not be told, to start from clean through
    /// it: the build that would go on raises it, naming the place, for the leg to refuse the run - and leaves what the last
    /// one built as it was.
    /// </summary>
    [Fact]
    public async Task AnImportUntoldPastAPlaceSinceABuildThatNeverFinished_IsRaised_NeverReadAsUndated()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs } };
        var own = temp.WriteFile(Path.Combine("src", "App.csproj.user"), "<Project />");

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => Service(factory, exitCode: 0, phases: new Seeing(_ => limit.Cancel())).BuildAsync(Config(), request, limit.Token));
        }

        var untold = new UntoldPast(factory.FileSystem, own);
        var recorded = File.ReadAllText(Path.Combine(request.BuildDirectory, BuildRecord.FileName));
        var raised = await Assert.ThrowsAsync<UntoldPathException>(
            () => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, fileSystem: new SaidALink(untold, own))));

        // Once: as whether it was written again is asked, and never again by a build from clean the doubt would have started.
        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Place, raised.Place);
        Assert.Equal(recorded, File.ReadAllText(Path.Combine(request.BuildDirectory, BuildRecord.FileName)));
    }

    /// <summary>
    /// An input whose link leads past a place the walk could not see past is never left out of when the files a build
    /// begins from were last written, as one whose time could not be read: the build raises it as it begins, naming the
    /// place, for the leg to refuse the run - and records nothing and starts no phase.
    /// </summary>
    [Fact]
    public async Task AnInputUntoldPastAPlaceAsABuildBegins_IsRaised_NeverLeftUndated()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var input = temp.Combine("src", "app.cpp");
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };

        var untold = new UntoldPast(factory.FileSystem, input);
        var raised = await Assert.ThrowsAsync<UntoldPathException>(
            () => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, fileSystem: new SaidALink(untold, input))));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Place, raised.Place);
        Assert.Null(BuildRecord.In(factory.FileSystem, request.BuildDirectory));
        Assert.Empty(phases.Started);
    }

    /// <summary>
    /// A build directory with no record whose files lead past a place the walk could not see past, as whether it holds
    /// anything is asked, raises that place - never an unreadable directory started from clean through it - before any
    /// phase starts.
    /// </summary>
    [Fact]
    public async Task ADirectoryWithNoRecordUntoldPastAPlace_IsRaised_NeverStartedFromCleanAsUnreadable()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };

        Directory.CreateDirectory(request.BuildDirectory);

        var untold = new UntoldOn(factory.FileSystem, nameof(IFileSystem.EnumerateWrittenFiles), request.BuildDirectory);
        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, fileSystem: untold)));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Empty(phases.Started);
    }

    /// <summary>
    /// A file of the tree gone since the last build, where the build directory's files lead past a place the walk could not
    /// see past as whether it holds a copy of the file is asked, raises that place - never an unreadable directory started
    /// from clean through it - and leaves what the last build made as it was, no phase started.
    /// </summary>
    [Fact]
    public async Task AFileGoneWhereTheBuildDirectoryIsUntoldPastAPlace_IsRaised_NeverStartedFromCleanAsUnreadable()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        temp.WriteFile(Path.Combine("data", "Case.txt"), "data");
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        File.Delete(temp.Combine("data", "Case.txt"));
        LeaveCache(request);

        var recorded = File.ReadAllText(Path.Combine(request.BuildDirectory, BuildRecord.FileName));
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };
        var untold = new UntoldOn(factory.FileSystem, nameof(IFileSystem.EnumerateWrittenFiles), request.BuildDirectory);
        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, fileSystem: untold)));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Empty(phases.Started);
        Assert.Equal(recorded, File.ReadAllText(Path.Combine(request.BuildDirectory, BuildRecord.FileName)));
    }

    /// <summary>
    /// What a build left in its directory, surveyed as it finishes, where its files lead past a place the walk could not see
    /// past, raises that place - never a directory whose files could not be read, said and gone on past.
    /// </summary>
    [Fact]
    public async Task WhatABuildLeftUntoldPastAPlace_IsRaisedAsItFinishes_NeverSurveyedAsUnreadable()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var untold = new UntoldOn(factory.FileSystem, nameof(IFileSystem.EnumerateWrittenFiles), request.BuildDirectory);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, fileSystem: untold)));

        Assert.Same(Assert.Single(untold.Raised), raised);
    }

    /// <summary>
    /// A file the last configure read, where it now leads past a place the walk could not see past, raises that place as
    /// the build asks whether it changed - never a file whose content cannot be told, configured again through it - before
    /// any phase starts.
    /// </summary>
    [Fact]
    public async Task AFileTheConfigureReadUntoldPastAPlace_IsRaisedAsItIsAskedAgain_NeverConfiguredAgainThrough()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var read = outside.WriteFile("toolchain.cmake", "set(X 1)\n");

        Assert.Null((await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: new ConfiguringRunner("GNU", "13.2.0") { Reads = [read.Replace('\\', '/')] }))).RebuiltFromClean);

        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [read.Replace('\\', '/')] };
        var untold = new UntoldOn(factory.FileSystem, nameof(IFileSystem.OpenRead), read);
        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, fileSystem: untold)));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Empty(phases.Started);
    }

    /// <summary>
    /// A file that defines the build, read as the tree is compared with the last build's, where it leads past a place the
    /// walk could not see past, raises that place - never a tree that could not be read, gone on from the last build as
    /// though nothing were known of it - before any phase starts.
    /// </summary>
    [Fact]
    public async Task AFileThatDefinesTheBuildUntoldPastAPlace_IsRaisedAsTheTreeIsCompared_NeverGoneOnFrom()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var definition = temp.WriteFile("CMakeLists.txt", "project(app)\n");

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        LeaveCache(request);

        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };
        var untold = new UntoldOn(factory.FileSystem, nameof(IFileSystem.OpenRead), definition);
        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, fileSystem: untold)));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Empty(phases.Started);
    }

    /// <summary>
    /// A build that failed, where saying that it ended leads past a place the walk could not see past, raises that place -
    /// never what it made said to be unkept, warned of and gone on past.
    /// </summary>
    [Fact]
    public async Task ABuildThatFailedUntoldPastAPlaceAsItEnds_IsRaised_NeverWarnedOfAsUnkept()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs } };
        var runner = new Seeing(started => MSBuildWords.Say(
            MSBuildWords.In(request.BuildDirectory, started.Arguments.Single(argument => argument.StartsWith("-p:DssHarnessMade=", StringComparison.Ordinal))),
            temp.Combine("a", "T.csproj"),
            Path.GetFullPath(Path.Combine(request.BuildDirectory, "bin", "T.dll")))) { ExitCode = 2 };
        var building = MSBuildWitness.SavedOf(request.TreeRoot, request.BuildDirectory, DotnetAdapter.Built(request.TreeRoot, request.Project)) + ".building";
        var untold = new UntoldOn(factory.FileSystem, nameof(IFileSystem.Hold), building);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: runner, fileSystem: untold)));

        Assert.Same(Assert.Single(untold.Raised), raised);
    }

    /// <summary>
    /// What make says a compile read, where its records lead past a place the walk could not see past, raises that place as
    /// a file that came is weighed - never records that could not be read, taken for a make that says nothing.
    /// </summary>
    [Fact]
    public async Task WhatMakeSaysItsCompilesReadUntoldPastAPlace_IsRaised_NeverTakenForNothingSaid()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };
        var ninja = new RecordingRunner(Compiled(request, "app.o", "src/app.cpp"));

        await EditAsync(temp, "src/app.cpp", "#include <config.h>\n", HoursFromNow(-1), token);
        await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, dependencies: ninja));
        Assert.Null((await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, dependencies: ninja))).RebuiltFromClean);
        LeaveCache(request, "Unix Makefiles");
        LeaveCompile(request, "Unix Makefiles", "app.o", "src/app.cpp", "-Isrc/../src -Isrc/inc");
        temp.WriteFile(Path.Combine("src", "config.h"));

        var untold = new UntoldOn(factory.FileSystem, nameof(IFileSystem.OpenRead), Path.Combine(request.BuildDirectory, "CMakeFiles", "TargetDirectories.txt"));
        var raised = await Assert.ThrowsAsync<UntoldPathException>(
            () => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, dependencies: ninja, fileSystem: untold)));

        Assert.Same(Assert.Single(untold.Raised), raised);
    }

    /// <summary>
    /// The builds the tree's legs keep under its build root, listed as the tree is compared with the last build's, where
    /// that root leads past a place the walk could not see past, raise that place - never builds that could not be listed,
    /// passed over as none.
    /// </summary>
    [Fact]
    public async Task TheLegsBuildsUntoldPastAPlace_AreRaisedAsTheTreeIsCompared_NeverPassedOverAsNone()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        LeaveCache(request);

        var untold = new UntoldOn(factory.FileSystem, nameof(IFileSystem.EnumerateDirectories), Path.Combine(request.TreeRoot, VariantKey.BuildRootName));
        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, fileSystem: untold)));

        Assert.Same(Assert.Single(untold.Raised), raised);
    }

    /// <summary>
    /// The file system given, save that one file of the tree, which is no link, is said to be one where a build asks
    /// whether it is before it dates it (<c>IsLink</c>), and by nothing that looks at it whole as the tree's walk and the
    /// fingerprints do (<c>StandingOf</c>, <c>KindOf</c>): as a link put in its place once those looked, which the dating
    /// meets first.
    /// </summary>
    /// <param name="inner">The file system every member passes through to.</param>
    /// <param name="file">The file said to be a link.</param>
    private sealed class SaidALink(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        public override bool IsLink(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase) || base.IsLink(path);
    }

    /// <summary>
    /// An input that is a link is dated by the earlier of its own date and that of what it leads to, as build systems
    /// differ in which they ask.
    /// </summary>
    [Theory]
    [InlineData(-2, 2, true)]
    [InlineData(2, -2, true)]
    [InlineData(2, 2, false)]
    public async Task AnInputThatIsALink_IsDatedByTheEarlierOfTheTwoDates(int link, int target, bool rebuilds)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var linked = temp.Combine("src", "app.cpp");
        var file = outside.WriteFile("app.cpp", "int main(){ return 1; }");

        File.Delete(linked);
        TestLinks.OrSkip(() => File.CreateSymbolicLink(linked, file));
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        await File.WriteAllTextAsync(file, "int main(){ return 2; }", token);
        File.SetLastWriteTimeUtc(file, HoursFromNow(target));
        File.SetLastWriteTimeUtc(linked, HoursFromNow(link));
        Assert.Equal(
            (link > 0, target > 0),
            (new FileInfo(linked).LastWriteTimeUtc > DateTime.UtcNow, new FileInfo(file).LastWriteTimeUtc > DateTime.UtcNow));

        var rebuilt = (await BuildOnceAsync(factory, request, token)).RebuiltFromClean;

        Assert.Equal(rebuilds, rebuilt?.StartsWith("a change a build system could miss: 'src/app.cpp' differs from what ", StringComparison.Ordinal) == true);
        Assert.Equal(rebuilds, rebuilt is not null);
    }

    /// <summary>
    /// A .NET build that a package feed refused for want of a sign-in says, inside the isolation, that the feed's credentials
    /// are hidden there and what lets it restore; outside it, where nothing is hidden, its failure is what it was.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARestoreAFeedRefused_SaysInsideTheIsolation_ThatItsSignInIsHidden(bool isolated)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs } };
        var refused = new Printing(
            1,
            "App.csproj : error NU1301: Unable to load the service index for source https://one:secret@feed.example/v3/index.json.\n"
                + "App.csproj : error NU1301:   Response status code does not indicate success: 401 (Unauthorized).\n"
                + "Time Elapsed 00:00:01.00\n");
        const string Hidden = "; the package feed 'https://feed.example/v3/index.json' asked for a sign-in, and no credential of the user's for a feed is given to what the agents write: ";

        using var held = isolated ? PhaseIsolation.Enter(new ProcessIsolation(new PassThroughMechanism(), IsolationProfile.Nothing), WindowsDouble.Disks()) : null;

        var result = await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 1, phases: refused));

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.Equal(isolated, result.Verdict.Detail.Contains(Hidden, StringComparison.Ordinal));
        Assert.StartsWith("build exited 1", result.Verdict.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a leg's build makes is no file of its tree's, though git ignores none of it, and however the directory that
    /// holds the builds is spelled where the file system finds it by any spelling.
    /// </summary>
    [Fact]
    public async Task WhatALegsBuildMakes_IsNoFileOfItsTrees_HoweverItsDirectoryIsSpelled()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs } };

        File.WriteAllText(temp.Combine(".gitignore"), string.Empty);
        Directory.CreateDirectory(temp.Combine("Build"));
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        var made = Path.Combine(request.BuildDirectory, "obj", "App.csproj.nuget.g.props");

        Directory.CreateDirectory(Path.GetDirectoryName(made)!);
        File.WriteAllText(made, "<Project />");
        File.SetLastWriteTimeUtc(made, HoursFromNow(-2));
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        File.Delete(made);
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        Assert.DoesNotContain(BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Tree!.Keys, path => path.EndsWith(".g.props", StringComparison.Ordinal));
    }

    /// <summary>
    /// The files of a repository in the tree - one git only finds there, or one it tracks, as a submodule is - are the
    /// tree's: a build starts from clean where an import of it is gone, and a variable one names is recorded. So are those
    /// of one whose own <c>.git</c> leads nowhere, and of one whose index git cannot read, or reads as another repository's,
    /// each of which it would add. One that a link leads to is another tree.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFilesOfARepositoryInTheTree_AreTheTrees(bool asSubmodule)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs } };
        var named = Environment.GetEnvironmentVariable("PATHEXT") is null ? "HOME" : "PATHEXT";

        Assert.SkipWhen(Environment.GetEnvironmentVariable(named) is null, $"this process has no variable '{named}'");

        async Task<string> RepositoryAsync(string root)
        {
            Directory.CreateDirectory(Path.Combine(root, "deep"));
            await File.WriteAllTextAsync(Path.Combine(root, "kept.props"), $"<Project A=\"$({named})\" />", token);
            await File.WriteAllTextAsync(Path.Combine(root, "deep", "gone.props"), "<Project />", token);
            await factory.InitializeGitRepositoryAsync(root, token);

            return root;
        }

        IEnumerable<string> Files() => BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Tree!.Keys;

        var inner = await RepositoryAsync(temp.Combine("libs", "inner"));

        await RepositoryAsync(Path.Combine(inner, "more"));
        await RepositoryAsync(outside.Path);

        if (asSubmodule)
        {
            await factory.RunGitAsync(inner, ["add", "--", "more"], token);
            await factory.RunGitAsync(temp.Path, ["add", "--", "libs"], token);
        }

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        Assert.Equal(
            [
                "libs/inner/README.md", "libs/inner/deep/gone.props", "libs/inner/kept.props",
                "libs/inner/more/README.md", "libs/inner/more/deep/gone.props", "libs/inner/more/kept.props",
            ],
            Files().Where(path => path.StartsWith("libs/", StringComparison.Ordinal)).Order(StringComparer.Ordinal));

        Assert.Contains($"the variable '{EnvironmentVariables.NameOn(new HostPlatform().Current, named)}'", BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Given.Keys);

        foreach (var gone in new[] { "libs/inner/deep/gone.props", "libs/inner/more/deep/gone.props" })
        {
            File.Delete(temp.Combine(gone.Split('/')));
            Assert.Equal(SaidOtherwise(gone), (await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
            Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        }

        TestLinks.DirectoryLink(temp.Combine("libs", "linked"), outside.Path);
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        Assert.DoesNotContain(Files(), path => path.StartsWith("libs/linked/", StringComparison.Ordinal));

        var git = Path.Combine(inner, "more", ".git");
        var index = await File.ReadAllBytesAsync(Path.Combine(git, "index"), token);

        await File.WriteAllTextAsync(Path.Combine(git, "index"), "no index", token);
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        Assert.Contains("libs/inner/more/kept.props", Files());

        await File.WriteAllBytesAsync(Path.Combine(git, "index"), index, token);
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        var other = Path.Combine(inner, "other");

        Directory.CreateDirectory(other);
        await File.WriteAllTextAsync(Path.Combine(other, "other.txt"), "other", token);

        if ((await factory.GitClient.RunAsync(other, ["init", "--quiet", "--object-format=sha256", "."], cancellationToken: token)).ExitCode == 0)
        {
            await factory.RunGitAsync(other, ["add", "--", "other.txt"], token);
            Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
            Assert.Equal(["libs/inner/other/other.txt"], Files().Where(path => path.StartsWith("libs/inner/other/", StringComparison.Ordinal)));
        }

        Directory.Move(git, outside.Combine("git"));
        await File.WriteAllTextAsync(git, "gitdir: nowhere", token);
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        Assert.Contains("libs/inner/more/kept.props", Files());
    }

    /// <summary>
    /// A build in a tree isolated work writes has nobody look at another machine a <c>.git</c> of the tree names, as its inputs are told -
    /// by its name, by way of a link in the tree, or by the common directory a git directory names. What stands beside it is an input.
    /// </summary>
    /// <param name="form">How it is named.</param>
    [Theory]
    [InlineData("a record there")]
    [InlineData("a link to a record there")]
    [InlineData("a common directory there")]
    public async Task AGitNamingAShare_HasNobodyLookThere_AsABuildsInputsAreTold(string form)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows takes such a name for a share.");

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (_, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs } };
        var pins = new Core.Git.GitDirectoryPins();
        var factory = new HarnessFactory(pins: pins);
        var root = request.TreeRoot;

        pins.Pin(root, Path.Combine(root, ".git"), Path.Combine(root, ".git"), written: [root]);

        var made = Directory.CreateDirectory(temp.Combine("made")).FullName;
        await File.WriteAllTextAsync(Path.Combine(made, "new.props"), "<Project />", token);

        switch (form)
        {
            case "a record there":
                await File.WriteAllTextAsync(Path.Combine(made, ".git"), $"gitdir: {ShareListener.Name}/worktrees/a\n", token);
                break;

            case "a link to a record there":
                TestLinks.OrSkip(() => Directory.CreateSymbolicLink(Path.Combine(made, "led"), @"\\localhost\pipe"));
                await File.WriteAllTextAsync(Path.Combine(made, ".git"), "gitdir: led/worktrees/a\n", token);
                break;

            default:
                Directory.CreateDirectory(Path.Combine(made, ".git", "objects"));
                Directory.CreateDirectory(Path.Combine(made, ".git", "refs"));
                await File.WriteAllTextAsync(Path.Combine(made, ".git", "HEAD"), "ref: refs/heads/x\n", token);
                await File.WriteAllTextAsync(Path.Combine(made, ".git", "commondir"), ShareListener.Name + "\n", token);
                break;
        }

        using var share = await ShareListener.StartAsync(token);

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        Assert.Contains("made/new.props", BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Tree!.Keys);
        Assert.Empty(await share.HeardAsync(token));
    }

    /// <summary>
    /// git is asked of a tree alone where no repository is in it, as often as it was before one could be: where one is, it is
    /// asked twice more for each, and once for the person's rules, each time the tree is listed.
    /// </summary>
    [Fact]
    public async Task GitIsAskedMore_OnlyWhereARepositoryIsInTheTree()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (_, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs } };
        CountingProcesses? processes = null;
        var factory = new HarnessFactory(processes: inner => processes = new CountingProcesses(inner));

        async Task<IReadOnlyList<string>> AskedAsync()
        {
            var before = processes!.Started.Count;

            Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

            return [.. processes.Started.Skip(before).Select(CountingProcesses.Named)];
        }

        await AskedAsync();

        var alone = await AskedAsync();
        var listings = alone.Count(asked => asked == "git ls-files");

        Assert.DoesNotContain("git config", alone);

        Directory.CreateDirectory(temp.Combine("libs", "inner"));
        await File.WriteAllTextAsync(temp.Combine("libs", "inner", "text"), "text", token);
        await factory.InitializeGitRepositoryAsync(temp.Combine("libs", "inner"), token);

        var both = await AskedAsync();
        var listed = both.Count(asked => asked == "git config");

        Assert.InRange(listed, 1, listings);
        Assert.Equal(
            alone.Concat(Enumerable.Repeat("git config", listed)).Concat(Enumerable.Repeat("git ls-files", 2 * listed)).Order(StringComparer.Ordinal),
            both.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The files of another worktree of the tree's own repository are that worktree's, though it is in the tree, as an agent
    /// can keep one there: what is built or written in it is nothing to a build here. So it is from a worktree that another
    /// is in, and of one of another repository, which is that one's.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWorktreeInTheTree_OfItsOwnRepositoryOrAnother_IsNoneOfTheTree(bool fromAWorktree)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var root = temp.Path;

        if (fromAWorktree)
        {
            root = outside.Combine("tree");
            await factory.RunGitAsync(temp.Path, ["worktree", "add", "--quiet", "--detach", root], token);
        }

        var request = tracked with
        {
            TreeRoot = root,
            Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs },
        };
        var within = Path.Combine(root, "agents", "one");
        var other = outside.Combine("other");

        await factory.RunGitAsync(root, ["worktree", "add", "--quiet", "--detach", within], token);
        Directory.CreateDirectory(other);
        await factory.InitializeGitRepositoryAsync(other, token);
        await factory.RunGitAsync(other, ["worktree", "add", "--quiet", "--detach", Path.Combine(root, "theirs")], token);

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        Assert.DoesNotContain(BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Tree!.Keys, path => path.StartsWith("agents/", StringComparison.Ordinal));
        Assert.DoesNotContain(BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Tree!.Keys, path => path.StartsWith("theirs/", StringComparison.Ordinal));

        await File.WriteAllTextAsync(Path.Combine(within, "Directory.Build.props"), "<Project />", token);
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        await File.WriteAllTextAsync(Path.Combine(root, "theirs", "Directory.Build.props"), "<Project />", token);
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
    }

    /// <summary>A directory whose <c>.git</c> file names the record of a worktree elsewhere is none of the repository's worktrees: what is in it is the tree's.</summary>
    [Fact]
    public async Task ADirectoryNamingAnotherWorktreesRecord_IsOfTheTree()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs } };
        await factory.RunGitAsync(temp.Path, ["worktree", "add", "--quiet", "--detach", temp.Combine("agents", "one")], token);
        temp.WriteFile(Path.Combine("agents", "two", ".git"), await File.ReadAllTextAsync(temp.Combine("agents", "one", ".git"), token));
        temp.WriteFile(Path.Combine("agents", "two", "Directory.Build.props"), "<Project />");

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        var files = BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Tree!.Keys;
        Assert.Contains("agents/two/Directory.Build.props", files);
        Assert.DoesNotContain(files, path => path.StartsWith("agents/one/", StringComparison.Ordinal));
    }

    /// <summary>
    /// The files of an agent's tree are that tree's, though it stands in the main checkout at a worktrees root git is not told
    /// to ignore and is a repository of its own: what is written in it is nothing to the main checkout's build. The same
    /// repository that borrows another's objects, or is marked and borrows none, is the tree's as any in it is.
    /// </summary>
    [Fact]
    public async Task AnAgentsRepositoryInTheTree_IsNoneOfIt()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs } };
        var main = (await factory.GitClient.GetMainWorktreeAsync(temp.Path, token))!.Path;

        async Task<string> MadeAsync(string from, string name)
        {
            var path = Path.Combine(main, "agents", "o1", name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var made = await new AgentRepositories(factory.GitClient, factory.FileSystem).MakeAsync(from, WorktreeAddress.Nested("o1", name), path, token);
            Assert.True(made.Failure is null, made.Failure?.Message);
            return path;
        }

        var agents = await MadeAsync(main, "a");
        var other = outside.Combine("other");
        Directory.CreateDirectory(other);
        await factory.InitializeGitRepositoryAsync(other, token);
        await MadeAsync((await factory.GitClient.GetMainWorktreeAsync(other, token))!.Path, "theirs");
        var parted = await MadeAsync(main, "parted");
        await factory.RunGitAsync(parted, ["repack", "--quiet", "-a", "-d"], token);
        File.Delete(Path.Combine(parted, ".git", "objects", "info", "alternates"));

        IEnumerable<string> Inputs() => BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Tree!.Keys;

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        Assert.DoesNotContain(Inputs(), path => path.StartsWith("agents/o1/a/", StringComparison.Ordinal));
        Assert.Contains("agents/o1/theirs/README.md", Inputs());
        Assert.Contains(Inputs(), path => path.StartsWith("agents/o1/parted/", StringComparison.Ordinal));

        await File.WriteAllTextAsync(Path.Combine(agents, "Directory.Build.props"), "<Project />", token);
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        await File.WriteAllTextAsync(Path.Combine(parted, "Directory.Build.props"), "<Project />", token);
        Assert.Equal(SaidOtherwise("agents/o1/parted/Directory.Build.props"), (await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
    }

    /// <summary>
    /// A repository in the tree whose configuration the tool cannot read as an agent's, or whose .git is a link, as some tools
    /// that keep many repositories make one, is the tree's as any in it is: its files are the build's, and the next build goes
    /// on from what is there.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARepositoryInTheTree_WhoseMarkCannotBeRead_IsTheTrees(bool linked)
    {
        Assert.SkipWhen(linked && OperatingSystem.IsWindows(), "Making a link needs a right on Windows that a test is not given.");

        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs } };
        var nested = temp.Combine("nested");
        Directory.CreateDirectory(nested);
        await factory.InitializeGitRepositoryAsync(nested, token);
        var git = Path.Combine(nested, ".git");

        if (linked)
        {
            Directory.Move(git, outside.Combine("kept"));
            Directory.CreateSymbolicLink(git, outside.Combine("kept"));
        }
        else
        {
            await File.AppendAllTextAsync(Path.Combine(git, "config"), "[harness]\n\tmainCheckout = \"open\n", token);
        }

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        Assert.Contains(BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Tree!.Keys, path => path.StartsWith("nested/", StringComparison.Ordinal));
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
    }

    /// <summary>
    /// What says which project each thing was made of is forgotten with what was made, though nothing records a build there
    /// and the directory is kept, as it holds nothing else: no build after it is held to things that are gone.
    /// </summary>
    [Fact]
    public async Task WhatMSBuildSaidOfABuildNothingRecords_IsForgotten()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs } };
        var place = Path.GetFullPath(Path.Combine(request.BuildDirectory, "bin", "T.dll"));
        var makers = MSBuildWitness.MakersOf(request.TreeRoot, request.BuildDirectory);
        var runner = new Seeing(started => MSBuildWords.Say(
            MSBuildWords.In(request.BuildDirectory, started.Arguments.Single(argument => argument.StartsWith("-p:DssHarnessMade=", StringComparison.Ordinal))),
            temp.Combine("a", "T.csproj"),
            place));

        Directory.CreateDirectory(Path.GetDirectoryName(makers)!);
        await File.WriteAllTextAsync(makers, $"{place}\n{temp.Combine("b", "T.csproj")}\n", token);

        foreach (var _ in new[] { 1, 2, 3 })
        {
            Assert.Null((await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: runner))).RebuiltFromClean);
        }
    }

    /// <summary>
    /// Where MSBuild made one thing in a directory of more than one project, the next build there starts from clean and
    /// says so, whether the one that did passed or failed, and whichever project it is of; that build says it as it ends,
    /// where it passed.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task WhatMSBuildMadeOfMoreThanOneProject_StartsTheNextBuildFromClean(int exitCode)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs } };
        var place = Path.GetFullPath(Path.Combine(request.BuildDirectory, "bin", "T.dll"));
        var project = temp.Combine("a", "T.csproj");
        var runner = new Seeing(started => MSBuildWords.Say(
            MSBuildWords.In(request.BuildDirectory, started.Arguments.Single(argument => argument.StartsWith("-p:DssHarnessMade=", StringComparison.Ordinal))),
            project,
            place));

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: runner));

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        project = temp.Combine("b", "T.csproj");
        runner.ExitCode = exitCode;
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        var why = $"one thing made of more than one project: '{place}' was made of {temp.Combine("a", "T.csproj")}, {project} since this "
            + "directory was last started, and MSBuild can take what it made of one for another's";

        Assert.Equal(
            exitCode == 0,
            (factory.StandardOutput.ToString() + factory.StandardError).Contains($"{Leg}: {why}; the next build starts from clean, and", StringComparison.Ordinal));

        runner.ExitCode = 0;
        Assert.Equal(why, (await BuildAsync()).RebuiltFromClean);
        Assert.Null((await BuildAsync()).RebuiltFromClean);
    }

    /// <summary>
    /// A build that failed keeps which project each thing it made was made of as it ends, with every earlier build's, and
    /// says it ended: the builds after it, of the same project, are told what it made, and none of them starts from clean
    /// for it.
    /// </summary>
    [Fact]
    public async Task ABuildThatFailed_KeepsWhichProjectEachThingItMadeWasMadeOf_AsItEnds()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs } };
        var runner = new Seeing(started => MSBuildWords.Say(
            MSBuildWords.In(request.BuildDirectory, started.Arguments.Single(argument => argument.StartsWith("-p:DssHarnessMade=", StringComparison.Ordinal))),
            temp.Combine("a", "T.csproj"),
            Path.GetFullPath(Path.Combine(request.BuildDirectory, "bin", "T.dll"))));

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: runner));

        foreach (var exitCode in new[] { 0, 2, 0, 0 })
        {
            runner.ExitCode = exitCode;
            Assert.Null((await BuildAsync()).RebuiltFromClean);
        }

        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(MSBuildWitness.MakersOf(request.TreeRoot, request.BuildDirectory))!, "*.building"));
    }

    /// <summary>
    /// A .NET build cut part way - one project of it built, the next only begun - is made good by the one run after it, whose own
    /// record its tests are then judged by: stopped by its caller, by its bound, as it said what it makes, however early, or
    /// killed, whichever project it was of, the next starts from clean before it begins, saying why, for what was cut can be
    /// half written. So it is where the harness lives and dotnet alone was killed, a node of MSBuild's, or a compiler, which
    /// is told from a build that failed: that one ended itself, and the next goes on from it, as from one stopped as it
    /// waited for its slot, which never began. Red where what was cut is found only as the next build ends, and where a
    /// killed dotnet is read as a failed build.
    /// </summary>
    /// <param name="cut">How the build was cut.</param>
    /// <param name="exitCode">What dotnet exited with, where it did.</param>
    /// <param name="last">What it said last.</param>
    /// <param name="verdict">The verdict of the build that was cut; null where none was reached.</param>
    /// <param name="why">Why the next starts from clean; null where it goes on.</param>
    [Theory]
    [InlineData("stopped", 0, "", null, Stopped)]
    [InlineData("stopped as it said it", 0, "", null, Stopped)]
    [InlineData("stopped at once", 0, "", null, Stopped)]
    [InlineData("stopped as it waited", 0, "", null, null)]
    [InlineData("stopped by its bound", 0, "", LegVerdict.Failed, Stopped)]
    [InlineData("harness killed", 0, "", null, Stopped)]
    [InlineData("harness killed, of another project", 0, "", null, "a build of '{tree}Other.slnx' there began and has not ended, so what it made cannot be told")]
    [InlineData("exited", 137, "", LegVerdict.Stopped, Stopped)]
    [InlineData("exited", -1, "", LegVerdict.Stopped, Stopped)]
    [InlineData("exited", 1, "", LegVerdict.Stopped, Stopped)]
    [InlineData("exited", 1, "log : error handling: a sentence a tool printed", LegVerdict.Stopped, Stopped)]
    [InlineData("exited", 1, "x.c: note: an error code: what it means", LegVerdict.Stopped, Stopped)]
    [InlineData("exited", 1, "a.txt(3,4): shop gate error my-gate: of a kind [/t/p.csproj]", LegVerdict.Failed, Stopped)]
    [InlineData("exited", 139, "", LegVerdict.Failed, Stopped)]
    [InlineData("exited", unchecked((int)0xC0000005), "", LegVerdict.Failed, Stopped)]
    [InlineData("exited", 1, "/t/a.cs(1,1): error CS0029: no", LegVerdict.Failed, Stopped)]
    [InlineData("exited", 1, "MSBUILD : error MSB4166: Child node \"2\" exited prematurely.\n    1 Error(s)\n\nTime Elapsed 00:00:01.32", LegVerdict.Failed, Stopped)]
    [InlineData("exited", 1, "/s/x.targets(9,5): error MSB6006: \"csc\" exited with code 137. [/t/a 3.csproj]\n\nVerstrichene Zeit 00:00:01.32", LegVerdict.Failed, Stopped)]
    [InlineData("exited", 1, "/s/x.targets(9,5): error MSB6006: \"csc\" exited with code 1. [/t/a137.csproj]\n\nVerstrichene Zeit 00:00:01,32", LegVerdict.Failed, null)]
    [InlineData("exited", 1, "/t/a.cs(1,1): error CS0029: no\n\nTime Elapsed 00:00:01.32", LegVerdict.Failed, null)]
    public async Task ABuildCutPartWay_IsMadeGoodByTheOneRunAfterIt(string cut, int exitCode, string last, LegVerdict? verdict, string? why)
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var (factory, tracked) = await TrackedTreeAsync(temp, TestContext.Current.CancellationToken);
        var request = Dotnet(tracked);
        var cutting = true;
        Seeing? runner = null;

        void Stops()
        {
            stop.Cancel();
            throw new ProcessStoppedException(stop.Token);
        }

        runner = new Seeing(started =>
        {
            var made = MSBuildWords.In(request.BuildDirectory, started.Arguments.Single(argument => argument.StartsWith("-p:DssHarnessMade=", StringComparison.Ordinal)));

            if (cutting && cut == "stopped at once")
            {
                Stops();
            }

            MSBuildWords.Say(made, temp.Combine("a", "A.csproj"), Path.GetFullPath(Path.Combine(request.BuildDirectory, "bin", "A.dll")));

            if (!cutting)
            {
                MSBuildWords.Say(made, temp.Combine("b", "B.csproj"), Path.GetFullPath(Path.Combine(request.BuildDirectory, "bin", "B.dll")));
                return;
            }

            var makes = $"project {temp.Combine("b", "B.csproj")}\npath {Path.GetFullPath(Path.Combine(request.BuildDirectory, "bin", "B.dll"))}\nobjects {Path.GetFullPath(Path.Combine(request.BuildDirectory, "obj", "B"))}{Path.DirectorySeparatorChar}\n";
            File.WriteAllText(Path.Combine(made, "b.makes"), cut == "stopped as it said it" ? makes[..(makes.Length / 2)] : makes);

            if (cut.StartsWith("harness killed", StringComparison.Ordinal))
            {
                // No end of it is told, as where the harness goes with it.
                throw new InvalidOperationException("killed");
            }

            if (verdict is null)
            {
                Stops();
            }

            runner!.TimedOut = cut == "stopped by its bound";
            runner.ExitCode = exitCode;
            runner.Last = last;
        });

        Task<BuildResult> BuildAsync(BuildRequest of, CancellationToken token) => BuildOnceAsync(factory, of, token, Service(factory, exitCode: 0, phases: runner));

        var first = cut switch
        {
            "harness killed, of another project" => request with { Project = new ProjectConfig { Name = "other", Type = "dotnet", Path = "Other.slnx", BuildOutputs = tracked.Project.BuildOutputs } },
            "stopped as it waited" => request with
            {
                ProcessSlot = (_, _) =>
                {
                    stop.Cancel();
                    throw new OperationCanceledException(stop.Token);
                },
            },
            _ => request,
        };
        LegVerdict? reached = null;
        var ended = await Record.ExceptionAsync(async () => reached = (await BuildAsync(first, stop.Token)).Verdict.Verdict);

        Assert.Equal(cut.StartsWith("harness killed", StringComparison.Ordinal), ended is InvalidOperationException);
        Assert.Equal(verdict, reached);
        cutting = runner.TimedOut = false;
        runner.ExitCode = 0;

        var said = why?.Replace("{tree}", temp.Path + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        var next = await BuildAsync(request, TestContext.Current.CancellationToken);
        var witness = new MSBuildWitness(factory.FileSystem, request.TreeRoot, request.BuildDirectory, DotnetAdapter.Built(request.TreeRoot, request.Project));

        Assert.Equal((said, null, null), (next.RebuiltFromClean, witness.MadeOfAnother(), witness.NotKept()));
        Assert.Equal(said is not null, (factory.StandardOutput.ToString() + factory.StandardError).Contains($"{Leg}: rebuilding from clean, because {said}", StringComparison.Ordinal));
        Assert.Null((await BuildAsync(request, TestContext.Current.CancellationToken)).RebuiltFromClean);
    }

    /// <summary>Why a build after one that was cut starts from clean.</summary>
    private const string Stopped = "a build that was stopped did not say all it made";

    /// <summary>The same leg's build, of a .NET solution.</summary>
    private static BuildRequest Dotnet(BuildRequest tracked)
        => tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs } };

    /// <summary>
    /// A .NET build its bound stops starts the next from clean, so one that needs more than its bound from clean never ends:
    /// the second in a row from clean says so, and which key to raise, and so does each after it; one that ends between them
    /// starts the count again. Red where each says only that it hung.
    /// </summary>
    [Fact]
    public async Task ABuildItsBoundStopsFromCleanTwiceInARow_SaysThatItNeedsMoreThanItsBound()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = Dotnet(tracked);
        var runner = new Seeing(started => MSBuildWords.Say(
            MSBuildWords.In(request.BuildDirectory, started.Arguments.Single(argument => argument.StartsWith("-p:DssHarnessMade=", StringComparison.Ordinal))),
            temp.Combine("a", "T.csproj"),
            Path.GetFullPath(Path.Combine(request.BuildDirectory, "bin", "T.dll"))));
        var said = new List<bool>();

        foreach (var bounded in new[] { true, true, true, false, true, true, true })
        {
            runner.TimedOut = bounded;

            var built = await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: runner));

            Assert.Equal(bounded ? LegVerdict.Failed : LegVerdict.Passed, built.Verdict.Verdict);
            said.Add(built.Verdict.Detail.EndsWith(
                "; the build before it, from clean too, was stopped so as well, and the next will be: where it is not hung, it needs more than "
                + $"{Config().Defaults.StallSeconds}s from clean, so raise defaults.stallSeconds",
                StringComparison.Ordinal));
        }

        // The first builds in an empty directory, from clean as any that starts so; the fifth goes on from one that passed.
        Assert.Equal([false, true, true, false, false, false, true], said);
    }

    /// <summary>
    /// While a process that the stop of a build could not end runs, no build begins in that directory, whatever builds it:
    /// it is contended, naming the process, and nothing there is removed under it; once it has ended, the next build begins,
    /// a .NET one from clean. Red where the next starts from clean under it.
    /// </summary>
    [Theory]
    [InlineData("dotnet", true)]
    [InlineData("dotnet", false)]
    [InlineData("cmake", true)]
    public async Task ABuildWhoseStopLeftAProcessRunning_HasNoneBeginUnderIt(string type, bool byItsCaller)
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var (factory, tracked) = await TrackedTreeAsync(temp, TestContext.Current.CancellationToken);
        var request = type == "dotnet" ? Dotnet(tracked) : tracked;
        var alive = new Alive(factory.Identity, 4242);
        var stopping = true;
        Seeing? runner = null;

        runner = new Seeing(_ =>
        {
            if (stopping && byItsCaller)
            {
                stop.Cancel();
                throw new ProcessStoppedException("pid 4242 could not be ended", stop.Token) { Unended = [4242] };
            }

            runner!.TimedOut = stopping;
            runner.Unended = stopping ? [4242] : [];
        });

        Task<BuildResult> BuildAsync(CancellationToken token) => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: runner, identity: alive));

        Assert.Equal(byItsCaller, await Record.ExceptionAsync(() => BuildAsync(stop.Token)) is OperationCanceledException);
        stopping = false;

        var left = Path.Combine(MSBuildWitness.SavedOf(request.TreeRoot, request.BuildDirectory), "left-running");
        var kept = temp.WriteFile(Path.GetRelativePath(temp.Path, Path.Combine(request.BuildDirectory, "half.obj")));
        var under = await BuildAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            (LegVerdict.Contended, "pid 4242, which the stop of an earlier build here could not end, still runs and can write what this build makes: end it, "
                + $"then build again; where it has ended, or its id is another's now, remove '{left}'"),
            (under.Verdict.Verdict, under.Verdict.Detail));
        Assert.Equal(byItsCaller ? 0 : 1, runner.Started.Count);
        Assert.True(File.Exists(kept));

        alive.Ended = true;

        var next = await BuildAsync(TestContext.Current.CancellationToken);

        Assert.NotEqual(LegVerdict.Contended, next.Verdict.Verdict);
        Assert.False(File.Exists(left));
        Assert.Equal(type == "dotnet", next.RebuiltFromClean is not null);
    }

    /// <summary>
    /// Ninja, from 1.13, ends with the code of the step that failed, and cmake hands it on: a step that exits as a killed
    /// child does is a failed build, by ninja's own words, whatever the code. Make ends with a code of its own, and is read
    /// as killed where that one says so. The words are those of ninja 1.13.2 and of make 4.4.1 for a step that exits 137.
    /// Red where the code is asked of ninja too.
    /// </summary>
    [Theory]
    [InlineData("Ninja", 129, LegVerdict.Failed)]
    [InlineData("Ninja", 130, LegVerdict.Failed)]
    [InlineData("Ninja", 137, LegVerdict.Failed)]
    [InlineData("Ninja", 143, LegVerdict.Failed)]
    [InlineData("Ninja", -1, LegVerdict.Failed)]
    [InlineData("Unix Makefiles", 2, LegVerdict.Failed)]
    [InlineData("Unix Makefiles", 137, LegVerdict.Stopped)]
    public async Task AStepThatExitsAsAKilledChildDoes_IsAFailedBuildOfNinjas(string generator, int exitCode, LegVerdict verdict)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var words = generator == "Ninja"
            ? $"[1/1] cmd /c exit {exitCode}\nFAILED: [code={unchecked((uint)exitCode)}] a \ncmd /c exit {exitCode}\nninja: build stopped: subcommand failed.\n"
            : "gmake[1]: *** [CMakeFiles/Makefile2:86: CMakeFiles/a.dir/all] Error 2\ngmake: *** [Makefile:90: all] Error 2\n";

        var built = await Service(
            factory,
            exitCode: 0,
            phases: new ScriptedPhases(
                configuring: () => File.WriteAllText(
                    Path.Combine(request.BuildDirectory, BuildDirectoryGuard.CMakeCacheFileName),
                    $"CMAKE_GENERATOR:INTERNAL={generator}\nCMAKE_GENERATOR_INSTANCE:INTERNAL=\n"),
                buildExitCode: exitCode,
                buildOutput: words)).BuildAsync(Config(), request, token);

        Assert.Equal((verdict, true), (built.Verdict.Verdict, built.Verdict.Detail.StartsWith($"build exited {exitCode}", StringComparison.Ordinal)));
    }

    /// <summary>
    /// What dotnet refuses before MSBuild begins, in words of its own and with codes a killed child has too, is a failed
    /// build each time; so is one MSBuild ended with an error that has no code, which the terminal logger says without a
    /// colon, and the next goes on from that one. Killed once MSBuild had begun, as its restore says, it is stopped. The
    /// words are those of the .NET SDK 11.0.101. Red where each that says no error with a code is read as killed.
    /// </summary>
    /// <param name="exitCode">What dotnet exited with: 129 is its host's own code for a bad argument, and 155 for no such SDK, on Linux and macOS.</param>
    /// <param name="words">What it said.</param>
    /// <param name="verdict">The verdict.</param>
    /// <param name="ended">Whether MSBuild ended it itself.</param>
    [Theory]
    [InlineData(-2147450725, NoSdk, LegVerdict.Failed, false)]
    [InlineData(155, NoSdk, LegVerdict.Failed, false)]
    [InlineData(129, NoSdk, LegVerdict.Failed, false)]
    [InlineData(1, "Required argument missing for option: '--configuration'.\n\nDescription:\n  .NET Builder", LegVerdict.Failed, false)]
    [InlineData(1, "MSBUILD : error MSB1009: Project file does not exist.\nSwitch: x.csproj", LegVerdict.Failed, false)]
    [InlineData(1, "Restore complete (0.0s)\n  a net10.0 failed with 1 error(s) (0.1s)\n    /t/a.csproj(1,152): error plain words\n\nBuild failed with 1 error(s) in 0.2s", LegVerdict.Failed, true)]
    [InlineData(1, "/t/a.csproj(1,152): error : plain words\n\nBuild FAILED.\n    1 Error(s)\n\nTime Elapsed 00:00:00.17", LegVerdict.Failed, true)]
    [InlineData(1, "  Determining projects to restore...\n/t/a.csproj(1,152): error : plain words", LegVerdict.Failed, false)]
    [InlineData(1, "  Determining projects to restore...", LegVerdict.Stopped, false)]
    [InlineData(137, "  Determining projects to restore...\n  a slow step took 1.2s", LegVerdict.Stopped, false)]
    public async Task WhatDotnetRefusesBeforeMSBuildBegins_IsAFailedBuild_NeverOneSomethingKilled(int exitCode, string words, LegVerdict verdict, bool ended)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var runner = new Seeing(_ => { }) { ExitCode = exitCode, Last = words };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, Dotnet(tracked), token, Service(factory, exitCode: 0, phases: runner));

        var built = await BuildAsync();

        Assert.Equal((verdict, true), (built.Verdict.Verdict, built.Verdict.Detail.StartsWith($"build exited {exitCode}", StringComparison.Ordinal)));

        runner.ExitCode = 0;
        Assert.Equal(ended ? null : Stopped, (await BuildAsync()).RebuiltFromClean);
    }

    /// <summary>
    /// A .NET build starts with MSBuild's terminal logger off, whatever the shell the harness runs in says, for what it
    /// prints is read by line; a leg whose own variables say of it keeps what they say, in any case, and no other kind of
    /// build is given it. Red where the variable is not set, or set over the leg's own.
    /// </summary>
    [Theory]
    [InlineData("dotnet", null, "off")]
    [InlineData("dotnet", "MSBUILDTERMINALLOGGER", "on")]
    [InlineData("dotnet", "MsBuildTerminalLogger", "on")]
    [InlineData("cmake", null, null)]
    public async Task ADotnetBuild_StartsWithTheTerminalLoggerOff_UnlessItsLegSaysOfIt(string type, string? named, string? started)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var runner = new Seeing(_ => { });
        var request = (type == "dotnet" ? Dotnet(tracked) : tracked) with
        {
            LegEnvironment = new LegEnvironment(named is null ? new Dictionary<string, string>() : new Dictionary<string, string> { [named] = "on" }, []),
        };

        await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: runner));

        Assert.NotEmpty(runner.Started);
        Assert.All(runner.Started, phase => Assert.Equal(
            started is null ? [] : [(named ?? "MSBUILDTERMINALLOGGER", started)],
            phase.Environment.Where(pair => pair.Key.Equals("MSBUILDTERMINALLOGGER", StringComparison.OrdinalIgnoreCase)).Select(pair => (pair.Key, pair.Value!))));
    }

    /// <summary>
    /// Where whether a project had begun cannot be looked for as a build ends, its result stays what the build said, and
    /// that is said. Red where the failure of the file is raised in the result's place.
    /// </summary>
    [Fact]
    public async Task ABuildThatFailed_WhoseRecordsCannotBeListed_KeepsItsResult_SayingSo()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = Dotnet(tracked);
        string? made = null;
        var files = new UnlistedOnce(factory.FileSystem, () => made);
        var runner = new Seeing(started => made = MSBuildWords.In(
            request.BuildDirectory,
            started.Arguments.Single(argument => argument.StartsWith("-p:DssHarnessMade=", StringComparison.Ordinal)))) { ExitCode = 1 };

        var built = await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: runner, fileSystem: files));

        Assert.True(files.Raised);
        Assert.Equal((LegVerdict.Failed, true), (built.Verdict.Verdict, built.Verdict.Detail.StartsWith("build exited 1", StringComparison.Ordinal)));
        Assert.Contains(
            $"{Leg}: whether a project of its build had begun could not be looked for, so what it printed alone says whether it was stopped or failed: held",
            factory.StandardOutput.ToString() + factory.StandardError,
            StringComparison.Ordinal);
    }

    /// <summary>The files <paramref name="inner"/> holds, but that the first listing of the directory <paramref name="of"/> says, once it says one, fails.</summary>
    private sealed class UnlistedOnce(IFileSystem inner, Func<string?> of) : PassThroughFileSystem(inner)
    {
        /// <summary>Whether it has failed.</summary>
        public bool Raised { get; private set; }

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
        {
            if (!Raised && of() is { } directory && Path.GetFullPath(path) == Path.GetFullPath(directory))
            {
                Raised = true;
                throw new IOException("held.");
            }

            return base.EnumerateFiles(path, recursive);
        }
    }

    /// <summary>What dotnet says where a global.json asks for an SDK that is not there.</summary>
    private const string NoSdk = "The command could not be loaded, possibly because:\n  * You intended to execute a .NET application:\n"
        + "      The application 'build' does not exist or is not a managed .dll or .exe.\n  * You intended to execute a .NET SDK command:\n"
        + "      A compatible .NET SDK was not found.\n\nRequested SDK version: 3.0.999\nglobal.json file: /t/global.json\n\nInstalled SDKs:\n";

    /// <summary>
    /// A dotnet that could not be started made nothing, so the next build goes on from what is there; where a file failed as
    /// it was started, it can have run, and the next starts from clean. Red where each leaves the mark of a build that began.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADotnetThatCouldNotBeStarted_LeavesNoMarkOfABuildThatBegan(bool aFileFailed)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var starts = true;
        var runner = new Seeing(_ =>
        {
            if (!starts)
            {
                throw new ProgramStartException("dotnet", "'dotnet' could not be started", aFileFailed ? new IOException("full") : new System.ComponentModel.Win32Exception(5));
            }
        });

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, Dotnet(tracked), token, Service(factory, exitCode: 0, phases: runner));

        Assert.Equal(LegVerdict.Passed, (await BuildAsync()).Verdict.Verdict);
        starts = false;
        await Assert.ThrowsAsync<ProgramStartException>(BuildAsync);
        starts = true;
        Assert.Equal(aFileFailed ? Stopped : null, (await BuildAsync()).RebuiltFromClean);
    }

    /// <summary>
    /// A build stopped for want of room keeps which processes its stop could not end, as every stop does: the next one there
    /// is contended while one runs. Red where that stop loses them.
    /// </summary>
    [Fact]
    public async Task ABuildItsFloorStops_WhoseStopLeftAProcessRunning_HasNoneBeginUnderIt()
    {
        using var temp = new TempDirectory();
        using var tick = new SemaphoreSlim(0);
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var rooms = new Rooms(factory.FileSystem);
        var service = await FlooredAsync(
            temp,
            factory,
            rooms,
            new UntilStopped(
                () =>
                {
                    rooms.Space = _ => new DiskSpace(1L << 30, 200L << 30, "/data");
                    tick.Release();
                },
                unended: 4242),
            (_, cancel) => tick.WaitAsync(cancel),
            token,
            identity: new Alive(factory.Identity, 4242));
        var request = Request(temp, [App]) with { Floor = RoomFloor.Of(Leg, 2L << 30) };

        Assert.Equal(LegVerdict.Stopped, (await service.BuildAsync(Config(), request, token)).Verdict.Verdict);

        var under = await service.BuildAsync(Config(), request, token);

        Assert.Equal((LegVerdict.Contended, true), (under.Verdict.Verdict, under.Verdict.Detail.StartsWith("pid 4242, which the stop of an earlier build here", StringComparison.Ordinal)));
    }

    /// <summary>This machine's processes, and <paramref name="id"/>, which runs until it is said to have ended.</summary>
    private sealed class Alive(IProcessIdentity real, int id) : IProcessIdentity
    {
        public bool Ended { get; set; }

        public int CurrentId => real.CurrentId;

        public string CurrentMachine => real.CurrentMachine;

        public string CurrentSystem => real.CurrentSystem;

        public string? Current => real.Current;

        public bool IsAlive(int processId, string? stamp) => processId == id ? !Ended && stamp == "then" : real.IsAlive(processId, stamp);

        public string? StampOf(int processId) => processId == id ? Ended ? null : "then" : real.StampOf(processId);

        public bool SeesInside(string system, int processId, out IReadOnlyList<int> ids) => real.SeesInside(system, processId, out ids);

        public bool IsSame(int processId, string stamp) => processId == id ? !Ended && stamp == "then" : real.IsSame(processId, stamp);
    }

    /// <summary>
    /// A build starts from clean where a file of its tree is gone, git tracking it or not, and its directory holds one with
    /// its name, in any case, and a size it had at any build since the directory was started, as a step of the project's
    /// own copied there: what it built, and its tests, would go on reading that. One of another size there is another file;
    /// what the harness keeps there is none of the build's, and a copy of a file that is there still is left to the build,
    /// though git is told to ignore it since. So it does where it cannot be told, as the directory cannot be read.
    /// </summary>
    [Theory]
    [InlineData("dotnet")]
    [InlineData("cmake")]
    public async Task AFileGone_ThatTheDirectoryCanHoldACopyOf_StartsItsBuildFromClean(string type)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = type, Path = ".", BuildOutputs = tracked.Project.BuildOutputs } };

        foreach (var name in new[] { "Case.txt", "other.txt", "kept.txt", "still.txt" })
        {
            temp.WriteFile(Path.Combine("data", name), "data");
        }

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        void Copied(string below, string content)
        {
            var copy = Path.Combine(request.BuildDirectory, below.Replace('/', Path.DirectorySeparatorChar));

            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.WriteAllText(copy, content);
        }

        Copied("out/data/case.TXT", "copy");
        Copied("out/data/still.txt", "data");
        Copied("out/data/other.txt", "other data");
        Copied(".harness-witness/kept.txt", "data");
        File.Delete(temp.Combine("data", "other.txt"));
        File.Delete(temp.Combine("data", "kept.txt"));
        LeaveCache(request);
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        // Each file git lists no more, as it is told to ignore its directory, is there still: the tree holds it again once
        // git lists it again, which says that it was told to ignore it.
        foreach (var excluded in new[] { "data/\n", string.Empty })
        {
            temp.WriteFile(Path.Combine(".git", "info", "exclude"), excluded);
            LeaveCache(request);
            Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
            Assert.Equal(excluded.Length == 0, BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Tree!.ContainsKey("data/still.txt"));
        }

        File.Delete(temp.Combine("data", "Case.txt"));

        var unreadable = new UnreadableBuildDirectory(factory.FileSystem, request.BuildDirectory);

        Assert.Equal(
            $"an unreadable build directory: 'data/Case.txt' is gone, and whether this directory holds a copy of it could not be read: {UnreadableBuildDirectory.Refusal.TrimEnd('.')}",
            (await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, fileSystem: unreadable))).RebuiltFromClean);

        temp.WriteFile(Path.Combine("data", "Case.txt"), "data");
        LeaveCache(request);
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        Copied("out/data/case.TXT", "copy");
        await factory.RunGitAsync(temp.Path, ["add", "--", "data"], token);
        File.Delete(temp.Combine("data", "Case.txt"));

        Assert.Equal(
            "a file gone that this directory can hold a copy of: 'data/Case.txt' was in the tree as the last build here began, "
            + "and this directory's 'out/data/case.TXT' has its name and a size it had, which no build need remove",
            (await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
    }

    /// <summary>
    /// A copy can be of a file as any build since the directory was started found it, whether that build passed or failed,
    /// and of no other size.
    /// </summary>
    [Theory]
    [InlineData("data", true)]
    [InlineData("more data", true)]
    [InlineData("most of all data", true)]
    [InlineData("other data", false)]
    public async Task AFileGone_IsLookedForByEverySizeItHad(string copied, bool rebuilds)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var file = temp.WriteFile(Path.Combine("data", "case.txt"), "data");

        await BuildOnceAsync(factory, request, token);

        foreach (var (content, exitCode) in new[] { ("more data", 2), ("most of all data", 0), ("data", 0) })
        {
            LeaveCache(request);
            File.WriteAllText(file, content);
            Assert.Null((await BuildOnceAsync(factory, request, token, Service(factory, exitCode))).RebuiltFromClean);
        }

        Assert.Equal([4, 9, 16], BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Tree!["data/case.txt"]);

        File.WriteAllText(Path.Combine(request.BuildDirectory, "case.txt"), copied);
        File.Delete(file);
        LeaveCache(request);

        Assert.Equal(
            rebuilds
                ? "a file gone that this directory can hold a copy of: 'data/case.txt' was in the tree as the last build here began, "
                    + "and this directory's 'case.txt' has its name and a size it had, which no build need remove"
                : null,
            (await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        // It is another file from here on.
        temp.WriteFile(Path.Combine("data", "case.txt"), "new");
        await BuildOnceAsync(factory, request, token);
        Assert.Equal([3], BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Tree!["data/case.txt"]);
    }

    /// <summary>A copy of a link is of what it led to, and has the size of that.</summary>
    [Theory]
    [InlineData("what it led to", true)]
    [InlineData("another", false)]
    public async Task ALinkGone_ThatTheDirectoryCanHoldACopyOf_StartsItsBuildFromClean(string copied, bool rebuilds)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var link = temp.Combine("docs", "link.txt");

        TestLinks.OrSkip(() => File.CreateSymbolicLink(link, temp.WriteFile(Path.Combine("docs", "target.md"), "what it led to")));
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        File.WriteAllText(Path.Combine(request.BuildDirectory, "link.txt"), copied);
        File.Delete(link);
        LeaveCache(request);

        Assert.Equal(
            rebuilds
                ? "a file gone that this directory can hold a copy of: 'docs/link.txt' was in the tree as the last build here "
                    + "began, and this directory's 'link.txt' has its name and a size it had, which no build need remove"
                : null,
            (await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
    }

    /// <summary>
    /// A CMake build whose files say otherwise than they did for the last build in its directory - one changed, added or
    /// gone, whether git tracks it or not, or any other that its configure read or looked for, wherever it is, and of a
    /// directory which names are in it - is configured without the cache that build left, and says why: the cache holds
    /// what they said before. All else that build left stays, and so does the cache where no such file is another. A .NET
    /// build has none.
    /// </summary>
    [Theory]
    [InlineData("cmake")]
    [InlineData("dotnet")]
    public async Task ACMakeBuild_WhoseFilesSayOtherwise_IsConfiguredWithoutTheCacheItLeft(string type)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = type, Path = ".", BuildOutputs = tracked.Project.BuildOutputs } };
        var cache = Path.Combine(request.BuildDirectory, BuildDirectoryGuard.CMakeCacheFileName);
        var compiled = Path.Combine(request.BuildDirectory, "app.o");
        var told = 0;
        using var outside = new TempDirectory();
        var shared = outside.WriteFile("shared.inc", "one");

        temp.WriteFile("CMakeLists.txt", "option(CHOSEN \"\" OFF)");
        temp.WriteFile("version.txt", "1");
        File.SetLastWriteTimeUtc(shared, HoursFromNow(-1));
        File.SetLastWriteTimeUtc(temp.Combine("version.txt"), HoursFromNow(-1));
        await factory.CommitAllAsync(temp.Path, "its file", token);

        var part = temp.WriteFile(Path.Combine("parts", "a.txt"), "1");

        foreach (var written in new[] { part, temp.Combine("parts") })
        {
            Directory.SetLastWriteTimeUtc(written, HoursFromNow(-1));
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = ["version.txt", shared.Replace('\\', '/'), "parts", "absent.txt"] };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        Assert.Null((await BuildAsync()).RebuiltFromClean);

        async Task ExpectAsync(string? changed)
        {
            await File.WriteAllTextAsync(cache, CacheOf(request), token);
            await File.WriteAllTextAsync(compiled, "compiled", token);

            Assert.Null((await BuildAsync()).RebuiltFromClean);
            Assert.True(File.Exists(compiled));
            Assert.Equal(changed is null || type == "dotnet", File.Exists(cache));

            told += changed is null || type == "dotnet" ? 0 : 1;

            var said = factory.StandardOutput.ToString() + factory.StandardError;

            Assert.Equal(told, said.Split("configuring without CMake's cache").Length - 1);
            Assert.True(
                changed is null || type == "dotnet" || said.Contains(
                    $"{Leg}: configuring without CMake's cache, because '{changed}' is not as the last build here read it, and a "
                    + "cache holds what an option, a find or a check came to before",
                    StringComparison.Ordinal),
                said);
        }

        await ExpectAsync(null);

        await EditAsync(temp, "CMakeLists.txt", "option(CHOSEN \"\" ON)", HoursFromNow(1), token);
        await ExpectAsync("CMakeLists.txt");
        await ExpectAsync(null);

        var added = temp.WriteFile(Path.Combine("cmake", "Find.cmake"), "find_path(PLACE place.h)");

        File.SetLastWriteTimeUtc(added, HoursFromNow(1));
        await ExpectAsync("cmake/Find.cmake");

        // Whatever its date: it is read again without the cache.
        await EditAsync(temp, "cmake/Find.cmake", "find_path(PLACE other.h)", HoursFromNow(-2), token);
        await ExpectAsync("cmake/Find.cmake");

        File.Delete(added);
        await ExpectAsync("cmake/Find.cmake");

        await EditAsync(temp, "src/app.cpp", "int main(){ return 0; }\n", HoursFromNow(1), token);
        await ExpectAsync(null);

        // Which says what a .NET build has to build, and no CMake one.
        if (type == "cmake")
        {
            await EditAsync(temp, "Directory.Build.props", "<Project />", HoursFromNow(1), token);
            await ExpectAsync(null);
        }

        // Read by its configure alone: in the tree, and beside it.
        await EditAsync(temp, "version.txt", "2", HoursFromNow(-2), token);
        await ExpectAsync("version.txt");
        await ExpectAsync(null);

        await File.WriteAllTextAsync(shared, "two", token);
        await ExpectAsync(Path.GetFullPath(shared));
        await ExpectAsync(null);

        File.Delete(shared);
        await ExpectAsync(Path.GetFullPath(shared));
        await ExpectAsync(null);

        // What is in a file of it is another's to read, and which are there is its own.
        await File.WriteAllTextAsync(part, "2", token);
        await ExpectAsync(null);

        temp.WriteFile(Path.Combine("parts", "more", "b.txt"), "1");
        await ExpectAsync("parts");
        await ExpectAsync(null);

        temp.WriteFile("absent.txt", "here");
        await ExpectAsync("absent.txt");
        await ExpectAsync(null);
    }

    /// <summary>
    /// A CMake cache that is a link to nothing, where a file the last configure read is not as it was, is one there: it goes
    /// as itself, and the build says it configures without it, never configuring through the link (red where a look that
    /// follows the link picks what the removal takes, <see cref="BuildService"/>'s CachesIn).
    /// </summary>
    [Fact]
    public async Task ACMakeCacheThatIsALinkToNothing_GoesAsItself_WhereWhatTheConfigureReadIsNotAsItWas()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var cache = Path.Combine(request.BuildDirectory, BuildDirectoryGuard.CMakeCacheFileName);

        temp.WriteFile("CMakeLists.txt", "option(CHOSEN \"\" OFF)");
        temp.WriteFile("version.txt", "1");
        File.SetLastWriteTimeUtc(temp.Combine("version.txt"), HoursFromNow(-1));
        await factory.CommitAllAsync(temp.Path, "its file", token);

        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = ["version.txt"] };

        Task<BuildResult> BuildAsync(IFileSystem? fileSystem = null) => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, fileSystem: fileSystem));

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        await File.WriteAllTextAsync(cache, CacheOf(request), token);
        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.True(File.Exists(cache));

        await EditAsync(temp, "version.txt", "2", HoursFromNow(-2), token);

        // The cache, as the build sees it: no file, and a link at the name.
        Assert.Null((await BuildAsync(new LinkToNothingAt(factory.FileSystem, cache))).RebuiltFromClean);
        Assert.False(File.Exists(cache));
        Assert.Contains(
            $"{Leg}: configuring without CMake's cache, because 'version.txt' is not as the last build here read it, and a cache holds what an "
                + "option, a find or a check came to before",
            factory.StandardOutput.ToString() + factory.StandardError,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A file the configure read can be written while it runs, after it is read: one the configure before it read too is
    /// recorded as this build began, whatever its date is then, and any other of the tree's written since that is none that
    /// is known - nor is a directory of the tree, or one of its files that is gone by then - so the next build is
    /// configured without the cache, and the one after that with it. One that is none of the tree's, as a configure fetches, a directory of none of it
    /// that has it put there, and one that never was there, are as they are.
    /// </summary>
    [Theory]
    [InlineData("version.txt", false)]
    [InlineData("dated:version.txt", false)]
    [InlineData("new.txt", false)]
    [InlineData("parts/b.txt", false)]
    [InlineData("gone:new.txt", false)]
    [InlineData("build/{variant}/fetched.txt", true)]
    [InlineData("{outside}/fetched.txt", true)]
    [InlineData("other.txt", true)]
    public async Task AFileWrittenAsTheConfigureThatReadsItRuns_IsAnotherForTheNext(string written, bool keeps)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var cache = Path.Combine(request.BuildDirectory, BuildDirectoryGuard.CMakeCacheFileName);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = ["version.txt"] };

        var write = Path.GetFullPath(
            written.Replace("gone:", string.Empty, StringComparison.Ordinal)
                .Replace("dated:", string.Empty, StringComparison.Ordinal)
                .Replace("{variant}", request.Variant.DirectoryName, StringComparison.Ordinal)
                .Replace("{outside}", outside.Path, StringComparison.Ordinal),
            temp.Path);

        temp.WriteFile("version.txt", "1");
        temp.WriteFile("new.txt", "1");
        temp.WriteFile("other.txt", "1");
        temp.WriteFile(Path.Combine("parts", "a.txt"), "1");

        foreach (var name in new[] { "version.txt", "new.txt", Path.Combine("parts", "a.txt"), "parts" })
        {
            Directory.SetLastWriteTimeUtc(temp.Combine(name), HoursFromNow(-1));
        }

        async Task<bool> KeepsItsCacheAsync()
        {
            if (Directory.Exists(request.BuildDirectory))
            {
                await File.WriteAllTextAsync(cache, CacheOf(request), token);
            }

            Assert.Null((await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases))).RebuiltFromClean);

            return File.Exists(cache);
        }

        Assert.False(await KeepsItsCacheAsync());
        Assert.True(await KeepsItsCacheAsync());

        phases.Reads = ["version.txt", "new.txt", "parts", "never.txt", outside.Path.Replace('\\', '/'), .. new[] { write }.Where(_ => keeps && written != "other.txt").Select(path => path.Replace('\\', '/'))];
        phases.Configuring = () =>
        {
            if (written.StartsWith("gone:", StringComparison.Ordinal))
            {
                File.Delete(write);
            }
            else
            {
                var dated = File.GetLastWriteTimeUtc(write);

                File.WriteAllText(write, "2");

                if (written.StartsWith("dated:", StringComparison.Ordinal))
                {
                    File.SetLastWriteTimeUtc(write, dated);
                }
            }
        };
        Assert.True(await KeepsItsCacheAsync());

        phases.Configuring = null;
        Assert.Equal(keeps, await KeepsItsCacheAsync());
        Assert.True(await KeepsItsCacheAsync());
    }

    /// <summary>
    /// After a configure that failed, or did not say which files it read, a CMake build is configured without the cache
    /// that one left, and says so; but where there is none there is nothing to say. Nothing it is made by is known to be
    /// another, so nothing need say what is made by it.
    /// </summary>
    [Theory]
    [InlineData(1, null)]
    [InlineData(0, null)]
    [InlineData(1, "Visual Studio 18 2026")]
    public async Task AfterAConfigureThatDidNotSayWhatItRead_TheNextGoesWithoutItsCache(int exitCode, string? generator)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var cache = Path.Combine(request.BuildDirectory, BuildDirectoryGuard.CMakeCacheFileName);
        var answering = new ConfiguringRunner("GNU", "13.2.0") { Reads = ["CMakeLists.txt"] };
        var left = generator is null ? "# what it left" : CacheOf(request, generator);

        temp.WriteFile("CMakeLists.txt", "project(app)");
        File.SetLastWriteTimeUtc(temp.Combine("CMakeLists.txt"), HoursFromNow(-1));

        Task<BuildResult> BuildAsync(ConfiguringRunner phases) => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        int Told() => (factory.StandardOutput.ToString() + factory.StandardError).Split(
            $"{Leg}: configuring without CMake's cache, because nothing says which files the last configure here read, as of one "
            + "that did not finish, and a cache holds what an option, a find or a check came to before").Length - 1;

        await BuildAsync(answering);
        Assert.NotNull(BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Configured);

        await BuildAsync(new ConfiguringRunner("GNU", "13.2.0", exitCode));
        Assert.Null(BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Configured);

        await BuildAsync(new ConfiguringRunner("GNU", "13.2.0", exitCode));
        Assert.Equal(0, Told());

        await File.WriteAllTextAsync(cache, left, token);
        Assert.Null((await BuildAsync(answering)).RebuiltFromClean);
        Assert.Equal((1, false), (Told(), File.Exists(cache)));

        await File.WriteAllTextAsync(cache, left, token);
        Assert.Null((await BuildAsync(answering)).RebuiltFromClean);
        Assert.Equal((1, true), (Told(), File.Exists(cache)));
    }

    /// <summary>
    /// A file a configure read that cannot be read here is never what it was, so each build is configured without the cache
    /// until it can be, and the first after that too: what the one before it was given is not known.
    /// </summary>
    [Fact]
    public async Task AFileAConfigureRead_ThatCannotBeRead_IsNeverWhatItWas()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var cache = Path.Combine(request.BuildDirectory, BuildDirectoryGuard.CMakeCacheFileName);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = ["held.txt"] };

        File.SetLastWriteTimeUtc(temp.WriteFile("held.txt", "1"), HoursFromNow(-1));

        async Task<bool> KeepsItsCacheAsync(bool held)
        {
            if (Directory.Exists(request.BuildDirectory))
            {
                await File.WriteAllTextAsync(cache, CacheOf(request), token);
            }

            var fileSystem = held ? new UnreadableInput(factory.FileSystem, "held.txt") : factory.FileSystem;

            Assert.Null((await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, fileSystem: fileSystem))).RebuiltFromClean);

            return File.Exists(cache);
        }

        Assert.False(await KeepsItsCacheAsync(held: false));
        Assert.True(await KeepsItsCacheAsync(held: false));
        Assert.False(await KeepsItsCacheAsync(held: true));
        Assert.False(await KeepsItsCacheAsync(held: true));
        Assert.False(await KeepsItsCacheAsync(held: false));
        Assert.True(await KeepsItsCacheAsync(held: false));
    }

    /// <summary>
    /// Which files a configure read is recorded as it ends, not only as the build does, so a build stopped after it is not
    /// one whose configure nothing is known of. Tests run without building prove nothing where one of them has changed
    /// since, wherever it is: which tests there are can come of it.
    /// </summary>
    [Fact]
    public async Task WhatAConfigureRead_IsRecordedAsItEnds_AndIsAskedOfTestsWithoutABuild()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var shared = outside.WriteFile("tests.txt", "a");
        var recorded = new List<IReadOnlyDictionary<string, string>?>();

        File.SetLastWriteTimeUtc(shared, HoursFromNow(-1));

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () => recorded.Add(BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Configured)) { Reads = [shared] };

        await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));
        Assert.Equal(Path.GetFullPath(shared), Assert.Single(Assert.Single(recorded)!).Key);

        Task<string?> UnprovedAsync() => Service(factory, exitCode: 0).UnprovedAsync(Config(), request, token);

        Assert.Null(await UnprovedAsync());

        await File.WriteAllTextAsync(shared, "a b", token);
        Assert.Equal(
            "what says which tests there are has changed since the last build of project 'app' where they run, and a test added "
            + $"since is in no build: {Path.GetFullPath(shared)}; build the leg",
            await UnprovedAsync());

        await File.WriteAllTextAsync(shared, "a", token);
        Assert.Null(await UnprovedAsync());
    }

    /// <summary>
    /// Where a CMake build is configured without its cache, so is each project that ExternalProject builds there: its cache
    /// goes, with what says it is configured, and that it is built, which it is again after; not what says it is fetched. One
    /// that nothing says what makes again, wherever its source is, starts the whole directory from clean, where what there
    /// is to build is said otherwise, but not where only the last configure did not finish. What CMake itself makes again is
    /// left: what its checks keep, and what FetchContent fetches by, in the directory it has for that; any other of that
    /// name is one.
    /// </summary>
    [Theory]
    [InlineData("dep-prefix/src/dep-build", null, false, true)]
    [InlineData("own/build", null, true, false)]
    [InlineData("_deps/a-subbuild", null, false, false)]
    [InlineData("_deps/a-build", null, true, false)]
    [InlineData("_deps/more/a-subbuild", null, true, false)]
    [InlineData("other/a-subbuild", null, true, false)]
    [InlineData("other/a-subbuild", "other/", false, false)]
    [InlineData("_deps/a-subbuild", "other", true, false)]
    [InlineData("CMakeFiles/4.3.2/check", null, false, false)]
    public async Task ACMakeBuildThatRunsAnother_HasItConfiguredAgain_OrStartsFromClean(string below, string? fetched, bool rebuilds, bool goes)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "cmake", Path = ".", BuildOutputs = tracked.Project.BuildOutputs } };
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = ["version.txt"] };
        string Built(string name) => Path.GetFullPath(name, request.BuildDirectory);

        Task<BuildResult> BuildAsync(IFileSystem? fileSystem = null, IProcessRunner? runner = null)
            => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: runner ?? phases, fileSystem: fileSystem));

        void Leave()
        {
            foreach (var (name, content) in new[]
            {
                ("CMakeCache.txt", CacheOf(request) + (fetched is null ? string.Empty : $"FETCHCONTENT_BASE_DIR:PATH={fetched}\n")),
                (below + "/CMakeCache.txt", "# of any source"),
                ("dep-prefix/src/dep-stamp/dep-download", string.Empty),
            })
            {
                BuildServiceTests.Leave(request, name, content);
            }

            LeaveProject(request, string.Empty, "dep");
        }

        temp.WriteFile("CMakeLists.txt", "option(CHOSEN \"\" OFF)");
        File.SetLastWriteTimeUtc(temp.WriteFile("version.txt", "1"), HoursFromNow(-1));
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        Leave();
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        await EditAsync(temp, "src/app.cpp", "int main(){ return 0; }\n", HoursFromNow(1), token);
        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.True(File.Exists(Built(below + "/CMakeCache.txt")));

        // One that did not say what it read, and the next, which says so: nothing says anything changed.
        await BuildAsync(runner: new ConfiguringRunner("GNU", "13.2.0", exitCode: 1));
        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.Equal(!goes, File.Exists(Built(below + "/CMakeCache.txt")));

        foreach (var (changed, content) in new[] { ("CMakeLists.txt", "option(CHOSEN \"\" ON)"), ("version.txt", "2") })
        {
            Leave();
            await EditAsync(temp, changed, content, HoursFromNow(1), token);

            Assert.Equal(
                rebuilds
                    ? $"another CMake build that this one runs: '{changed}' is not as the last build here read it, and the build in "
                        + $"'{below}' keeps a cache of its own, which holds what an option, a find or a check came to before"
                    : null,
                (await BuildAsync()).RebuiltFromClean);
            Assert.Equal(!goes && !rebuilds, File.Exists(Built(below + "/CMakeCache.txt")));
            Assert.Equal(!goes && !rebuilds, File.Exists(Built("dep-prefix/src/dep-stamp/dep-configure")));
            Assert.Equal(!goes && !rebuilds, File.Exists(Built("dep-prefix/src/dep-stamp/dep-build")));
            Assert.Equal(!rebuilds, File.Exists(Built("dep-prefix/src/dep-stamp/dep-download")));
            Assert.Null((await BuildAsync()).RebuiltFromClean);
        }

        await EditAsync(temp, "CMakeLists.txt", "option(CHOSEN \"\" OFF)", HoursFromNow(1), token);

        Assert.Equal(
            "an unreadable build directory: what it holds, and what its rules make there, could not be read: "
            + UnreadableBuildDirectory.Refusal.TrimEnd('.'),
            (await BuildAsync(new UnreadableBuildDirectory(factory.FileSystem, request.BuildDirectory))).RebuiltFromClean);
    }

    /// <summary>
    /// The cache of a build below that nothing configures again, which is a link to nothing, is one there, as a file there is:
    /// where a file the leg's configure read is not as it was, the leg starts from clean, as that build keeps a cache of its
    /// own (red where a look that follows the link takes the build for one with no cache, <see cref="BuildService"/>'s
    /// CachesIn).
    /// </summary>
    [Fact]
    public async Task ACacheOfABuildBelowThatIsALinkToNothing_IsOneThere_AsAFileIs()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "cmake", Path = ".", BuildOutputs = tracked.Project.BuildOutputs } };
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = ["version.txt"] };
        var cache = Path.GetFullPath("own/build/CMakeCache.txt", request.BuildDirectory);

        Task<BuildResult> BuildAsync(IFileSystem? fileSystem = null) => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, fileSystem: fileSystem));

        temp.WriteFile("CMakeLists.txt", "option(CHOSEN \"\" OFF)");
        File.SetLastWriteTimeUtc(temp.WriteFile("version.txt", "1"), HoursFromNow(-1));
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        Leave(request, "CMakeCache.txt", CacheOf(request));
        Leave(request, "own/build/CMakeCache.txt", "# of any source");
        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.True(File.Exists(cache));

        await EditAsync(temp, "version.txt", "2", HoursFromNow(1), token);

        // The cache below, as the build sees it: no file, and a link at the name.
        Assert.Equal(
            "another CMake build that this one runs: 'version.txt' is not as the last build here read it, and the build in "
                + "'own/build' keeps a cache of its own, which holds what an option, a find or a check came to before",
            (await BuildAsync(new LinkToNothingAt(factory.FileSystem, cache))).RebuiltFromClean);
    }

    /// <summary>
    /// A build below that ExternalProject configures loses its cache with the leg's own, and keeps its rules until it is
    /// configured again, so what they made is told of them as before: nothing starts from clean, whatever the last configure
    /// came to. Nor does it for one that something else configures and that has no cache, which keeps nothing.
    /// </summary>
    [Theory]
    [InlineData("Ninja", 0)]
    [InlineData("Ninja", 1)]
    [InlineData("Unix Makefiles", 0)]
    [InlineData("Unix Makefiles", 1)]
    public async Task ABuildBelowWithoutItsCache_KeepsWhatItsRulesMade(string generator, int exitCode)
    {
        const string Below = "one-prefix/src/one-build";

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var caches = new List<bool>();
        string Built(string file) => Path.GetFullPath(file, request.BuildDirectory);

        void Configuring()
        {
            caches.Add(File.Exists(Built(Below + "/CMakeCache.txt")));
            LeaveCache(request, generator);
        }

        Task<BuildResult> BuildAsync(int exits = 0)
            => BuildOnceAsync(
                factory,
                request,
                token,
                Service(
                    factory,
                    exitCode: 0,
                    phases: new ConfiguringRunner(
                        "GNU",
                        "13.2.0",
                        exits,
                        building: () => LeaveBuild(request, Below, generator, temp.Combine("none.txt"), temp.Combine("none.cmake")))
                    {
                        Reads = [],
                        Configuring = Configuring,
                    },
                    dependencies: new RecordingRunner(Compiled(request, "app.o", "src/app.cpp"))));

        temp.WriteFile("CMakeLists.txt", "option(CHOSEN \"\" OFF)");
        await BuildAsync();
        LeaveRules(request, generator, ["none"]);
        LeaveProject(request, string.Empty, "one");
        Leave(request, "other/CMakeFiles/TargetDirectories.txt");
        Assert.Null((await BuildAsync()).RebuiltFromClean);
        caches.Clear();

        await EditAsync(temp, "CMakeLists.txt", "option(CHOSEN \"\" ON)", HoursFromNow(1), token);

        var edited = await BuildAsync(exitCode);

        Assert.Equal((exitCode == 0, null), (edited.Verdict.Verdict == LegVerdict.Passed, edited.RebuiltFromClean));
        Assert.Equal("made", await File.ReadAllTextAsync(Built(Below + "/out"), token));

        if (exitCode != 0)
        {
            Assert.Null((await BuildAsync()).RebuiltFromClean);
        }

        Assert.Equal(Enumerable.Repeat(false, 1 + exitCode), caches);
        Assert.True(File.Exists(Built(Below + "/CMakeCache.txt")));

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.Equal((2 + exitCode, true), (caches.Count, caches[^1]));
    }

    /// <summary>
    /// A CMake build that passes warns where what one of its targets is built as is outside its directory, and keeps its
    /// verdict; one that makes it there says nothing.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACMakeBuildThatMakesSomethingOutsideItsDirectory_WarnsOfIt(bool outside)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var made = temp.WriteFile(Path.Combine("bin", "app"));
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [], Target = $$"""{ "artifacts": [ { "path": "{{(outside ? made.Replace('\\', '/') : "bin/app")}}" } ] }""" };

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases))).Verdict.Verdict);
        Assert.Equal(
            outside,
            (factory.StandardOutput.ToString() + factory.StandardError).Contains($"{Leg}: its build makes {made} outside the leg's build directory, ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A source generated outside the build directory is another build's to generate too: where one is not as the last
    /// build here left it - changed, or gone - this one starts from clean, and where it is, it goes on. So it does after one
    /// that failed, which generated it too; but not after one that was stopped, of which nothing says that it did.
    /// </summary>
    [Fact]
    public async Task ASourceGeneratedOutside_ThatIsNotAsTheLastBuildHereLeftIt_StartsItsBuildFromClean()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var generated = temp.Combine("src", "made.cpp");
        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () => File.WriteAllText(generated, "one"))
        {
            Reads = [],
            Target = """{ "sources": [ { "path": "src/made.cpp", "isGenerated": true }, { "path": "src/app.cpp" } ] }""",
        };

        async Task<string?> RebuiltAsync(IProcessRunner? runner = null, CancellationToken? stop = null)
        {
            LeaveCache(request);

            return (await BuildOnceAsync(factory, request, stop ?? token, Service(factory, exitCode: 0, phases: runner ?? phases))).RebuiltFromClean;
        }

        var otherwise = $"a source that another build can have generated: '{generated}' is outside the build directory, and is not "
            + "as the last build here left it";

        Assert.Null(await RebuiltAsync());
        Assert.Equal([generated], BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Generated.Keys);
        Assert.Null(await RebuiltAsync());

        File.WriteAllText(generated, "another leg's");
        Assert.Equal(otherwise, await RebuiltAsync());
        Assert.Null(await RebuiltAsync());

        Assert.Null(await RebuiltAsync(new ScriptedPhases(building: () => File.WriteAllText(generated, "failed"), buildExitCode: 1)));
        Assert.Null(await RebuiltAsync());

        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            var stopped = new ScriptedPhases(building: () =>
            {
                File.WriteAllText(generated, "stopped");
                limit.Cancel();
            });

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RebuiltAsync(stopped, limit.Token));
        }

        Assert.Equal(otherwise, await RebuiltAsync());
        Assert.Null(await RebuiltAsync());

        File.Delete(generated);
        Assert.Equal(otherwise, await RebuiltAsync());
    }

    /// <summary>
    /// Where a file came, or is gone, that a compile may include or ask for now, what that made is removed, for the build
    /// to make again, and how many are is said: ninja and make say what each read. Where it is not there, there is nothing
    /// to remove, or to say; a link to nothing there is there, and goes as itself, for the build to make the output in its
    /// place (red where a look that follows the link decides it). Where nothing says what one read, as nothing does of another build tool's, or of no cache of
    /// CMake's, or ninja cannot say, the build starts from clean. One that git is told to ignore since, which is there still,
    /// is none that is gone.
    /// </summary>
    [Theory]
    [InlineData("Ninja", "src/config.h", "removed")]
    [InlineData("Ninja Multi-Config", "src/config.h", "removed")]
    [InlineData("Unix Makefiles", "src/config.h", "removed")]
    [InlineData("Unix Makefiles", "src/config.h", "absent")]
    [InlineData("Ninja", "src/config.h", "dangling")]
    [InlineData("Ninja", "gone:src/asked.h", "removed")]
    [InlineData("Unix Makefiles", "gone:src/asked.h", "removed")]
    [InlineData("Ninja", "src/other.h", "kept")]
    [InlineData("Unix Makefiles", "src/other.h", "kept")]
    [InlineData("Ninja", "docs/config.h", "kept")]
    [InlineData("Ninja", "gone:src/own.h", "kept")]
    [InlineData("Ninja", "", "kept")]
    [InlineData("Visual Studio 18 2026", "", "kept")]
    [InlineData("Visual Studio 18 2026", "src/other.inc", "untold")]
    [InlineData("Xcode", "gone:src/own.h", "untold")]
    [InlineData(null, "src/other.txt", "untold")]
    [InlineData("Ninja", "src/config.h", "unanswered")]
    [InlineData("Ninja", "ignored:src/held/asked.h", "kept")]
    [InlineData("Unix Makefiles", "ignored:src/held/asked.h", "kept")]
    public async Task WhatAFileThatCameOrIsGoneLeavesInDoubt_IsMadeAgain(string? generator, string changed, string expected)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };
        var name = changed[(changed.IndexOf(':', StringComparison.Ordinal) + 1)..];
        var ignored = changed.StartsWith("ignored:", StringComparison.Ordinal);

        temp.WriteFile(Path.Combine("src", "asked.h"));
        temp.WriteFile(Path.Combine("src", "own.h"));

        if (ignored)
        {
            temp.WriteFile(name.Replace('/', Path.DirectorySeparatorChar));
        }

        // Asked for by its name from the source's own directory, which the compile of each tool here looks in: what ninja's
        // is told is not what this test gives it.
        await EditAsync(temp, "src/app.cpp", "#include <config.h>\n#if __has_include(\"asked.h\")\n#endif\n#if __has_include(\"held/asked.h\")\n#endif\n", HoursFromNow(-1), token);

        bool Recorded() => BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Tree!.ContainsKey("src/held/asked.h");

        Task<BuildResult> BuildAsync(IProcessRunner ninja, IFileSystem? fileSystem = null)
            => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, dependencies: ninja, fileSystem: fileSystem));

        var ninja = new RecordingRunner(Compiled(request, "app.o", "src/app.cpp"));

        await BuildAsync(ninja);
        Assert.Null((await BuildAsync(ninja)).RebuiltFromClean);
        Assert.Equal(ignored, Recorded());

        if (generator is not null)
        {
            LeaveCache(request, generator);
        }

        var made = LeaveCompile(request, generator, "app.o", "src/app.cpp", "-Isrc/../src -Isrc/inc");

        if (changed.StartsWith("gone:", StringComparison.Ordinal))
        {
            File.Delete(temp.Combine(name.Split('/')));
        }
        else if (ignored)
        {
            temp.WriteFile(Path.Combine(".git", "info", "exclude"), name[..(name.LastIndexOf('/') + 1)] + "\n");
        }
        else if (changed.Length > 0)
        {
            temp.WriteFile(name.Replace('/', Path.DirectorySeparatorChar));
        }

        if (expected == "absent")
        {
            File.Delete(made);
        }

        var how = changed.StartsWith("gone:", StringComparison.Ordinal) ? $"'{name}' is gone" : $"'{name}' came";
        // A link to nothing at the output, as the build sees it: no file, and a link at the name.
        var result = await BuildAsync(expected == "unanswered" ? new QuietRunner(1) : ninja, expected == "dangling" ? new LinkToNothingAt(factory.FileSystem, made) : null);
        var said = factory.StandardOutput.ToString() + factory.StandardError;

        // Otherwise git was not told to ignore it, and the row says nothing.
        Assert.False(ignored && Recorded());
        Assert.Equal(expected == "kept", File.Exists(made));
        Assert.Equal(
            expected is "removed" or "dangling",
            said.Contains($"{Leg}: making 1 output(s) again that a build tool can miss, 'obj/app.o' among them: {how}, which it may be made otherwise by", StringComparison.Ordinal));

        switch (expected)
        {
            case "untold":
                Assert.Equal(
                    $"what its compiles read is not told: {how}, which one of them may include or ask for, and what they read is "
                        + "told where ninja or make built it, and CMake's cache says so",
                    result.RebuiltFromClean);
                break;
            case "unanswered":
                Assert.StartsWith("what was built here could not be told, or what is to be made again removed: ", result.RebuiltFromClean, StringComparison.Ordinal);
                break;
            default:
                Assert.Null(result.RebuiltFromClean);
                break;
        }
    }

    /// <summary>
    /// A file that came is found where every compile looks: as the environment its phases are given says, or as its
    /// compiler does by itself, which CMake keeps. And it is found before one of cl's own headers, which INCLUDE says where
    /// are: what cl printed that a compile read names none of those.
    /// </summary>
    [Theory]
    [InlineData("CPATH")]
    [InlineData("implicit")]
    [InlineData("INCLUDE")]
    public async Task WhereEveryCompileLooks_IsLookedIn(string says)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var cl = says == "INCLUDE";
        var looks = Directory.CreateDirectory(temp.Combine("looks")).FullName;
        var systems = Path.GetDirectoryName(temp.WriteFile(Path.Combine("systems", "config.h")))!;
        var given = new Dictionary<string, string>();
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };

        if (says != "implicit")
        {
            given[says] = cl ? systems : looks;
        }

        var request = tracked with { LegEnvironment = new LegEnvironment(given, []) };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        await EditAsync(temp, "src/app.cpp", cl ? "\n" : "#include <config.h>\n", HoursFromNow(-1), token);
        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");

        if (says == "implicit")
        {
            Leave(request, "CMakeFiles/4.3.2/CMakeCXXCompiler.cmake", $"set(CMAKE_CXX_IMPLICIT_INCLUDE_DIRECTORIES \"{looks.Replace('\\', '/')}\")\n");
        }

        var made = LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", cl ? $"\"-I{looks.Replace('\\', '/')}\"" : string.Empty, cl: cl);

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.True(File.Exists(made));

        temp.WriteFile(Path.Combine("looks", "config.h"));
        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.False(File.Exists(made));
    }

    /// <summary>
    /// What nothing says the reads of can have read any file that comes, or is gone. But what is CMake's own, as each answer
    /// it gives is, what the harness keeps, and a cache that the build has removed itself are none of them.
    /// </summary>
    [Fact]
    public async Task WhatIsCMakesOwn_OrTheHarnesss_NeitherComesNorGoes()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        Action configuring = () => { };
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [], Configuring = () => configuring() };

        async Task<(string? Clean, int Phases)> BuildAsync()
        {
            var before = phases.Started.Count;
            var result = await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

            return (result.RebuiltFromClean, phases.Started.Count - before);
        }

        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveRules(request, "Unix Makefiles", ["none"]);

        var made = LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", string.Empty);

        File.Delete(Path.Combine(request.BuildDirectory, "CMakeFiles", "app.dir", "app.o.d"));
        Assert.Equal((null, 2), await BuildAsync());
        Assert.Equal((null, 2), await BuildAsync());
        Assert.True(File.Exists(made));

        // It goes as one that did not say what it read left it, and the configure over it makes none.
        await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: new ConfiguringRunner("GNU", "13.2.0")));
        Assert.Equal((null, 2), await BuildAsync());
        Assert.Equal((false, true), (File.Exists(Path.Combine(request.BuildDirectory, "CMakeCache.txt")), File.Exists(made)));

        configuring = () => Leave(request, "gen/any.txt");
        Assert.Equal((null, 2), await BuildAsync());
        Assert.False(File.Exists(made));
    }

    /// <summary>
    /// What is in doubt twice is removed once, and counted once: for a file that came as a phase ran, and one it read that
    /// changed then; or for one that a build which did not finish made, and one of the tree that came since.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatIsInDoubtTwice_IsCountedOnce(bool unfinished)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var read = Path.Combine(request.BuildDirectory, "gen", "read.h");
        var making = false;

        void Make()
        {
            if (making)
            {
                making = false;
                Leave(request, "gen/config.h");
                Leave(request, "gen/read.h", "second");
            }
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: Make) { Reads = [], Configuring = () => LeaveCache(request, "Unix Makefiles") };

        Task<BuildResult> BuildAsync(IProcessRunner? runner = null)
            => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: runner ?? phases));

        await EditAsync(temp, "src/app.cpp", "#include <config.h>\n#include <more.h>\n", HoursFromNow(-1), token);
        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", "-Igen", reads: read);
        Leave(request, "gen/read.h", "first");
        File.SetLastWriteTimeUtc(read, HoursFromNow(-1));
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        making = true;

        if (unfinished)
        {
            Assert.Equal(LegVerdict.Failed, (await BuildAsync(new ScriptedPhases(building: Make, buildExitCode: 1))).Verdict.Verdict);
            temp.WriteFile(Path.Combine("src", "more.h"));
        }

        Assert.Null((await BuildAsync()).RebuiltFromClean);

        var said = factory.StandardOutput.ToString();

        Assert.Equal((2, 2), (said.Split("output(s) again that a build tool can miss").Length, said.Split("making 1 output(s) again").Length));
    }

    /// <summary>
    /// What this build would not make again, where it is gone, starts it from clean: what another build that something
    /// other than ExternalProject runs made, what is outside its directory, and what a link there leads to.
    /// </summary>
    [Theory]
    [InlineData("dep/CMakeCache.txt", "dep/obj/app.o")]
    [InlineData(null, "../elsewhere/app.o")]
    [InlineData(null, "link/app.o")]
    public async Task WhatThisBuildWouldNotMakeAgain_StartsItFromClean(string? cache, string output)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        await EditAsync(temp, "src/app.cpp", "#include \"config.h\"\n", HoursFromNow(-1), token);
        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        Directory.CreateDirectory(temp.Combine("build", "other"));
        TestLinks.DirectoryLink(Path.Combine(request.BuildDirectory, "link"), temp.Combine("build", "other"));

        if (cache is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(request.BuildDirectory, cache))!);
            await File.WriteAllTextAsync(Path.Combine(request.BuildDirectory, cache), CacheOf(request, "Unix Makefiles"), token);
        }

        var made = LeaveCompile(request, "Unix Makefiles", cache is null ? output : "obj/app.o", "src/app.cpp", string.Empty, cache is null ? string.Empty : "dep");

        temp.WriteFile(Path.Combine("src", "config.h"));

        Assert.True(File.Exists(made));
        Assert.Equal(NotMadeAgain("'src/config.h' came", output), (await BuildAsync()).RebuiltFromClean);
        Assert.Equal(output == "link/app.o" || cache is null, File.Exists(output == "link/app.o" ? temp.Combine("build", "other", "app.o") : made));
    }

    /// <summary>What is said of <paramref name="output"/>, in doubt for <paramref name="how"/>, that its build would not make again.</summary>
    private static string NotMadeAgain(string how, string output)
        => $"what this build would not make again: {how}, which '{output}' may be made otherwise by, and that is outside the build "
            + "directory, or reached through a link, or of a build that something other than ExternalProject runs";

    /// <summary>
    /// What a project made is made again by it wherever it is in the leg's build directory, as where several have one for
    /// all that they make: not only in its own.
    /// </summary>
    [Fact]
    public async Task WhatAProjectMadeElsewhereInTheBuildDirectory_IsMadeAgainByIt()
    {
        const string Below = "one-prefix/src/one-build";

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        await EditAsync(temp, "src/app.cpp", "#include \"config.h\"\n", HoursFromNow(-1), token);
        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        Leave(request, Below + "/CMakeCache.txt", CacheOf(request, "Unix Makefiles"));
        LeaveProject(request, string.Empty, "one", source: Path.Combine(request.BuildDirectory, "fetched"));

        var made = LeaveCompile(request, "Unix Makefiles", "../../../shared/app.o", "src/app.cpp", string.Empty, Below);

        temp.WriteFile(Path.Combine("src", "config.h"));

        Assert.Equal((Path.Combine(request.BuildDirectory, "shared", "app.o"), true), (made, File.Exists(made)));
        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.Equal((false, false), (File.Exists(made), File.Exists(Path.Combine(request.BuildDirectory, "one-prefix", "src", "one-stamp", "one-build"))));
    }

    /// <summary>
    /// What a project that ExternalProject builds made is made again as the leg's own is, by having that build it, and each
    /// project it is built by in turn: what says each is built goes first, and nothing else that says where it stands. One
    /// on the way that something else builds starts the leg from clean.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatAProjectOfExternalProjectsMade_IsMadeAgainByIt(bool onTheWay)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };
        var outer = onTheWay ? "outer-prefix/src/outer-build" : "outer";
        var inner = outer + "/inner-prefix/src/inner-build";
        string Built(string name) => Path.GetFullPath(name, request.BuildDirectory);

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        await EditAsync(temp, "src/app.cpp", "#include \"config.h\"\n", HoursFromNow(-1), token);
        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        Leave(request, outer + "/CMakeCache.txt", CacheOf(request, "Unix Makefiles"));
        Leave(request, inner + "/CMakeCache.txt", CacheOf(request, "Unix Makefiles"));
        LeaveProject(request, string.Empty, "outer");
        LeaveProject(request, string.Empty, "other");
        LeaveProject(request, outer + "/", "inner");

        var made = LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", string.Empty, inner);

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        temp.WriteFile(Path.Combine("src", "config.h"));

        if (!onTheWay)
        {
            Assert.Equal(NotMadeAgain("'src/config.h' came", inner + "/obj/app.o"), (await BuildAsync()).RebuiltFromClean);
            return;
        }

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.False(File.Exists(made));

        foreach (var (stamps, gone) in new[] { ("outer-prefix/src/outer-stamp/outer", true), (outer + "/inner-prefix/src/inner-stamp/inner", true), ("other-prefix/src/other-stamp/other", false) })
        {
            Assert.Equal((true, !gone, true), (File.Exists(Built(stamps + "-configure")), File.Exists(Built(stamps + "-build")), File.Exists(Built(stamps + "-install"))));
        }
    }

    /// <summary>
    /// What says that something stands goes before that does: where its removal is stopped, what says that the project is
    /// built is gone, though it is still said to be configured, and what is said of the last build says that something was
    /// removed.
    /// </summary>
    [Fact]
    public async Task WhatSaysThatSomethingStands_GoesFirst()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };
        string Built(string name) => Path.GetFullPath(name, request.BuildDirectory);

        Task<BuildResult> BuildAsync(IFileSystem? fileSystem = null)
            => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, fileSystem: fileSystem));

        bool Removed() => BuildProof.Of(factory.FileSystem, temp.Path, request.BuildDirectory, request.Project.Name)!.Removed;

        await EditAsync(temp, "src/app.cpp", "#include \"config.h\"\n", HoursFromNow(-1), token);
        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        Leave(request, "one-prefix/src/one-build/CMakeCache.txt", CacheOf(request, "Unix Makefiles"));
        LeaveProject(request, string.Empty, "one");

        var made = LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", string.Empty, "one-prefix/src/one-build");

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.Equal((false, true), (Removed(), File.Exists(Built("one-prefix/src/one-stamp/one-build"))));

        temp.WriteFile(Path.Combine("src", "config.h"));

        // What fails there starts the build from clean, which is stopped before anything else is gone.
        await Assert.ThrowsAsync<IOException>(() => BuildAsync(new StoppingAsItRemoves(
            new StoppingAsItRemoves(factory.FileSystem, made, request.TreeRoot),
            RecordOf(request, temp),
            request.TreeRoot)));

        Assert.Equal(
            (true, true, false, true),
            (File.Exists(made), Removed(), File.Exists(Built("one-prefix/src/one-stamp/one-build")), File.Exists(Built("one-prefix/src/one-stamp/one-configure"))));
    }

    /// <summary>
    /// A project that ExternalProject builds is built again where a file that came, changed or is gone since the last build
    /// began is below its sources, as where a link leads to them, and so is each it is in: its own build tool sees to the
    /// rest. So is one whose directories nothing says, or whose sources hold a link to others, for any file. A link to a
    /// file is where it is, and changes as that does; and one whose date is not known may have. Where none did, though one
    /// is written again as it was, none is; nor where it is elsewhere, nor one whose sources are fetched into the build
    /// directory, or what only has the name of what says so. What says it is configured, or installed, stands.
    /// </summary>
    [Theory]
    [InlineData("edited", true, true)]
    [InlineData("dated", true, true)]
    [InlineData("came", true, true)]
    [InlineData("gone", true, true)]
    [InlineData("through", true, true)]
    [InlineData("undated", true, true)]
    [InlineData("elsewhere", false, true)]
    [InlineData("nothing", false, false)]
    public async Task AProjectBuiltOfTheTree_IsBuiltAgainWhereItsSourcesChanged(string how, bool again, bool any)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };
        var written = HoursFromNow(-1);

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        bool Stands(string project, string step) => File.Exists(Path.GetFullPath($"{project}-{step}", request.BuildDirectory));

        temp.WriteFile(Path.Combine("ext", "sub", "data.txt"), "first");
        temp.WriteFile(Path.Combine("ext-two", "own.txt"));
        temp.WriteFile(Path.Combine("holds", "own.txt"));
        TestLinks.DirectoryLink(temp.Combine("holds", "link"), temp.Combine("ext-two"));
        File.SetLastWriteTimeUtc(temp.Combine("ext", "sub", "data.txt"), written);

        if (how == "through")
        {
            TestLinks.OrSkip(() => File.CreateSymbolicLink(temp.Combine("ext", "sub", "through.txt"), temp.WriteFile(Path.Combine("docs", "target.txt"))));
        }

        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        TestLinks.DirectoryLink(Path.Combine(request.BuildDirectory, "link"), temp.Combine("ext"));
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        LeaveProject(request, string.Empty, "fetched");
        Leave(request, "fetched-prefix/src/fetched-build/CMakeCache.txt", CacheOf(request, "Unix Makefiles"));
        LeaveProject(request, "fetched-prefix/src/fetched-build/", "within", temp.Combine("ext", "sub"));
        LeaveProject(request, string.Empty, "alone");
        LeaveProject(request, string.Empty, "own", temp.Combine("ext"));
        LeaveProject(request, string.Empty, "other", temp.Combine("ext-two"));
        LeaveProject(request, string.Empty, "holds", temp.Combine("holds"));
        LeaveProject(request, string.Empty, "linked", Path.Combine(request.BuildDirectory, "link", "sub"));
        LeaveProject(request, string.Empty, "untold", "relative\0name");

        foreach (var (name, steps) in new (string, string[])[]
        {
            ("older/older", ["mkdir", "configure", "build", "install"]),
            ("older/Debug/older", ["mkdir", "configure", "build", "install"]),
            ("named/none", ["configure", "build", "install"]),
            ("named/neither", ["mkdir", "build"]),
        })
        {
            foreach (var step in steps)
            {
                Leave(request, $"{name}-{step}");
            }
        }

        switch (how)
        {
            case "edited":
                temp.WriteFile(Path.Combine("ext", "sub", "data.txt"), "other");
                File.SetLastWriteTimeUtc(temp.Combine("ext", "sub", "data.txt"), written);
                break;
            case "dated":
                File.SetLastWriteTimeUtc(temp.Combine("ext", "sub", "data.txt"), HoursFromNow(-2));
                break;
            case "came":
                temp.WriteFile(Path.Combine("ext", "sub", "more.txt"));
                break;
            case "gone":
                File.Delete(temp.Combine("ext", "sub", "data.txt"));
                break;
            case "through":
                temp.WriteFile(Path.Combine("docs", "target.txt"), "other");
                break;
            case "undated":
                var lines = (await File.ReadAllLinesAsync(RecordOf(request, temp), token)).ToList();
                var dated = lines.FindIndex(line => line.StartsWith("file 5@", StringComparison.Ordinal) && line.EndsWith(" ext/sub/data.txt", StringComparison.Ordinal));

                lines[dated] = "file 5 ext/sub/data.txt";
                await File.WriteAllTextAsync(RecordOf(request, temp), string.Join('\n', lines) + "\n", token);
                break;
            case "elsewhere":
                temp.WriteFile("more.txt");
                break;
            default:
                temp.WriteFile(Path.Combine("ext", "sub", "data.txt"), "first");
                File.SetLastWriteTimeUtc(temp.Combine("ext", "sub", "data.txt"), written);
                break;
        }

        if (how == "edited")
        {
            // As long as it was, and as old: only its size says that it is not as it was.
            temp.WriteFile(Path.Combine("ext", "sub", "data.txt"), "another size");
            File.SetLastWriteTimeUtc(temp.Combine("ext", "sub", "data.txt"), written);
        }

        Assert.Null((await BuildAsync()).RebuiltFromClean);

        foreach (var (project, built) in new[]
        {
            ("own-prefix/src/own-stamp/own", again),
            ("fetched-prefix/src/fetched-build/within-prefix/src/within-stamp/within", again),
            ("fetched-prefix/src/fetched-stamp/fetched", again),
            ("linked-prefix/src/linked-stamp/linked", again),
            ("holds-prefix/src/holds-stamp/holds", any),
            ("untold-prefix/src/untold-stamp/untold", any),
            ("older/older", any),
            ("older/Debug/older", any),
            ("other-prefix/src/other-stamp/other", false),
            ("alone-prefix/src/alone-stamp/alone", false),
            ("named/none", false),
        })
        {
            Assert.Equal((project, true, !built, true), (project, Stands(project, "configure"), Stands(project, "build"), Stands(project, "install")));
        }

        Assert.True(Stands("named/neither", "build"));

        var changed = how switch { "came" => "'ext/sub/more.txt' came", "gone" => "'ext/sub/data.txt' is gone", "elsewhere" => "'more.txt' came", "through" => "'docs/target.txt' is not as it was", _ => "'ext/sub/data.txt' is not as it was" };

        Assert.Equal(any, factory.StandardOutput.ToString().Contains($"{Leg}: building again what ExternalProject built, because {changed}, and nothing else has it look", StringComparison.Ordinal));
    }

    /// <summary>
    /// A plain glob, of which CMake records nothing, is taken again only as its project is configured. So where a file came,
    /// or is gone, below the sources of a project that ExternalProject builds and CMake configures, or in a directory that
    /// holds a file its configure read, it is configured again over the cache it has, and built, as the leg's own is
    /// configured by each build. One only written again has it built again alone; one elsewhere, nothing; and a project
    /// that CMake does not configure is built again alone.
    /// </summary>
    [Theory]
    [InlineData("came", true, false, false)]
    [InlineData("gone", true, false, false)]
    [InlineData("beside", true, false, false)]
    [InlineData("edited", true, true, false)]
    [InlineData("elsewhere", true, true, true)]
    [InlineData("came", false, true, false)]
    public async Task AProjectThatCMakeConfigures_IsConfiguredAgainOverItsCache_WhereAFileCameOrWent(string how, bool cmake, bool configured, bool built)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };
        string Built(string name) => Path.GetFullPath(name, request.BuildDirectory);

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        temp.WriteFile(Path.Combine("core", "main.c"), "int main(void){return 0;}\n");
        temp.WriteFile(Path.Combine("core", "b.c"), "int b(void){return 1;}\n");
        temp.WriteFile(Path.Combine("cmake", "sources.cmake"), "file(GLOB more ${CMAKE_CURRENT_LIST_DIR}/*.c)\n");
        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveProject(request, string.Empty, "core", source: temp.Combine("core"));

        if (cmake)
        {
            LeaveBuild(request, "core-prefix/src/core-build", "Ninja", temp.Combine("core", "main.c"), temp.Combine("cmake", "sources.cmake"));
        }

        Assert.Null((await BuildAsync()).RebuiltFromClean);

        switch (how)
        {
            case "came":
                temp.WriteFile(Path.Combine("core", "bad.c"), "#error broken\n");
                break;
            case "gone":
                File.Delete(temp.Combine("core", "b.c"));
                break;
            case "beside":
                temp.WriteFile(Path.Combine("cmake", "more.c"), "int more(void){return 2;}\n");
                break;
            case "edited":
                temp.WriteFile(Path.Combine("core", "b.c"), "int b(void){return 33;}\n");
                break;
            default:
                temp.WriteFile(Path.Combine("docs", "more.txt"), "more\n");
                break;
        }

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.Equal(
            (configured, built, true, cmake),
            (File.Exists(Built("core-prefix/src/core-stamp/core-configure")),
                File.Exists(Built("core-prefix/src/core-stamp/core-build")),
                File.Exists(Built("core-prefix/src/core-stamp/core-install")),
                File.Exists(Built("core-prefix/src/core-build/CMakeCache.txt"))));

        var changed = how switch { "came" => "'core/bad.c' came", "gone" => "'core/b.c' is gone", "beside" => "'cmake/more.c' came", _ => "'core/b.c' is not as it was" };

        Assert.Equal(
            !built,
            factory.StandardOutput.ToString().Contains($"{Leg}: building again what ExternalProject built, because {changed}, and nothing else has it look", StringComparison.Ordinal));
    }

    /// <summary>
    /// A glob with CONFIGURE_DEPENDS a build below takes again only as its own tool runs, and nothing runs that for a file
    /// that came or went where it looks, wherever that is. So as each build begins, that build's own cmake - the one its
    /// cache names - is asked, in its directory, with the script CMake wrote for that: where it says that a glob finds
    /// otherwise, or touches what says so, the build below is configured again over its cache, and built; where it says
    /// neither, nothing is. Where it fails, cannot be started, or no cmake is named, nothing is taken for found as it was:
    /// the build below is configured as from nothing. One for which CMake wrote no such script is asked nothing. Where each
    /// stamp is a link to nothing, its cmake is asked all the same, and each goes as itself (red where the gate before it
    /// follows the links and takes them for none, <see cref="BuildService"/>'s GlobbedAsync).
    /// </summary>
    [Theory]
    [InlineData("said", "otherwise")]
    [InlineData("dangling", "otherwise")]
    [InlineData("touched", "otherwise")]
    [InlineData("same", "same")]
    [InlineData("failed", "untold")]
    [InlineData("unstarted", "untold")]
    [InlineData("unnamed", "untold")]
    [InlineData("none", "same")]
    public async Task WhatTheOwnCMakeOfABuildBelowSaysOfItsGlobs_HasItConfiguredAgain(string how, string then)
    {
        const string Named = "core-prefix/src/core-build";

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };
        var below = Path.GetFullPath(Named, request.BuildDirectory);
        var script = Path.Combine(below, "CMakeFiles", CMakeGlobCheck.ScriptFileName);
        var stamp = Path.Combine(below, "CMakeFiles", CMakeGlobCheck.StampFileName);
        var cmake = temp.Combine("cmake", "bin", "cmake").Replace('\\', '/');
        var ok = new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false);
        var asked = false;

        var globs = new Answering(_ => !asked ? ok : how switch
        {
            "said" or "dangling" => new ProcessResult(0, string.Empty, "-- GLOB mismatch!\n", TimeSpan.Zero, TimedOut: false),
            "touched" => Touched(),
            "failed" => new ProcessResult(1, string.Empty, "CMake Error: cannot read the script\n", TimeSpan.Zero, TimedOut: false),
            "unstarted" => throw new ProgramStartException(cmake, $"'{cmake}' could not be started: Text file busy."),
            _ => ok,
        });

        ProcessResult Touched()
        {
            File.SetLastWriteTimeUtc(stamp, HoursFromNow(0));
            return ok;
        }

        string Built(string name) => Path.GetFullPath(name, request.BuildDirectory);

        Task<BuildResult> BuildAsync(IFileSystem? fileSystem = null)
            => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, fileSystem: fileSystem, globs: globs));

        // Each stamp of the build below, as the build sees it where the row says: no file, and a link at the name.
        IFileSystem? Stamps()
            => how != "dangling"
                ? null
                : new[] { "configure", "build", "install" }
                    .Select(step => Built($"core-prefix/src/core-stamp/core-{step}"))
                    .Aggregate(factory.FileSystem, (files, stamp) => new LinkToNothingAt(files, stamp));

        temp.WriteFile(Path.Combine("core", "main.c"), "int main(void){return 0;}\n");
        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveProject(request, string.Empty, "core", source: temp.Combine("core"));
        LeaveBuild(request, Named, "Ninja", temp.Combine("core", "main.c"), temp.Combine("none.txt"));
        File.AppendAllText(Path.Combine(below, BuildDirectoryGuard.CMakeCacheFileName), $"CMAKE_COMMAND:INTERNAL={cmake}\n");
        Leave(request, Named + "/CMakeFiles/" + CMakeGlobCheck.ScriptFileName, "# CMAKE generated file: DO NOT EDIT!\n");
        Leave(request, Named + "/CMakeFiles/" + CMakeGlobCheck.StampFileName, "# This file is generated by CMake for checking of the VerifyGlobs.cmake file\n");
        File.SetLastWriteTimeUtc(stamp, HoursFromNow(-9));
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        if (how == "unnamed")
        {
            File.WriteAllText(Path.Combine(below, BuildDirectoryGuard.CMakeCacheFileName), CacheOf(request, "Ninja"));
        }
        else if (how == "none")
        {
            File.Delete(script);
        }

        asked = true;
        Assert.Null((await BuildAsync(Stamps())).RebuiltFromClean);
        Assert.Equal(
            (then == "same", then == "same", true, then != "untold"),
            (File.Exists(Built("core-prefix/src/core-stamp/core-configure")),
                File.Exists(Built("core-prefix/src/core-stamp/core-build")),
                File.Exists(Built("core-prefix/src/core-stamp/core-install")),
                File.Exists(Path.Combine(below, BuildDirectoryGuard.CMakeCacheFileName))));

        // Asked as the build's own probes are: the cmake its cache names, the script, in its directory, as the leg's phases are.
        Assert.Equal(how is "unnamed" or "none" ? 1 : 2, globs.Started.Count);
        Assert.All(
            globs.Started,
            started => Assert.Equal($"{cmake} -P {script} in {below}", $"{started.FileName} {string.Join(' ', started.Arguments)} in {started.WorkingDirectory}"));

        var why = how switch
        {
            "said" or "touched" or "dangling" => $"a glob with CONFIGURE_DEPENDS of the build in '{Named}' finds otherwise now, as its own cmake says",
            "failed" => $"what the build in '{Named}' globs with CONFIGURE_DEPENDS could not be told: '{cmake} -P VerifyGlobs.cmake' exited 1",
            "unstarted" => $"what the build in '{Named}' globs with CONFIGURE_DEPENDS could not be told: '{cmake}' could not be started to run 'VerifyGlobs.cmake': '{cmake}' could not be started: Text file busy",
            "unnamed" => $"what the build in '{Named}' globs with CONFIGURE_DEPENDS could not be told: its cache names no cmake (CMAKE_COMMAND) to run 'VerifyGlobs.cmake' with",
            _ => null,
        };

        if (why is null)
        {
            Assert.DoesNotContain("building again what ExternalProject built", factory.StandardOutput.ToString(), StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains($"{Leg}: building again what ExternalProject built, because {why}, and nothing else has it look", factory.StandardOutput.ToString(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Answers each program as <paramref name="answer"/> says, recording what it was asked to start: one it cannot start, as a
    /// runner does, in what it hands back.
    /// </summary>
    private sealed class Answering(Func<ProcessRequest, ProcessResult> answer) : IProcessRunner
    {
        public List<ProcessRequest> Started { get; } = [];

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Started.Add(request);

            try
            {
                return Task.FromResult(answer(request));
            }
            catch (ProgramStartException ex)
            {
                return Task.FromException<ProcessResult>(ex);
            }
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>
    /// A build that ExternalProject runs is run again where a file of the tree that one of its steps is made of changed, as
    /// its rules say or as it recorded, wherever its sources are, and by whichever link either is named: so it is where a
    /// directory is, as a file there came or is gone; and as that is beside what its configure read, it is configured again
    /// over its cache first. And it is configured as from nothing first where its configure read that. One that says
    /// nothing of it, as another tool builds it, is for any. One that something else runs is left to that; but where its
    /// configure read the file, the leg starts from clean. A stamp that is a link to nothing is one there, and goes as itself
    /// (red where a look that follows the link picks what the removal takes, <see cref="BuildService"/>'s Again).
    /// </summary>
    [Theory]
    [InlineData("Unix Makefiles", "of", true, "built")]
    [InlineData("Ninja", "of", true, "built")]
    [InlineData("Ninja", "dangling", true, "built")]
    [InlineData("Unix Makefiles", "read", true, "built")]
    [InlineData("Unix Makefiles", "configured", true, "configured")]
    [InlineData("Ninja", "configured", true, "configured")]
    [InlineData("Unix Makefiles", "listed", true, "globbed")]
    [InlineData("Ninja", "unlisted", true, "globbed")]
    [InlineData("Unix Makefiles", "linked", true, "built")]
    [InlineData("Unix Makefiles", "alias", true, "built")]
    [InlineData("Unix Makefiles", "target", true, "built")]
    [InlineData("Unix Makefiles", "none", true, "none")]
    [InlineData("Ninja", "none", true, "none")]
    [InlineData("Xcode", "none", true, "built")]
    [InlineData("Ninja", "of", false, "none")]
    [InlineData("Ninja", "configured", false, "clean")]
    public async Task ABuildBelow_IsRunAgainWhereWhatItReadsInTheTreeChanged(string generator, string how, bool project, string again)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner(
            "GNU",
            "13.2.0",
            building: () => File.SetLastWriteTimeUtc(Path.Combine(request.BuildDirectory, "bin", "app"), HoursFromNow(-9).Date)) { Reads = [] };
        var name = project ? "one-prefix/src/one-build" : "one";
        var read = temp.WriteFile(Path.Combine("docs", "read.txt"), "first");
        var none = temp.Combine("docs", "none.txt");
        var target = outside.WriteFile("target.txt", "first");
        var of = how switch
        {
            "of" or "dangling" => read,
            "listed" or "unlisted" => temp.Combine("docs"),
            "linked" => Path.Combine(request.BuildDirectory, "link", "read.txt"),
            "alias" => Path.Combine(request.BuildDirectory, "alias.txt"),
            "target" => target,
            _ => none,
        };

        Task<BuildResult> BuildAsync(IFileSystem? fileSystem = null) => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, fileSystem: fileSystem));

        bool Stands(string file) => File.Exists(Path.GetFullPath(file, request.BuildDirectory));

        if (how == "target")
        {
            TestLinks.OrSkip(() => File.CreateSymbolicLink(temp.Combine("docs", "link.txt"), target));
        }

        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveBuild(request, name, generator, of, how == "configured" ? read : none);

        if (how == "linked")
        {
            TestLinks.DirectoryLink(Path.GetDirectoryName(of)!, temp.Combine("docs"));
        }
        else if (how == "alias")
        {
            TestLinks.OrSkip(() => File.CreateSymbolicLink(of, read));
        }

        if (how == "read")
        {
            LeaveCompile(request, generator, "obj/app.o", "src/app.cpp", string.Empty, name, reads: read);
        }

        if (project)
        {
            LeaveProject(request, string.Empty, "one");
        }

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.True(!project || Stands("one-prefix/src/one-stamp/one-build"));

        switch (how)
        {
            case "listed":
                temp.WriteFile(Path.Combine("docs", "more.txt"));
                break;
            case "unlisted":
                File.Delete(read);
                break;
            case "target":
                File.WriteAllText(target, "second");
                break;
            default:
                File.WriteAllText(read, "second");
                break;
        }

        Assert.Equal(
            again == "clean"
                ? "another CMake build that this one runs: 'docs/read.txt' is not as it was, and the build in 'one' keeps a cache of its own, "
                    + "which holds what an option, a find or a check came to before"
                : null,

            // The stamp of its build, as the build sees it: no file, and a link at the name.
            (await BuildAsync(how == "dangling" ? new LinkToNothingAt(factory.FileSystem, Path.GetFullPath("one-prefix/src/one-stamp/one-build", request.BuildDirectory)) : null))
                .RebuiltFromClean);
        Assert.Equal(again is not ("configured" or "clean"), Stands(name + "/CMakeCache.txt"));

        if (project)
        {
            Assert.Equal(
                (again == "none", again is not ("configured" or "globbed"), true),
                (Stands("one-prefix/src/one-stamp/one-build"), Stands("one-prefix/src/one-stamp/one-configure"), Stands("one-prefix/src/one-stamp/one-install")));
        }

        var changed = how switch { "listed" or "unlisted" => "docs", "target" => "docs/link.txt", _ => "docs/read.txt" };

        Assert.Equal(
            again is "built" or "configured" or "globbed",
            factory.StandardOutput.ToString().Contains($"because '{changed}' is not as it was, and nothing else has it look", StringComparison.Ordinal));
    }

    /// <summary>
    /// Leaves a build that <paramref name="generator"/> generated in <paramref name="name"/>, where one step makes
    /// <c>out</c> of <paramref name="of"/>, and whose configure read <paramref name="configured"/>.
    /// </summary>
    private static void LeaveBuild(BuildRequest request, string name, string generator, string of, string configured)
    {
        var (from, read) = generator == "Ninja" ? (NinjaSpelt(of), NinjaSpelt(configured)) : (Slashed(of).Replace(" ", "\\ ", StringComparison.Ordinal), Slashed(configured));

        Leave(request, name + "/CMakeCache.txt", CacheOf(request, generator));
        Leave(request, name + "/CMakeFiles/cmake.check_cache");
        Leave(request, name + "/CMakeFiles/TargetDirectories.txt", Slashed(Path.GetFullPath(name + "/CMakeFiles/out.dir", request.BuildDirectory)) + "\n");
        Leave(request, name + "/out", "made");

        if (generator == "Ninja")
        {
            Leave(
                request,
                name + "/build.ninja",
                $"rule make\n  command = make\nrule RERUN_CMAKE\n  command = cmake\nbuild out: make {from}\nbuild build.ninja: RERUN_CMAKE | CMakeCache.txt {read}\n");
        }
        else
        {
            Leave(request, name + "/CMakeFiles/out.dir/build.make", $"out: {from}\n\tmake\n.PHONY : out\n");
            Leave(request, name + "/CMakeFiles/out.dir/cmake_clean.cmake", "file(REMOVE_RECURSE\n  \"out\"\n)\n");
            Leave(request, name + "/CMakeFiles/Makefile.cmake", $"set(CMAKE_MAKEFILE_DEPENDS\n  \"CMakeCache.txt\"\n  \"{read}\"\n  )\n");
        }

        static string Slashed(string path) => path.Replace('\\', '/');
    }

    /// <summary><paramref name="path"/> as a ninja manifest spells it: with forward slashes, and each <c>$</c>, <c>:</c> and space escaped.</summary>
    private static string NinjaSpelt(string path)
        => path.Replace('\\', '/').Replace("$", "$$", StringComparison.Ordinal).Replace(":", "$:", StringComparison.Ordinal).Replace(" ", "$ ", StringComparison.Ordinal);

    /// <summary>
    /// What a build below reads in the build directory, and that a phase changes, has it run again: before the build phase
    /// where the configure changed it, and where the build did, that runs again. Where it ran in that phase too, what it
    /// made of the file and still stands goes, and it runs again, as its tool looked before the file was written; nothing
    /// else would run it again for that. Not where what it reads is written again as it was, or only what itself makes is,
    /// or what it does not read. Where it says nothing of what it reads, anything does, but what is the harness's and the
    /// tools' own records.
    /// </summary>
    [Theory]
    [InlineData("Unix Makefiles", "configure", "gen/config.h", false, 2)]
    [InlineData("Ninja", "configure", "gen/config.h", false, 2)]
    [InlineData("Unix Makefiles", "build", "gen/config.h", false, 3)]
    [InlineData("Ninja", "build", "gen/config.h", false, 3)]
    [InlineData("Ninja", "build", "gen/config.h", true, 3)]
    [InlineData("Unix Makefiles", "build", "gen/config.h", true, 3)]
    [InlineData("Ninja", "build", "gen/other.h", false, 0)]
    [InlineData("Ninja", "build", "one-prefix/src/one-build/out", false, 0)]
    [InlineData("Unix Makefiles", "build", "one-prefix/src/one-build/out", false, 0)]
    [InlineData("Xcode", "configure", "gen/other.h", false, 2)]
    [InlineData("Xcode", "build", "gen/other.h", false, 3)]
    [InlineData("Xcode", "build", ".ninja_log", false, 0)]
    [InlineData("Xcode", "build", ".ninja_deps", false, 0)]
    [InlineData("Xcode", "build", "CMakeFiles/other.h", false, 0)]
    public async Task ABuildBelow_IsRunAgainWhereWhatItReadsHereChanged(string generator, string phase, string written, bool ran, int phasesRun)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var stamp = Path.GetFullPath("one-prefix/src/one-stamp/one-build", request.BuildDirectory);
        var file = Path.GetFullPath(written, request.BuildDirectory);
        var dated = HoursFromNow(-9);
        string? content = null;

        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            File.SetLastWriteTimeUtc(path, dated = dated.AddSeconds(1));
        }

        void Running(string running)
        {
            if (running == phase && content is not null)
            {
                Write(file, content);
            }

            if (running == "build")
            {
                // As a build tool leaves what it has no more to make.
                File.SetLastWriteTimeUtc(Path.Combine(request.BuildDirectory, "bin", "app"), HoursFromNow(-9).Date);
            }

            if (running == "build" && File.Exists(Path.Combine(request.BuildDirectory, "CMakeCache.txt")) && (ran || !File.Exists(stamp)))
            {
                Write(stamp, "built again");

                // As its tool makes what is not there.
                if (!File.Exists(Path.GetFullPath("one-prefix/src/one-build/out", request.BuildDirectory)))
                {
                    Write(Path.GetFullPath("one-prefix/src/one-build/out", request.BuildDirectory), "made again");
                }
            }
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () => Running("build")) { Reads = [], Configuring = () => Running("configure") };

        async Task<(string? Clean, int Phases, bool Again)> BuildAsync()
        {
            var before = phases.Started.Count;

            Write(stamp, "built");

            return ((await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases))).RebuiltFromClean, phases.Started.Count - before, File.ReadAllText(stamp) == "built again");
        }

        await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));
        LeaveCache(request, "Unix Makefiles");
        LeaveProject(request, string.Empty, "one");
        LeaveBuild(request, "one-prefix/src/one-build", generator, Path.GetFullPath("gen/config.h", request.BuildDirectory), temp.Combine("none.txt"));
        File.SetLastWriteTimeUtc(Path.GetFullPath("one-prefix/src/one-build/out", request.BuildDirectory), HoursFromNow(-99));
        Write(file, "first");
        Assert.Equal((null, 2, ran), await BuildAsync());

        content = "second";
        Assert.Equal((null, Math.Max(phasesRun, 2), ran || phasesRun > 0), await BuildAsync());

        // Written again as it was, it changes nothing for one that says what it reads, where that is known.
        Assert.Equal((null, generator == "Xcode" ? Math.Max(phasesRun, 2) : 2, ran || (generator == "Xcode" && phasesRun > 0)), await BuildAsync());

        content = "third";
        Assert.Equal((null, Math.Max(phasesRun, 2), ran || phasesRun > 0), await BuildAsync());
    }

    /// <summary>
    /// What a build below reads in the build directory, and that a phase changes, has it run again though none of what the step
    /// that reads it made is there: a build below that has not run since the phase began is run again whatever it left, as
    /// nothing else would have its tool look at the file, and its tool makes what is not there as it runs. Only where it ran in
    /// that phase too is what it made of the file in doubt, and that only where it still stands. What is not there, with nothing
    /// changed, has nothing run it.
    /// </summary>
    [Theory]
    [InlineData("Unix Makefiles", "configure", 2)]
    [InlineData("Ninja", "configure", 2)]
    [InlineData("Unix Makefiles", "build", 3)]
    [InlineData("Ninja", "build", 3)]
    public async Task ABuildBelowThatHasNotRun_IsRunAgainWhereWhatItReadsHereChanged_ThoughWhatItMadeIsNotThere(string generator, string phase, int phasesRun)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var stamp = Path.GetFullPath("one-prefix/src/one-stamp/one-build", request.BuildDirectory);
        var file = Path.GetFullPath("gen/config.h", request.BuildDirectory);
        var made = Path.GetFullPath("one-prefix/src/one-build/out", request.BuildDirectory);
        var dated = HoursFromNow(-9);
        string? content = null;

        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            File.SetLastWriteTimeUtc(path, dated = dated.AddSeconds(3));
        }

        void Running(string running)
        {
            if (running == phase && content is not null)
            {
                Write(file, content);
            }

            if (running == "build")
            {
                // As a build tool leaves what it has no more to make.
                File.SetLastWriteTimeUtc(Path.Combine(request.BuildDirectory, "bin", "app"), HoursFromNow(-9).Date);

                // It runs only where the harness has it, its stamp gone: as its tool then makes what is not there.
                if (File.Exists(Path.Combine(request.BuildDirectory, "CMakeCache.txt")) && !File.Exists(stamp))
                {
                    Write(stamp, "built again");

                    if (!File.Exists(made))
                    {
                        Write(made, "made again");
                    }
                }
            }
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () => Running("build")) { Reads = [], Configuring = () => Running("configure") };

        async Task<(string? Clean, int Phases, bool Ran, bool Made)> BuildAsync()
        {
            var before = phases.Started.Count;

            Write(stamp, "built");

            var result = await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

            return (result.RebuiltFromClean, phases.Started.Count - before, File.Exists(stamp) && File.ReadAllText(stamp) == "built again", File.Exists(made));
        }

        await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));
        LeaveCache(request, "Unix Makefiles");
        LeaveProject(request, string.Empty, "one");
        LeaveBuild(request, "one-prefix/src/one-build", generator, file, temp.Combine("none.txt"));
        File.SetLastWriteTimeUtc(made, HoursFromNow(-99));
        Write(file, "first");
        Assert.Equal((null, 2, false, true), await BuildAsync());

        // What the step made is gone, as a clean of part of the build directory leaves it, and nothing changed: nothing runs it.
        File.Delete(made);
        Assert.Equal((null, 2, false, false), await BuildAsync());

        content = "second";
        Assert.Equal((null, phasesRun, true, true), await BuildAsync());
        Assert.Equal("made again", await File.ReadAllTextAsync(made, token));

        // Made of the file now, and nothing changed: it is not run again.
        content = null;
        Assert.Equal((null, 2, false, true), await BuildAsync());
    }

    /// <summary>
    /// A file that a step of a build below writes as it runs, and that none of its rules makes, as a script writes a version
    /// header where it is to say otherwise, its tool looked at before it ran anything: what it made of that before, and that
    /// still stands, goes, and it runs again, though it is dated earlier, so no build passes on what it was; and once that is
    /// made of it, nothing more is.
    /// </summary>
    [Theory]
    [InlineData("Ninja")]
    [InlineData("Unix Makefiles")]
    public async Task WhatABuildBelowMadeOfAFileThatItsOwnStepWrites_IsMadeAgain(string generator)
    {
        const string Below = "core-prefix/src/core-build";

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var said = temp.WriteFile(Path.Combine("core", "VERSION.txt"), "1");
        var version = Path.GetFullPath(Below + "/version.h", request.BuildDirectory);
        var output = Path.GetFullPath(Below + "/out", request.BuildDirectory);
        var stamp = Path.GetFullPath("core-prefix/src/core-stamp/core-build", request.BuildDirectory);
        var dated = HoursFromNow(-9);
        var runs = false;

        void Write(string path, string text)
        {
            File.WriteAllText(path, text);
            File.SetLastWriteTimeUtc(path, dated = dated.AddSeconds(3));
        }

        void Building()
        {
            // As ExternalProject runs the build below where what says it is built is gone: its tool makes what is not there
            // of the header as it found it, and then a step of its own writes the header where that is to say otherwise.
            if (!runs || File.Exists(stamp))
            {
                return;
            }

            if (!File.Exists(output))
            {
                Write(output, $"made of {File.ReadAllText(version)}");
            }

            if (File.ReadAllText(version) != File.ReadAllText(said))
            {
                Write(version, File.ReadAllText(said));
            }

            Write(stamp, string.Empty);
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: Building) { Reads = [] };

        async Task<(string? Clean, int Phases)> BuildAsync()
        {
            var before = phases.Started.Count;

            return ((await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases))).RebuiltFromClean, phases.Started.Count - before);
        }

        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveProject(request, string.Empty, "core", source: temp.Combine("core"));
        LeaveBuild(request, Below, generator, version, temp.Combine("none.txt"));
        Write(version, "1");
        Write(output, "made of 1");
        runs = true;
        Assert.Equal((null, 2), await BuildAsync());

        temp.WriteFile(Path.Combine("core", "VERSION.txt"), "2");
        Assert.Equal((null, 3), await BuildAsync());
        Assert.Equal(("2", "made of 2", true), (await File.ReadAllTextAsync(version, token), await File.ReadAllTextAsync(output, token), File.Exists(stamp)));

        Assert.Equal((null, 2), await BuildAsync());
        Assert.Equal("made of 2", await File.ReadAllTextAsync(output, token));
    }

    /// <summary>
    /// What a build that was stopped changed has a build below that reads it run again by the next, before its own phases;
    /// and where that ran in the build that was stopped, what it made of the file and left goes too, as its tool can have
    /// looked before the file was written.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatABuildThatWasStoppedChanged_HasABuildBelowRunAgain(bool ran)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var stamp = Path.GetFullPath("one-prefix/src/one-stamp/one-build", request.BuildDirectory);
        var stops = false;

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () =>
        {
            if (stops)
            {
                stops = false;
                Leave(request, "gen/config.h", "second");

                if (ran)
                {
                    File.SetLastWriteTimeUtc(stamp, HoursFromNow(-1));
                }

                throw new IOException("stopped");
            }
        })
        {
            Reads = [],
        };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveProject(request, string.Empty, "one");
        LeaveBuild(request, "one-prefix/src/one-build", "Unix Makefiles", Path.GetFullPath("gen/config.h", request.BuildDirectory), temp.Combine("none.txt"));
        File.SetLastWriteTimeUtc(Path.GetFullPath("one-prefix/src/one-build/out", request.BuildDirectory), HoursFromNow(-99));
        Leave(request, "gen/config.h", "first");
        File.SetLastWriteTimeUtc(Path.GetFullPath("gen/config.h", request.BuildDirectory), HoursFromNow(-1));
        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.True(File.Exists(stamp));

        stops = true;
        await Assert.ThrowsAsync<IOException>(BuildAsync);
        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.Equal((false, !ran), (File.Exists(stamp), File.Exists(Path.GetFullPath("one-prefix/src/one-build/out", request.BuildDirectory))));
        Assert.Contains(
            $"{Leg}: building again what ExternalProject built, because 'build/{request.Variant.DirectoryName}/gen/config.h' is not as it was, and nothing else has it look",
            factory.StandardOutput.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A build below that says nothing of what it reads is run again for what a build phase changed, and what it can be made
    /// of changes as that runs again: where nothing says that it ran since, as what says so keeps its date, the build starts
    /// from clean, and says why: of that one, though the leg's own says nothing either.
    /// </summary>
    [Fact]
    public async Task ABuildBelowThatSaysNothing_IsRunAgainOnce_AndThenItStartsFromClean()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var stamp = Path.GetFullPath("one-prefix/src/one-stamp/one-build", request.BuildDirectory);
        var dated = HoursFromNow(-9);
        var changes = false;
        var runs = 0;

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () =>
        {
            // As a build tool leaves what it has no more to make.
            File.SetLastWriteTimeUtc(Path.Combine(request.BuildDirectory, "bin", "app"), dated);

            if (changes)
            {
                Assert.InRange(++runs, 1, 5);
                Leave(request, "gen/other.h");
                File.SetLastWriteTimeUtc(Path.Combine(request.BuildDirectory, "gen", "other.h"), dated.AddSeconds(runs));
                Leave(request, "one-prefix/src/one-stamp/one-build");
                File.SetLastWriteTimeUtc(stamp, dated);
            }
        })
        {
            Reads = [],
        };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        await BuildAsync();
        LeaveCache(request, "Xcode");
        LeaveProject(request, string.Empty, "one");
        LeaveBuild(request, "one-prefix/src/one-build", "Xcode", temp.Combine("none.txt"), temp.Combine("none.txt"));
        File.SetLastWriteTimeUtc(stamp, dated);
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        changes = true;

        var result = await BuildAsync();

        Assert.Equal(
            (LegVerdict.Passed, "a build that does not say what it reads: the one in 'one-prefix/src/one-build' was run again, and what it can be "
                + "made of has changed once more"),
            (result.Verdict.Verdict, result.RebuiltFromClean));
        Assert.Equal(3, runs);
    }

    /// <summary>
    /// What changed as the configure ran, and had a build below run again, can change once more as that is: it is not made
    /// of the same by then, but the build phase has run only once, and runs again. So it is of what one can be made of that
    /// says nothing of what it reads.
    /// </summary>
    [Theory]
    [InlineData("Unix Makefiles")]
    [InlineData("Xcode")]
    public async Task WhatTheConfigureHadABuildBelowRunAgainFor_CanChangeOnceMore(string generator)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var read = Path.GetFullPath("gen/x.h", request.BuildDirectory);
        var stamp = Path.GetFullPath("one-prefix/src/one-stamp/one-build", request.BuildDirectory);
        var dated = HoursFromNow(-9);
        var run = -1;

        void Write(string path, int hours)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, $"{run}");
            File.SetLastWriteTimeUtc(path, dated.AddHours(hours));
        }

        void Building()
        {
            // As a build tool leaves what it has no more to make.
            File.SetLastWriteTimeUtc(Path.Combine(request.BuildDirectory, "bin", "app"), dated);

            if (run < 0)
            {
                return;
            }

            Assert.InRange(++run, 1, 5);

            if (run == 1)
            {
                Write(read, 2);
            }

            // What says that it is built is as it was at first, with the date it had then, as what keeps one leaves it.
            if (!File.Exists(stamp) && run == 1)
            {
                File.WriteAllText(stamp, string.Empty);
                File.SetLastWriteTimeUtc(stamp, dated);
            }
            else if (!File.Exists(stamp))
            {
                Write(stamp, 3);
            }
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: Building)
        {
            Reads = [],
            Configuring = () =>
            {
                if (run == 0)
                {
                    Write(read, 1);
                }
            },
        };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveProject(request, string.Empty, "one");
        LeaveBuild(request, "one-prefix/src/one-build", generator, read, temp.Combine("none.txt"));
        File.SetLastWriteTimeUtc(Path.GetFullPath("one-prefix/src/one-build/out", request.BuildDirectory), HoursFromNow(-99));
        Write(read, 0);
        File.SetLastWriteTimeUtc(stamp, dated);
        Assert.Null((await BuildAsync()).RebuiltFromClean);
        run = 0;

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.Equal((2, "2"), (run, await File.ReadAllTextAsync(stamp, token)));
    }

    /// <summary>
    /// What a build removes to have it made again has changed for a build below that reads it, once it is made otherwise: as
    /// anything else has that the leg's own build makes, as nothing else has that build look.
    /// </summary>
    [Fact]
    public async Task WhatIsMadeAgain_HasABuildBelowThatReadsItRunAgain()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var stamp = Path.GetFullPath("one-prefix/src/one-stamp/one-build", request.BuildDirectory);
        var generated = Path.GetFullPath("gen/config.h", request.BuildDirectory);
        var builds = false;

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () =>
        {
            foreach (var file in new[] { generated, stamp }.Where(file => builds && !File.Exists(file)))
            {
                File.WriteAllText(file, "made again");
            }
        })
        {
            Reads = [],
        };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        await EditAsync(temp, "src/app.cpp", "#include \"found.h\"\n", HoursFromNow(-1), token);
        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveProject(request, string.Empty, "one");
        LeaveBuild(request, "one-prefix/src/one-build", "Unix Makefiles", generated, temp.Combine("none.txt"));
        File.SetLastWriteTimeUtc(Path.GetFullPath("one-prefix/src/one-build/out", request.BuildDirectory), HoursFromNow(-99));

        // As what a command makes that says what it read.
        Assert.Equal(generated, LeaveCompile(request, "Unix Makefiles", "gen/config.h", "src/app.cpp", string.Empty));
        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.Equal((true, string.Empty), (File.Exists(generated), File.ReadAllText(stamp)));

        builds = true;
        temp.WriteFile(Path.Combine("src", "found.h"));

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.Equal(("made again", "made again"), (File.ReadAllText(generated), File.ReadAllText(stamp)));
    }

    /// <summary>
    /// A build below whose configure read what a phase changed is configured as from nothing, unless it was configured
    /// since that began, and run. What the leg's own configure read is its own to see to, and one that nothing is known to
    /// configure again is left to what does.
    /// </summary>
    [Theory]
    [InlineData("Unix Makefiles", true, "", true)]
    [InlineData("Ninja", true, "", true)]
    [InlineData("Ninja", true, "run", true)]
    [InlineData("Ninja", true, "configured", true)]
    [InlineData("Ninja", true, "configured and run", false)]
    [InlineData("Ninja", false, "", false)]
    public async Task ABuildBelow_IsConfiguredAsFromNothingWhereWhatThatReadHereChanged(string generator, bool project, string since, bool again)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var name = project ? "one-prefix/src/one-build" : "one";
        var chain = Path.Combine(request.BuildDirectory, "chain.cmake");
        string? content = null;
        string Built(string file) => Path.GetFullPath(file, request.BuildDirectory);

        var phases = new ConfiguringRunner("GNU", "13.2.0")
        {
            Reads = [],
            Configuring = () =>
            {
                if (content is not null)
                {
                    File.WriteAllText(chain, content);

                    foreach (var (step, file) in new[] { ("configured", name + "/CMakeFiles/cmake.check_cache"), ("run", "one-prefix/src/one-stamp/one-build") })
                    {
                        if (since.Contains(step, StringComparison.Ordinal))
                        {
                            File.SetLastWriteTimeUtc(Built(file), HoursFromNow(-1));
                        }
                    }
                }
            },
        };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        await BuildAsync();
        LeaveCache(request, generator);
        LeaveRules(request, generator, ["none"]);
        LeaveBuild(request, name, generator, temp.Combine("none.txt"), chain);
        File.SetLastWriteTimeUtc(Built(name + "/CMakeFiles/cmake.check_cache"), HoursFromNow(-99));
        LeaveProject(request, string.Empty, project ? "one" : "other");
        Leave(request, "one-prefix/src/one-stamp/one-build");
        Leave(request, "chain.cmake", "first");
        File.SetLastWriteTimeUtc(chain, HoursFromNow(-2));
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        content = "second";

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.Equal(!again, File.Exists(Built(name + "/CMakeCache.txt")));
        Assert.Equal(!again, File.Exists(Built("one-prefix/src/one-stamp/one-build")));

        if (project)
        {
            Assert.Equal(!again, File.Exists(Built("one-prefix/src/one-stamp/one-configure")));
        }
    }

    /// <summary>
    /// A file that a build phase changed and that no rule makes, as a header that is installed, has what was made of it
    /// before that phase made again by another: as ninja takes it for what it was as it started. What was made as it ran is
    /// of it or not as from clean; what a rule makes later its tool sees to, and what the configure does too. Written again
    /// as it was, it changes nothing, but only once a build that finished has said what that is, and where nothing else has
    /// written it since, as what reads it can have been made of that. What was made of it that is a link to nothing is there,
    /// and goes as itself (red where a look that follows the link picks what the removal takes, <see cref="BuildService"/>'s
    /// OutdatedSinceAsync).
    /// </summary>
    [Theory]
    [InlineData("Unix Makefiles", false, false)]
    [InlineData("Ninja", false, false)]
    [InlineData("Ninja", false, true)]
    [InlineData("Ninja", true, false)]
    public async Task WhatWasMadeOfAFileThatABuildChanged_IsMadeAgain(string generator, bool rule, bool dangling)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var installed = Path.Combine(request.BuildDirectory, "inst", "x.h");
        var output = rule ? Path.Combine(request.BuildDirectory, "out") : Path.Combine(request.BuildDirectory, "obj", "app.o");
        var dated = HoursFromNow(-9);
        string? content = null;
        var compiles = false;
        var exitCode = 0;
        Action configuring = () => { };

        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            File.SetLastWriteTimeUtc(path, dated = dated.AddMinutes(1));
        }

        void Configuring()
        {
            LeaveCache(request, generator);
            configuring();
        }

        void Building()
        {
            if (content is not null)
            {
                Write(installed, content);
            }

            if (compiles || (File.Exists(installed) && !File.Exists(output)))
            {
                Write(output, "made again");
            }
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: Building) { Reads = [], Configuring = Configuring };
        var header = installed.Replace('\\', '/');

        async Task<(string? Clean, int Phases, bool Again)> BuildAsync(IFileSystem? fileSystem = null)
        {
            var before = phases.Started.Count;

            if (File.Exists(output))
            {
                Write(output, "made");
            }

            var result = await BuildOnceAsync(
                factory,
                request,
                token,
                Service(
                    factory,
                    exitCode: 0,
                    phases: exitCode == 0 ? phases : new ScriptedPhases(Configuring, Building, exitCode),
                    dependencies: new RecordingRunner(Compiled(request, "app.o", "src/app.cpp") + (rule ? string.Empty : $"    {header}\n")),
                    fileSystem: fileSystem));

            return (result.RebuiltFromClean, phases.Started.Count - before, File.Exists(output) && File.ReadAllText(output) == "made again");
        }

        await BuildAsync();
        LeaveCache(request, generator);

        if (rule)
        {
            LeaveBuild(request, ".", generator, installed, temp.Combine("none.txt"));
        }
        else
        {
            LeaveCompile(request, generator, "app.o", "src/app.cpp", string.Empty, reads: installed);
        }

        Write(installed, "first");
        Assert.Equal((null, 2, false), await BuildAsync());

        // What was made of it, as the build sees it where the row says: no file, and a link at the name.
        content = "second";
        Assert.Equal((null, 3, true), await BuildAsync(dangling ? new LinkToNothingAt(factory.FileSystem, output) : null));
        Assert.Contains(
            $"{Leg}: making 1 output(s) again that a build tool can miss, '{(rule ? "out" : "obj/app.o")}' among them: "
            + $"'build/{request.Variant.DirectoryName}/inst/x.h' is not as it was, which it may be made otherwise by",
            factory.StandardOutput.ToString(),
            StringComparison.Ordinal);
        Assert.Equal((null, 2, false), await BuildAsync());

        // Made as the phase ran.
        (content, compiles) = ("third", true);
        Assert.Equal((null, 2, true), await BuildAsync());

        // One that did not finish can have made something of what it wrote, though that is as it was again.
        (content, compiles, exitCode) = ("fourth", false, 1);
        await BuildAsync();
        (content, exitCode) = ("third", 0);
        Assert.Equal((null, 3, true), await BuildAsync());
        Assert.Equal((null, 2, false), await BuildAsync());

        // Something else writes it, and its tool makes of that what is there: what it was before says nothing then.
        content = null;
        Write(installed, "other");
        Assert.Equal((null, 2, false), await BuildAsync());
        content = "third";
        Assert.Equal((null, 3, true), await BuildAsync());
        Assert.Equal((null, 2, false), await BuildAsync());

        // So does its own configure, of what it writes later than that.
        content = null;
        configuring = () => Write(installed, "fifth");
        Assert.Equal((null, 2, false), await BuildAsync());
        configuring = () => { };
        content = "third";
        Assert.Equal((null, 3, true), await BuildAsync());
    }

    /// <summary>
    /// A file that no rule makes, as a header that is installed, written back as it was with the date it had by the build after
    /// one that did not finish: what was made of it is made again. The one that did not finish can have made of what it wrote in
    /// between, at that same date, so what the build before it said the file was says nothing here: only a build that ran all
    /// its phases says what a file written again is.
    /// </summary>
    [Fact]
    public async Task AFileWrittenBackAsItWas_AfterABuildThatDidNotFinish_HasWhatIsMadeOfItMadeAgain()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var installed = Path.Combine(request.BuildDirectory, "inst", "x.h");
        var output = Path.Combine(request.BuildDirectory, "obj", "app.o");
        var dated = HoursFromNow(-9);

        // The header is written at one date whatever it holds, as a tool that keeps a file's date writes it: then only what it
        // holds tells one writing of it from another.
        var installedAt = HoursFromNow(-12);
        string? content = null;
        var compiles = false;
        var exitCode = 0;

        void Write(string path, string text, DateTime at)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            File.SetLastWriteTimeUtc(path, at);
        }

        void Configuring() => LeaveCache(request);

        void Building()
        {
            if (content is not null)
            {
                Write(installed, content, installedAt);
            }

            if (compiles || (File.Exists(installed) && !File.Exists(output)))
            {
                Write(output, "made again", dated = dated.AddMinutes(1));
            }
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: Building) { Reads = [], Configuring = Configuring };

        async Task<(string? Clean, int Phases, bool Again)> BuildAsync()
        {
            var before = phases.Started.Count;

            if (File.Exists(output))
            {
                Write(output, "made", dated = dated.AddMinutes(1));
            }

            var result = await BuildOnceAsync(
                factory,
                request,
                token,
                Service(
                    factory,
                    exitCode: 0,
                    phases: exitCode == 0 ? phases : new ScriptedPhases(Configuring, Building, exitCode),
                    dependencies: new RecordingRunner(Compiled(request, "app.o", "src/app.cpp") + $"    {installed.Replace('\\', '/')}\n")));

            return (result.RebuiltFromClean, phases.Started.Count - before, File.Exists(output) && File.ReadAllText(output) == "made again");
        }

        await BuildAsync();
        LeaveCache(request);
        LeaveCompile(request, "Ninja", "app.o", "src/app.cpp", string.Empty, reads: installed);

        Write(installed, "first", installedAt);
        Assert.Equal((null, 2, false), await BuildAsync());

        content = "second";
        Assert.Equal((null, 3, true), await BuildAsync());
        Assert.Contains(
            $"{Leg}: making 1 output(s) again that a build tool can miss, 'obj/app.o' among them: "
            + $"'build/{request.Variant.DirectoryName}/inst/x.h' is not as it was, which it may be made otherwise by",
            factory.StandardOutput.ToString(),
            StringComparison.Ordinal);

        // What the one that did not finish made of what it wrote is not what the build before it said the file was.
        (content, compiles, exitCode) = ("fourth", true, 1);
        await BuildAsync();
        (content, compiles, exitCode) = ("second", false, 0);
        Assert.Equal((null, 3, true), await BuildAsync());
        Assert.Equal((null, 2, false), await BuildAsync());
    }

    /// <summary>
    /// What a build removed to have it made again is something else once it is: a build below that reads it, and was not
    /// run since, is run again then, and not while it is yet to be made.
    /// </summary>
    [Fact]
    public async Task WhatWasRemovedAndMadeAgain_HasABuildBelowThatReadsItRunAgain()
    {
        const string Below = "one-prefix/src/one-build";

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var made = Path.Combine(request.BuildDirectory, "obj", "app.o");
        var stamp = Path.Combine(request.BuildDirectory, "one-prefix", "src", "one-stamp", "one-build");
        var stood = new List<bool>();

        void Building()
        {
            stood.Add(File.Exists(stamp));

            if (Directory.Exists(Path.GetDirectoryName(made)) && !File.Exists(made))
            {
                File.WriteAllText(made, "made again");
            }
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: Building) { Reads = [] };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        await EditAsync(temp, "src/app.cpp", "#include \"config.h\"\n", HoursFromNow(-1), token);
        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveRules(request, "Unix Makefiles", ["none"]);
        LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", string.Empty);
        LeaveBuild(request, Below, "Unix Makefiles", made, temp.Combine("none.cmake"));
        LeaveProject(request, string.Empty, "one");
        Assert.Null((await BuildAsync()).RebuiltFromClean);
        stood.Clear();

        temp.WriteFile(Path.Combine("src", "config.h"));

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.Equal("made again", await File.ReadAllTextAsync(made, token));
        Assert.Equal([true, false], stood);
    }

    /// <summary>
    /// All that a build tool asks is whether a file is dated later than what was made of it, some by whole seconds. So where
    /// one comes with a date no later, whatever wrote it, what stands of what is made of it goes, and is made again: what
    /// the configure wrote, as a copy with the date of what it is of; what a rule did, as one that unpacks an archive; and
    /// in a build below that was not run since. One that was run since, and left what it made of the file, goes whatever
    /// its date, as that tool looked before the file was written.
    /// </summary>
    [Theory]
    [InlineData("configure", 3, false)]
    [InlineData("configure", 2, true)]
    [InlineData("configure", -3600, true)]
    [InlineData("rule", 3, false)]
    [InlineData("rule", 2, true)]
    [InlineData("below", 3, false)]
    [InlineData("below", 2, true)]
    [InlineData("run", 3, true)]
    [InlineData("run", 2, true)]
    public async Task WhatComesWithAnEarlierDate_HasWhatIsMadeOfItMadeAgain(string how, int later, bool again)
    {
        const string Below = "one-prefix/src/one-build";

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var read = Path.Combine(request.BuildDirectory, "gen", "x.h");
        var stamp = Path.Combine(request.BuildDirectory, "one-prefix", "src", "one-stamp", "one-build");
        var made = HoursFromNow(-2);
        var changes = false;

        void Running(string phase)
        {
            if (changes && phase == (how is "configure" or "below" ? "configure" : "build"))
            {
                changes = false;
                File.WriteAllText(read, "second");
                File.SetLastWriteTimeUtc(read, made.AddSeconds(later));

                if (how == "run")
                {
                    File.SetLastWriteTimeUtc(stamp, HoursFromNow(-1));
                }
            }
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () => Running("build")) { Reads = [], Configuring = () => Running("configure") };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveRules(request, "Unix Makefiles", [how == "rule" ? "gen/x.h" : "none"]);
        Leave(request, "gen/x.h", "first");
        File.SetLastWriteTimeUtc(read, HoursFromNow(-9));

        var output = Path.GetFullPath(Below + "/out", request.BuildDirectory);

        if (how is "below" or "run")
        {
            LeaveBuild(request, Below, "Unix Makefiles", read, temp.Combine("none.cmake"));
            LeaveProject(request, string.Empty, "one");
        }
        else
        {
            output = LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", string.Empty, reads: read);
        }

        File.SetLastWriteTimeUtc(output, made);
        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.True(File.Exists(output));

        changes = true;

        var before = phases.Started.Count;

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.Equal((!again, again && how is "rule" or "run" ? 3 : 2), (File.Exists(output), phases.Started.Count - before));

        if (how is "below" or "run")
        {
            Assert.Equal(how == "run" && !again, File.Exists(stamp));
        }
    }

    /// <summary>
    /// What a build phase changes, and a rule makes later than what is made of it, is its tool's to see to, and so is what
    /// its own configure read: nothing made of either goes, and nothing is kept of what it holds. Any other file has what is
    /// made of it made again, however late it is dated. What was made outside its directory, where it is there, starts it
    /// from clean, as it would not be made again. What is not there does not stand, so what else is made of the file, and
    /// was once it changed, does not go for it; nor is it to be made again beside what does. What a file that cannot be read
    /// holds is never what it held, so what is made of it is made again each time.
    /// </summary>
    [Theory]
    [InlineData("made", 2)]
    [InlineData("configured", 2)]
    [InlineData("outside", 4)]
    [InlineData("gone", 2)]
    [InlineData("beside", 3)]
    [InlineData("later", 3)]
    [InlineData("unread", 3)]
    public async Task WhatABuildPhaseChanged_IsItsToolsToSeeTo_OrIsWhatSomethingIsMadeOf(string how, int phasesRun)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var changed = Path.Combine(request.BuildDirectory, "gen", "x.h");
        var output = Path.GetFullPath(
            how switch { "made" or "beside" => "out", "configured" => "build.ninja", "unread" or "later" => "obj/app.o", _ => "../elsewhere/app.o" },
            request.BuildDirectory);
        var dated = HoursFromNow(how == "later" ? 1 : -9);
        var changes = false;

        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            File.SetLastWriteTimeUtc(path, dated = dated.AddSeconds(1));
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () =>
        {
            if (!changes)
            {
                return;
            }

            Write(changed, "second");

            if (how == "gone")
            {
                Write(Path.Combine(request.BuildDirectory, "obj", "other.o"), "of the second");
            }
            else if (how is "beside" or "later" or "unread" && !File.Exists(output))
            {
                Write(output, "made again");
            }
        })
        {
            Reads = [],
        };

        async Task<(string? Clean, int Phases)> BuildAsync()
        {
            var before = phases.Started.Count;
            var result = await BuildOnceAsync(
                factory,
                request,
                token,
                Service(
                    factory,
                    exitCode: 0,
                    phases: phases,
                    dependencies: new RecordingRunner(Compiled(request, "app.o", "src/app.cpp")),
                    fileSystem: how == "unread" ? new UnreadableInput(factory.FileSystem, "gen/x.h") : null));

            return (result.RebuiltFromClean, phases.Started.Count - before);
        }

        await BuildAsync();

        if (how is "made" or "beside" or "configured")
        {
            LeaveCache(request);
            Write(
                Path.Combine(request.BuildDirectory, NinjaDependencyCheck.ManifestFileName),
                how switch
                {
                    "made" => "rule make\n  command = make\nbuild gen/x.h: make in\nbuild out: make gen/x.h\n",
                    "beside" => "rule make\n  command = make\nbuild out ../elsewhere/none: make gen/x.h\n",
                    _ => "rule RERUN_CMAKE\n  command = cmake\nbuild build.ninja: RERUN_CMAKE gen/x.h\n",
                });
            Leave(request, "out");
            File.SetLastWriteTimeUtc(Path.Combine(request.BuildDirectory, "out"), HoursFromNow(-99));
        }
        else
        {
            LeaveCache(request, "Unix Makefiles");
            Assert.Equal(output, LeaveCompile(request, "Unix Makefiles", Path.GetRelativePath(request.BuildDirectory, output).Replace('\\', '/'), "src/app.cpp", string.Empty, reads: changed));
        }

        if (how == "gone")
        {
            LeaveCompile(request, "Unix Makefiles", "obj/other.o", "src/app.cpp", string.Empty, target: "other", reads: changed);
            File.Delete(output);
        }

        Write(changed, "first");
        Assert.Equal((null, 2), await BuildAsync());

        changes = true;

        Assert.Equal(
            (how == "outside" ? NotMadeAgain($"'build/{request.Variant.DirectoryName}/gen/x.h' is not as it was", "../elsewhere/app.o") : null, phasesRun),
            await BuildAsync());
        Assert.Equal(how != "gone", File.Exists(output));
        Assert.Equal((null, how == "unread" ? 3 : 2), await BuildAsync());

        string[] kept = how is "gone" or "beside" or "later" ? [changed] : [];

        Assert.Equal(kept, BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Unsaid.Keys);
    }

    /// <summary>
    /// What a file holds that a build phase wrote, and no rule makes, is kept for the next build, by its hash, with the date
    /// it has then: none of one that is gone, as nothing is made of that, and what came back can be read by what was not.
    /// </summary>
    [Fact]
    public async Task WhatAFileThatAPhaseWroteHolds_IsKept_AndNotThatItIsGone()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var written = Path.Combine(request.BuildDirectory, "gen", "x.h");
        var output = Path.Combine(request.BuildDirectory, "obj", "app.o");
        Action building = () => { };

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () =>
        {
            building();

            if (Directory.Exists(Path.GetDirectoryName(output)) && !File.Exists(output))
            {
                File.WriteAllText(output, "made again");
            }
        })
        {
            Reads = [],
        };

        async Task<IReadOnlyDictionary<string, HeldContent>> UnsaidAfterBuildAsync()
        {
            Assert.Null((await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases))).RebuiltFromClean);

            return BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Unsaid;
        }

        Assert.Empty(await UnsaidAfterBuildAsync());
        LeaveCache(request, "Unix Makefiles");
        LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", string.Empty, reads: written);
        Leave(request, "gen/x.h", "first");
        File.SetLastWriteTimeUtc(written, HoursFromNow(-1));
        Assert.Empty(await UnsaidAfterBuildAsync());

        building = () => File.WriteAllText(written, "second");

        var kept = await UnsaidAfterBuildAsync();

        Assert.Equal(
            (written, FileContentHash.Of("second"u8), File.GetLastWriteTimeUtc(written)),
            Assert.Single(kept) is var (file, held) ? (file, held.Hash, held.LastWriteTimeUtc) : default);

        building = () => { };
        Assert.Equal(kept, await UnsaidAfterBuildAsync());

        building = () => File.Delete(written);
        File.WriteAllText(output, "made");
        Assert.Empty(await UnsaidAfterBuildAsync());
        Assert.Equal("made again", await File.ReadAllTextAsync(output, token));
    }

    /// <summary>
    /// What is kept of a file that a phase wrote, and that no rule makes, goes once the file is gone, though that was between
    /// two builds, and once nothing reads it: nothing is made of either, and one that comes back can be read by what was
    /// not, so the record grows with what is there, never with the builds.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatIsKeptOfAFileThatAPhaseWrote_GoesOnceItIsGone_OrNothingReadsIt(bool gone)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var written = Path.Combine(request.BuildDirectory, "gen", "x.h");
        var output = Path.Combine(request.BuildDirectory, "obj", "app.o");
        var writes = false;

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () =>
        {
            if (writes)
            {
                File.WriteAllText(written, "second");
            }

            if (Directory.Exists(Path.GetDirectoryName(output)) && !File.Exists(output))
            {
                File.WriteAllText(output, "made again");
            }
        })
        {
            Reads = [],
        };

        async Task<IReadOnlyList<string>> UnsaidAfterBuildAsync()
        {
            Assert.Null((await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases))).RebuiltFromClean);

            return [.. BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Unsaid.Keys];
        }

        Assert.Empty(await UnsaidAfterBuildAsync());
        LeaveCache(request, "Unix Makefiles");
        LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", string.Empty, reads: written);
        Leave(request, "gen/x.h", "first");
        File.SetLastWriteTimeUtc(written, HoursFromNow(-1));
        writes = true;
        Assert.Equal([written], await UnsaidAfterBuildAsync());

        writes = false;

        if (gone)
        {
            File.Delete(written);
        }
        else
        {
            LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", string.Empty);
        }

        Assert.Empty(await UnsaidAfterBuildAsync());
    }

    /// <summary>
    /// A file of the build directory that a phase writes otherwise, but with the date it had, as an archive whose entries
    /// keep theirs unpacks it, is not as it was where its length is not, or what it holds, where a step reads it: what is
    /// made of it is made again, whether a rule makes it or none does. One written again as it was changes nothing, and one
    /// that cannot be read is told by its length.
    /// </summary>
    [Theory]
    [InlineData("gen/value.h", "#define VALUE 2\n", false, true)]
    [InlineData("inst/value.h", "#define VALUE 2\n", false, true)]
    [InlineData("gen/value.h", "#define VALUE 1\n", false, false)]
    [InlineData("gen/value.h", "#define VALUE 22\n", true, true)]
    public async Task AFileWrittenOtherwiseWithTheDateItHad_HasWhatIsMadeOfItMadeAgain(string name, string content, bool unreadable, bool again)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var value = Path.GetFullPath(name, request.BuildDirectory);
        var output = Path.Combine(request.BuildDirectory, "obj", "app.o");
        var dated = HoursFromNow(-9);
        var unpacks = false;

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () =>
        {
            if (unpacks)
            {
                unpacks = false;
                File.WriteAllText(value, content);
                File.SetLastWriteTimeUtc(value, dated);
            }

            if (Directory.Exists(Path.GetDirectoryName(output)) && !File.Exists(output))
            {
                File.WriteAllText(output, "made again");
            }
        })
        {
            Reads = [],
        };

        async Task<(string? Clean, int Phases)> BuildAsync()
        {
            var before = phases.Started.Count;
            var result = await BuildOnceAsync(
                factory,
                request,
                token,
                Service(factory, exitCode: 0, phases: phases, fileSystem: unreadable ? new UnreadableInput(factory.FileSystem, name) : null));

            return (result.RebuiltFromClean, phases.Started.Count - before);
        }

        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveRules(request, "Unix Makefiles", [name.StartsWith("gen/", StringComparison.Ordinal) ? name : "none"]);
        LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", string.Empty, reads: value);
        Leave(request, name, "#define VALUE 1\n");
        File.SetLastWriteTimeUtc(value, dated);
        Assert.Equal((null, 2), await BuildAsync());

        unpacks = true;
        Assert.Equal((null, again ? 3 : 2), await BuildAsync());
        Assert.Equal(again ? "made again" : "of an earlier build", await File.ReadAllTextAsync(output, token));
        Assert.Equal((null, 2), await BuildAsync());
    }

    /// <summary>
    /// A step made of many files that changed, and that makes many outputs, is judged once: whether what it makes stands,
    /// and each output in doubt once, however many of what it is made of changed, so the work grows with what is there and
    /// never with a step's inputs times its outputs - as where a command copies each file that an archive unpacks, and the
    /// archive comes with entries of another, earlier date.
    /// </summary>
    [Fact]
    public async Task AStepOfManyChangedFilesAndManyOutputs_IsJudgedOnce()
    {
        const int Files = 400;

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var inputs = Enumerable.Range(0, Files).Select(at => $"data/f{at}.txt").ToList();
        var outputs = Enumerable.Range(0, Files).Select(at => $"copies/f{at}.txt").ToList();
        var unpacked = HoursFromNow(-8);
        var unpacks = false;
        var counting = new CountingKinds(factory.FileSystem);

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () =>
        {
            foreach (var input in unpacks ? inputs : [])
            {
                File.SetLastWriteTimeUtc(Path.Combine(request.BuildDirectory, input), unpacked);
            }

            unpacks = false;
        })
        {
            Reads = [],
        };

        Task<BuildResult> BuildAsync(IFileSystem? fileSystem = null)
            => BuildOnceAsync(
                factory,
                request,
                token,
                Service(factory, exitCode: 0, dependencies: new RecordingRunner(Compiled(request, "app.o", "src/app.cpp")), phases: phases, fileSystem: fileSystem));

        await BuildAsync();
        LeaveCache(request);
        Leave(
            request,
            NinjaDependencyCheck.ManifestFileName,
            $"rule make\n  command = make\nbuild {string.Join(' ', inputs)}: make data.tar\nbuild {string.Join(' ', outputs)}: make {string.Join(' ', inputs)}\n");

        foreach (var (file, hours) in inputs.Select(input => (input, -9.0)).Concat(outputs.Select(output => (output, -1.0))))
        {
            Leave(request, file, "held");
            File.SetLastWriteTimeUtc(Path.Combine(request.BuildDirectory, file), HoursFromNow(hours));
        }

        Assert.Null((await BuildAsync()).RebuiltFromClean);

        unpacks = true;
        Assert.Null((await BuildAsync(counting)).RebuiltFromClean);
        Assert.DoesNotContain(outputs, output => File.Exists(Path.Combine(request.BuildDirectory, output)));
        Assert.Contains($"{Leg}: making {Files} output(s) again that a build tool can miss, 'copies/f0.txt' among them: ", factory.StandardOutput.ToString(), StringComparison.Ordinal);

        // Each output in doubt asks what is on the way to it once: asked for each of what its step is made of too, that was
        // the files times the outputs times the way, well past this.
        Assert.InRange(counting.Kinds, 1, 100_000);
    }

    /// <summary>
    /// A file system that counts how often it is asked what is at a path, or to hold a directory: the look for a link on the
    /// way to a path holds the place's root once and passes down from it.
    /// </summary>
    private sealed class CountingKinds(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        private int _kinds;

        /// <summary>How often it was asked.</summary>
        public int Kinds => _kinds;

        public override PathKind KindOf(string path)
        {
            Interlocked.Increment(ref _kinds);

            return base.KindOf(path);
        }

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            Interlocked.Increment(ref _kinds);

            return base.Hold(anchor, directory, make, asked);
        }
    }

    /// <summary>
    /// What was last made of a file says what it has to be as it was for: where its readers were made of something else
    /// since, as its configure wrote that and its tool saw it, or as none read it when a phase wrote that, what it was
    /// before is another, and what was made of that something else is made again.
    /// </summary>
    [Theory]
    [InlineData("configured")]
    [InlineData("not read")]
    public async Task WhatWasMadeOfSomethingElseSince_IsMadeAgain_ThoughAPhaseWritesWhatWasThereBefore(string how)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var written = Path.Combine(request.BuildDirectory, "gen", "x.h");
        var output = Path.Combine(request.BuildDirectory, "obj", "app.o");
        var dated = HoursFromNow(-9);
        Action configuring = () => { };
        Action building = () => { };

        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            File.SetLastWriteTimeUtc(path, dated = dated.AddMinutes(1));
        }

        void Reads(string? file)
            => Leave(
                request,
                "CMakeFiles/app.dir/app.o.d",
                string.Join(' ', new[] { temp.Combine("src", "app.cpp"), file }.OfType<string>().Select(path => path.Replace('\\', '/').Replace(" ", "\\ ", StringComparison.Ordinal)).Prepend("obj/app.o:")) + "\n");

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () =>
        {
            building();

            if (Directory.Exists(Path.GetDirectoryName(output)) && !File.Exists(output))
            {
                Write(output, "made again");
            }
        })
        {
            Reads = [],
            Configuring = () => configuring(),
        };

        async Task<(string? Clean, int Phases)> BuildAsync()
        {
            var before = phases.Started.Count;
            var result = await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

            (configuring, building) = (() => { }, () => { });

            return (result.RebuiltFromClean, phases.Started.Count - before);
        }

        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", string.Empty, reads: written);
        Write(written, "zero");
        Assert.Equal((null, 2), await BuildAsync());

        building = () => Write(written, "one");
        Assert.Equal((null, 3), await BuildAsync());

        if (how == "configured")
        {
            // Which its own tool sees, as that is before it starts, and later than what is made of it.
            configuring = () => Write(written, "two");
            building = () => Write(output, "of two");
            Assert.Equal((null, 2), await BuildAsync());
        }
        else
        {
            Reads(null);
            building = () => Write(written, "two");
            Assert.Equal((null, 2), await BuildAsync());

            // What was compiled names it again.
            building = () =>
            {
                Reads(written);
                Write(output, "of two");
            };
            Assert.Equal((null, 2), await BuildAsync());
        }

        building = () => Write(written, "one");
        Assert.Equal((null, 3), await BuildAsync());
        Assert.Equal("made again", await File.ReadAllTextAsync(output, token));
    }

    /// <summary>
    /// What comes with an earlier date is weighed against each thing that is made of it. One that is older still is its
    /// tool's to see to, and stays. One outside the build directory has a date too, and starts the build from clean where
    /// it goes. What a build makes that something else runs is left to that. A build below that makes the file itself, and
    /// was configured by it, is configured as from nothing where it comes no later than that was, and what says when it was
    /// stays; but otherwise it is not so much as run. And what is said is what had that run again, not what else changed.
    /// One outside that is a link to nothing is there, as itself, and its date is its own (red where a look that follows the
    /// link takes it for none, <see cref="BuildService"/>'s IsAsItStood). So is one that is a link to a directory - a junction
    /// on Windows, dated as itself, never taken for no file (red there where the date of a file is asked of it,
    /// <see cref="LookedFiles.WrittenAtName"/>) - outside the tree too, as a file of the tree that became one starts the build
    /// from clean before any date is weighed, on Linux and macOS, where git lists a link. A directory at its name is none: said once in the build, though met again as
    /// its build phase changes what it is made of, left as it stands, and the build goes on (red where it is taken as standing
    /// and its date asked, <see cref="BuildService"/>'s OutputStands, or said each time it is met); and so where the build meets it as it begins, by what one that did not
    /// finish left ("found", red where what was met before the phases is never said). Where another output has
    /// the build start from clean, a directory met is never said, as that removes it and makes all again: neither where a phase
    /// brought that ("cleaned", red where it is said as it is met), nor where the build found it as it began ("begun", red
    /// where a build from clean says what it met before that). One a rule of the build put a file in place of is not said
    /// ("replaced", red where the end says each it met without asking what stands there then).
    /// </summary>
    [Theory]
    [InlineData("some", 2, true)]
    [InlineData("outside", 2, true)]
    [InlineData("outside", 3, false)]
    [InlineData("dangling", 2, true)]
    [InlineData("linked", 2, true)]
    [InlineData("directory", 2, true)]
    [InlineData("found", 2, true)]
    [InlineData("replaced", 2, true)]
    [InlineData("cleaned", 2, true)]
    [InlineData("begun", 2, true)]
    [InlineData("else", 2, false)]
    [InlineData("chain", 2, true)]
    [InlineData("chain", 3, false)]
    [InlineData("named", 2, true)]
    public async Task WhatComesWithAnEarlierDate_IsWeighedAgainstEachThatIsMadeOfIt(string how, int later, bool again)
    {
        const string Below = "one-prefix/src/one-build";

        using var temp = new TempDirectory();
        using var ledTo = new TempDirectory();
        using var beyond = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        string Built(string file) => Path.GetFullPath(file, request.BuildDirectory);
        var elsewhere = how == "linked" ? Path.GetRelativePath(request.BuildDirectory, beyond.Combine("app.o")).Replace('\\', '/') : "../elsewhere/app.o";
        var read = Built(how == "chain" ? Below + "/out" : "gen/x.h");
        var outside = how is "outside" or "dangling" or "linked" or "directory" or "found" or "replaced" or "cleaned" or "begun";
        var output = Built(outside ? elsewhere : how is "some" or "named" ? "obj/app.o" : Below + "/out");
        var made = HoursFromNow(-2);
        var changes = false;
        var rewrites = false;
        var replaces = false;

        void Configuring()
        {
            if (changes)
            {
                changes = false;
                Leave(request, "gen/z.h", "second");
                File.WriteAllText(read, "second");
                File.SetLastWriteTimeUtc(read, made.AddSeconds(later));
            }
        }

        // The directory at the output's name is met again after the build phase, which changes what it is made of once more.
        void Building()
        {
            if (rewrites)
            {
                rewrites = false;
                File.WriteAllText(read, "third");
            }

            // As a rule that removes what is at its output's name before it makes it does.
            if (replaces)
            {
                replaces = false;
                Directory.Delete(output);
                File.WriteAllText(output, "made by its rule");
            }
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: Building) { Reads = [], Configuring = Configuring };

        Task<BuildResult> BuildAsync(IFileSystem? fileSystem = null, IProcessRunner? runner = null)
            => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: runner ?? phases, fileSystem: fileSystem));

        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        Leave(request, "gen/x.h", "first");
        Leave(request, "gen/z.h", "first");

        if (outside || how is "some" or "named")
        {
            LeaveCompile(request, "Unix Makefiles", outside ? elsewhere : "obj/app.o", "src/app.cpp", string.Empty, reads: read);
        }

        // A directory inside the build directory, at the name of what another target makes of the same file.
        if (how is "cleaned" or "begun")
        {
            LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", string.Empty, target: "inner", reads: read);
        }

        if (how == "some")
        {
            LeaveCompile(request, "Unix Makefiles", "obj/older.o", "src/app.cpp", string.Empty, target: "older", reads: read);
            File.SetLastWriteTimeUtc(Built("obj/older.o"), HoursFromNow(-99));
        }

        if (how is "else" or "chain" or "named")
        {
            LeaveBuild(
                request,
                Below,
                "Unix Makefiles",
                how switch { "else" => read, "named" => Built("gen/z.h"), _ => temp.Combine("none.txt") },
                how == "chain" ? read : temp.Combine("none.cmake"));
            File.SetLastWriteTimeUtc(Built(Below + "/out"), HoursFromNow(-99));
        }

        if (how is "chain" or "named")
        {
            LeaveProject(request, string.Empty, "one");
            File.SetLastWriteTimeUtc(Built(Below + "/CMakeFiles/cmake.check_cache"), made);
        }

        if (how != "chain")
        {
            File.SetLastWriteTimeUtc(output, made);
            File.SetLastWriteTimeUtc(read, HoursFromNow(-9));
        }

        Assert.Null((await BuildAsync()).RebuiltFromClean);

        if (how is "found" or "begun")
        {
            // One that did not finish keeps what it found, and what it is held to has changed as the next begins.
            Assert.NotEqual(LegVerdict.Passed, (await BuildAsync(runner: new ScriptedPhases(building: () => { }, buildExitCode: 1))).Verdict.Verdict);
            Assert.NotNull(FilesFound.In(factory.FileSystem, temp.Path, request.BuildDirectory));
            await File.WriteAllTextAsync(read, "second", token);
            File.SetLastWriteTimeUtc(read, made.AddSeconds(later));
        }

        changes = how is not ("found" or "begun");
        rewrites = how == "directory";
        replaces = how == "replaced";

        if (how is "cleaned" or "begun")
        {
            File.Delete(Built("obj/app.o"));
            Directory.CreateDirectory(Built("obj/app.o"));
        }

        if (how is "linked" or "directory" or "found" or "replaced")
        {
            File.Delete(output);

            if (how == "linked")
            {
                TestLinks.DirectoryLink(output, ledTo.Path);
            }
            else
            {
                Directory.CreateDirectory(output);
            }
        }

        var before = phases.Started.Count;

        // The output outside, as the build sees it where the row says: no file, and a link at the name.
        var result = await BuildAsync(how == "dangling" ? new LinkToNothingAt(factory.FileSystem, output) : null);
        var cleans = how is "outside" or "dangling" or "linked" or "cleaned" or "begun" && again;
        var directory = $"{Leg}: '../elsewhere/app.o', which a build here makes, is a directory as the build ends: the harness left it as it stands, and removed nothing of it to have it made again";

        Assert.Equal(
            (cleans ? NotMadeAgain($"'build/{request.Variant.DirectoryName}/gen/x.h' is not as it was", elsewhere) : null, cleans && how != "begun" ? 3 : 2),
            (result.RebuiltFromClean, phases.Started.Count - before));

        switch (how)
        {
            case "some":
                Assert.Equal((false, true), (File.Exists(output), File.Exists(Built("obj/older.o"))));
                break;
            case "chain":
                Assert.Equal(
                    (!again, !again, !again, true),
                    (File.Exists(Built(Below + "/CMakeCache.txt")),
                        File.Exists(Built("one-prefix/src/one-stamp/one-build")),
                        File.Exists(Built("one-prefix/src/one-stamp/one-configure")),
                        File.Exists(Built(Below + "/CMakeFiles/cmake.check_cache"))));
                break;
            case "named":
                Assert.Equal(
                    (false, false, true),
                    (File.Exists(output), File.Exists(Built("one-prefix/src/one-stamp/one-build")), File.Exists(Built("one-prefix/src/one-stamp/one-configure"))));
                Assert.Contains(
                    $"{Leg}: building again what ExternalProject built, because 'build/{request.Variant.DirectoryName}/gen/z.h' is not as it was",
                    factory.StandardOutput.ToString(),
                    StringComparison.Ordinal);
                break;
            case "linked":
                Assert.Equal(PathKind.Link, factory.FileSystem.KindOf(output));
                break;
            case "cleaned" or "begun":
                Assert.False(Directory.Exists(Built("obj/app.o")));
                Assert.DoesNotContain(
                    $"{Leg}: 'obj/app.o', which a build here makes, is a directory",
                    factory.StandardOutput.ToString() + factory.StandardError,
                    StringComparison.Ordinal);
                break;
            case "directory" or "found":
                Assert.True(Directory.Exists(output));
                Assert.Equal(how == "found" ? "second" : "third", await File.ReadAllTextAsync(read, token));
                Assert.Contains(
                    Prose.Words(
                        "a directory at an output's name is none, never removed, dated nor said made again, but left as it stands: each met is held "
                        + "(`Making.Meet`) until the build ends, and said once then, where one is there still - a rule of the build can have put a file "
                        + "in its place - and the build went on from what it found all the way"),
                    Prose.Document("docs", "architecture.md"),
                    StringComparison.Ordinal);

                foreach (var words in new[] { Prose.Document("README.md"), Prose.Words(DssHarness.Core.Help.HelpTopics.Render(HelpTopicNames.Config)) })
                {
                    Assert.Contains(
                        Prose.Words(
                            "Whatever decides this takes what stands at the name of what a build makes one way in one build: a file, or a link - to "
                            + "nothing too, or on Windows a junction - which goes as itself and is dated as itself; a directory there is none of it, "
                            + "left as it stands, and said once, where one is there still, as a build that went on from what it found ends - never in one that starts from clean "
                            + "at any point, which makes all again."),
                        words,
                        StringComparison.Ordinal);
                }

                break;
            default:
                Assert.True(File.Exists(output));
                break;
        }

        // Said once in the build, however many of its filters met it; and of no output that is none.
        Assert.Equal(
            how is "directory" or "found" ? 1 : 0,
            factory.StandardOutput.ToString().Split('\n').Count(line => line.Contains(directory, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Once a build has had something made again, whether it removed that itself or had a build below run again, what its
    /// own phase made before stands as that runs once more. So where what a rule makes comes then, later than all that the
    /// build found but no later than that, it is made again too.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatThisBuildMade_IsMadeAgainToo_WhereWhatItIsMadeOfComesEarlierThanThat(bool below)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        string Built(string file) => Path.GetFullPath(file, request.BuildDirectory);
        var (read, came, output) = (Built("gen/x.h"), Built("gen/came.h"), Built("obj/app.o"));
        var made = Built(below ? "one-prefix/src/one-stamp/one-build" : "obj/other.o");
        var run = -1;

        void Write(string path, double hours)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, $"{run}");
            File.SetLastWriteTimeUtc(path, HoursFromNow(hours));
        }

        void Building()
        {
            if (run < 0)
            {
                return;
            }

            Assert.InRange(++run, 1, 5);

            if (run == 1)
            {
                // What has something made again, beside what this makes itself.
                Write(came, 0);
                Write(output, 2);
            }
            else if (run == 2)
            {
                // As a rule that unpacks an archive does.
                Write(read, 1);
            }

            foreach (var file in new[] { output, made }.Where(file => !File.Exists(file)))
            {
                Write(file, 3);
            }
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: Building) { Reads = [] };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        await EditAsync(temp, "src/app.cpp", "#include <came.h>\n", HoursFromNow(-1), token);
        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveRules(request, "Unix Makefiles", ["gen/x.h"]);
        LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", string.Empty, reads: read);
        Write(read, -9);

        if (below)
        {
            LeaveBuild(request, "one-prefix/src/one-build", "Unix Makefiles", came, temp.Combine("none.cmake"));
            LeaveProject(request, string.Empty, "one");
            File.SetLastWriteTimeUtc(Built("one-prefix/src/one-build/out"), HoursFromNow(-99));
        }
        else
        {
            LeaveCompile(request, "Unix Makefiles", "obj/other.o", "src/app.cpp", "-Igen", target: "other");
        }

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        run = 0;

        var before = phases.Started.Count;

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.Equal((3, 4, "3"), (run, phases.Started.Count - before, await File.ReadAllTextAsync(output, token)));
    }

    /// <summary>
    /// Each that reads a file which changed is made again where one of them stands, so that a file which is written
    /// otherwise each time leaves them all of the same; where one that reads it still stands as it changes once more,
    /// nothing says that they are, and the build starts from clean, and says so.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatIsWrittenOtherwiseEachTime_LeavesWhatReadsItOfTheSame_OrStartsFromClean(bool onceMore)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var first = Path.Combine(request.BuildDirectory, "gen", "first.h");
        var second = Path.Combine(request.BuildDirectory, "gen", "second.h");
        string[] outputs = [.. new[] { "one.o", "two.o", "three.o" }.Select(name => Path.Combine(request.BuildDirectory, "obj", name))];
        var made = new Dictionary<string, int>();
        var dated = HoursFromNow(-9);
        var runs = -1;

        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            File.SetLastWriteTimeUtc(path, dated = dated.AddSeconds(1));
        }

        void Building()
        {
            if (runs < 0)
            {
                return;
            }

            runs++;

            // The second is of what the first run made, as another project's headers can be.
            if (!onceMore || runs != 2)
            {
                Write(first, $"{runs}");
            }

            if (onceMore && runs == 2)
            {
                Write(second, $"{runs}");
            }

            foreach (var output in outputs.Where(output => !File.Exists(output) || (runs == 1 && output == outputs[1])))
            {
                Write(output, string.Empty);
                made[output] = made.GetValueOrDefault(output) + 1;
            }
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: Building) { Reads = [] };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveCompile(request, "Unix Makefiles", "obj/one.o", "src/app.cpp", string.Empty, target: "one", reads: first);
        LeaveCompile(request, "Unix Makefiles", "obj/two.o", "src/app.cpp", string.Empty, target: "two", reads: first);
        LeaveCompile(request, "Unix Makefiles", "obj/three.o", "src/app.cpp", string.Empty, target: "three", reads: second);
        Write(first, "before");
        Write(second, "before");
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        runs = 0;

        var before = phases.Started.Count;
        var result = await BuildAsync();

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(
            onceMore
                ? "a file that changes each time what reads it is made again: 'gen/first.h' is not as it was once more, so what reads it is not all made of the same"
                : null,
            result.RebuiltFromClean);

        if (!onceMore)
        {
            Assert.Equal(3, phases.Started.Count - before);
            Assert.Equal([1, 2, 0], outputs.Select(output => made.GetValueOrDefault(output)));
        }
    }

    /// <summary>
    /// A file that goes from the build directory as a phase runs has what asks for it made again, where that was made
    /// before: not what only includes it, which its build tool makes again, nor what this build has removed itself.
    /// </summary>
    [Theory]
    [InlineData("#if __has_include(\"config.h\")\n#endif\n", true)]
    [InlineData("#include \"config.h\"\n", false)]
    public async Task AFileThatGoesFromTheBuildDirectory_HasWhatAsksForItMadeAgain(string text, bool again)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var config = Path.Combine(request.BuildDirectory, "gen", "config.h");
        Action configuring = () => { };
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [], Configuring = () => configuring() };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        await EditAsync(temp, "src/app.cpp", text, HoursFromNow(-1), token);
        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        Leave(request, "gen/config.h");

        var made = LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", "-Igen");

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.True(File.Exists(made));

        configuring = () => File.Delete(config);

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.Equal(!again, File.Exists(made));
        Assert.Equal(
            again,
            factory.StandardOutput.ToString().Contains($"'build/{request.Variant.DirectoryName}/gen/config.h' is gone, which it may be made otherwise by", StringComparison.Ordinal));
    }

    /// <summary>
    /// What a build found is kept until its record says that it finished: where that cannot be written, the next build has
    /// it to judge by what this one made. Where it cannot be read, nothing says what that was, and the next starts from clean.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatABuildFound_IsKeptUntilItsRecordSaysItFinished(bool read)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };

        await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));
        LeaveCache(request);

        await Assert.ThrowsAsync<IOException>(() => BuildOnceAsync(
            factory, request, token, Service(factory, exitCode: 0, phases: phases, fileSystem: new UnfinishedRecord(factory.FileSystem))));

        Assert.Null(BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Newest);
        Assert.NotNull(FilesFound.In(factory.FileSystem, temp.Path, request.BuildDirectory));

        if (!read)
        {
            await File.WriteAllTextAsync(Path.Combine(request.BuildDirectory, BuildProof.DirectoryName, "found"), "{", token);
        }

        var rebuilt = (await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases))).RebuiltFromClean;

        Assert.Equal(read, rebuilt is null);
        Assert.StartsWith(
            read ? string.Empty : "what was built here could not be told, or what is to be made again removed: what the last build there found cannot be read: ",
            rebuilt ?? string.Empty,
            StringComparison.Ordinal);
        Assert.Null(FilesFound.In(factory.FileSystem, temp.Path, request.BuildDirectory));
    }

    /// <summary>A file system that will not write a record of a build that finished.</summary>
    private sealed class UnfinishedRecord(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            using var held = new MemoryStream();

            write(held);

            if (Path.GetFileName(path) == BuildRecord.FileName && BuildRecord.Parse(System.Text.Encoding.UTF8.GetString(held.ToArray())).Newest is not null)
            {
                throw new IOException("stopped");
            }

            base.WriteAtomic(path, stream => stream.Write(held.ToArray()), cancellationToken);
        }
    }

    /// <summary>
    /// What a CMake build makes outside its directory is none of its leg's alone, and is said of it as it is built, and of
    /// the last one there to tests that run on it without another: the directories each project of ExternalProject's is
    /// built, installed and recorded in, through any link, and what the builds it runs make, through any link on the way to
    /// that: what is itself one is where it is. Of what they make in the tree, only what is there, and of anything else,
    /// each, as whether one is there is not for a build to tell. Where its sources are is none of them, unless it is built
    /// there. From clean, and where it goes on from an earlier one; and where the tree, and the build directory with it, is
    /// reached through a link, by where it leads. What a build below makes in the tree that is a link to nothing is there, as
    /// itself, judged as every filter of what a build made judges it (red where it is followed and taken for none,
    /// <see cref="BuildService"/>'s NotKept).
    /// </summary>
    [Theory]
    [InlineData("nothing", "")]
    [InlineData("reached", "")]
    [InlineData("source", "")]
    [InlineData("insource", "elsewhere")]
    [InlineData("binary", "elsewhere")]
    [InlineData("install", "elsewhere")]
    [InlineData("own", "elsewhere")]
    [InlineData("stamps", "elsewhere")]
    [InlineData("linked", "{build}/link/one")]
    [InlineData("rule", "elsewhere/out")]
    [InlineData("rule through a link", "{build}/link/out")]
    [InlineData("rule of a link", "")]
    [InlineData("rule beyond the tree", "{beyond}/out")]
    [InlineData("gone", "")]
    [InlineData("dangling", "elsewhere/out")]
    public async Task WhatIsMadeOutside_IsNoneOfTheLegsAlone(string how, string outside)
    {
        using var temp = new TempDirectory();
        using var beyond = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        // Every directory of the project is then spelt by the link, and is in the build directory where that leads.
        if (how == "reached")
        {
            TestLinks.DirectoryLink(beyond.Combine("tree"), temp.Path);
            request = request with { TreeRoot = beyond.Combine("tree") };
        }

        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;
        var made = how switch
        {
            "rule" or "gone" or "dangling" => Path.Combine(elsewhere, "out"),
            "rule through a link" => Path.Combine(request.BuildDirectory, "link", "out"),
            "rule of a link" => Path.Combine(request.BuildDirectory, "linked"),
            "rule beyond the tree" => beyond.Combine("out"),
            _ => null,
        };

        string? Elsewhere(string kind) => how == kind ? elsewhere : null;

        void Configuring()
        {
            LeaveCache(request, "Unix Makefiles");

            if (!Directory.Exists(Path.Combine(request.BuildDirectory, "link")))
            {
                TestLinks.DirectoryLink(Path.Combine(request.BuildDirectory, "link"), elsewhere);
            }

            LeaveProject(
                request,
                string.Empty,
                "one",
                Elsewhere("source") ?? Elsewhere("insource"),
                how == "linked" ? Path.Combine(request.BuildDirectory, "link", "one") : Elsewhere("binary"),
                Elsewhere("install"),
                Elsewhere("own"),
                Elsewhere("stamps"));

            if (how != "insource")
            {
                LeaveBuild(request, "one-prefix/src/one-build", "Unix Makefiles", temp.Combine("none.txt"), temp.Combine("none.txt"));
            }

            if (made is not null)
            {
                Leave(
                    request,
                    "one-prefix/src/one-build/CMakeFiles/out.dir/cmake_clean.cmake",
                    $"file(REMOVE_RECURSE\n  \"{made.Replace('\\', '/')}\"\n)\n");
            }

            if (how is not ("gone" or "dangling"))
            {
                File.WriteAllText(Path.Combine(elsewhere, "out"), string.Empty);
            }

            if (how == "dangling" && new FileInfo(made!).LinkTarget is null)
            {
                TestLinks.OrSkip(() => File.CreateSymbolicLink(made!, temp.Combine("nothing-there")));
            }

            if (how == "rule of a link" && !File.Exists(made))
            {
                TestLinks.OrSkip(() => File.CreateSymbolicLink(made!, Path.Combine(elsewhere, "out")));
            }
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [], Configuring = Configuring };
        var service = Service(factory, exitCode: 0, phases: phases);
        var named = Path.GetFullPath(
            outside.Replace("{build}", request.BuildDirectory, StringComparison.Ordinal).Replace("{beyond}", beyond.Path, StringComparison.Ordinal),
            temp.Path);
        var expected = outside.Length == 0 ? null : $"its build makes {named} outside the leg's build directory, ";

        Assert.Null(service.NotKept(request));

        for (var times = 0; times < 2; times++)
        {
            Assert.Equal((LegVerdict.Passed, times == 0), (await BuildOnceAsync(factory, request, token, service)) is var built ? (built.Verdict.Verdict, built.RebuiltFromClean is null && times == 0) : default);
            Assert.Equal(expected is null, service.NotKept(request) is null);
            Assert.StartsWith(expected ?? string.Empty, service.NotKept(request) ?? string.Empty, StringComparison.Ordinal);
            Assert.Equal(times + (expected is null ? -times : 1), (factory.StandardOutput.ToString() + factory.StandardError).Split($"{Leg}: {expected ?? "its build makes"}").Length - 1);
        }

        Assert.Null(service.NotKept(request with { Project = new ProjectConfig { Name = "suite", Type = "cmake" } }));
    }

    /// <summary>Where what a build below makes cannot be read, nothing says that it is its leg's alone, and why is said of the build that passes.</summary>
    [Fact]
    public async Task WhatABuildBelowMakes_ThatCannotBeRead_IsNotKnownToBeTheLegsAlone()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var clean = Path.GetFullPath("one/CMakeFiles/out.dir/cmake_clean.cmake", request.BuildDirectory);

        void Configuring()
        {
            LeaveCache(request, "Unix Makefiles");
            LeaveBuild(request, "one", "Unix Makefiles", temp.Combine("none.txt"), temp.Combine("none.txt"));
            File.WriteAllText(clean, "file(REMOVE \"out\")\n");
        }

        var service = Service(factory, exitCode: 0, phases: new ConfiguringRunner("GNU", "13.2.0") { Reads = [], Configuring = Configuring });
        var expected = $"what the builds its build runs make could not be read: '{clean}' does not name what is made as it is known to";

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token, service)).Verdict.Verdict);
        Assert.Equal(expected, service.NotKept(request));
        Assert.Contains($"{Leg}: {expected}", factory.StandardOutput.ToString() + factory.StandardError, StringComparison.Ordinal);
    }

    /// <summary>Leaves a file in the build directory, as what a build made.</summary>
    private static void Leave(BuildRequest request, string name, string content = "")
    {
        var file = Path.GetFullPath(name, request.BuildDirectory);

        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }

    /// <summary>
    /// Leaves what ExternalProject does of a project it has built in the build that is in <paramref name="within"/>: of
    /// <paramref name="source"/>, in <paramref name="binary"/>, installed in <paramref name="install"/>, and said to have its
    /// own files in <paramref name="own"/> and what records it in <paramref name="stamps"/>, where they are given.
    /// </summary>
    private static void LeaveProject(
        BuildRequest request,
        string within,
        string name,
        string? source = null,
        string? binary = null,
        string? install = null,
        string? own = null,
        string? stamps = null)
    {
        string Whole(string directory) => Path.GetFullPath($"{within}{name}-prefix/{directory}", request.BuildDirectory);

        string[] directories =
        [
            source ?? Whole("src/" + name),
            binary ?? Whole($"src/{name}-build"),
            install ?? Whole(string.Empty),
            own ?? Whole("tmp"),
            stamps ?? Whole($"src/{name}-stamp"),
        ];

        Leave(
            request,
            $"{within}{name}-prefix/tmp/{name}-mkdirs.cmake",
            $"file(MAKE_DIRECTORY {string.Join(' ', directories.Select(directory => $"\"{directory.Replace('\\', '/')}\""))})");

        foreach (var step in new[] { "configure", "build", "install" })
        {
            Leave(request, $"{within}{name}-prefix/src/{name}-stamp/{name}-{step}");
        }
    }

    /// <summary>
    /// What says that a project's tests can run on what its build made says otherwise once a build of another has removed
    /// something there to make it again, as that can be nothing it makes; its own build says so of itself again.
    /// </summary>
    [Fact]
    public async Task WhereSomethingIsRemovedToBeMadeAgain_AnotherProjectsTestsHaveNothingToRunOn()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };
        var suite = request with { Project = new ProjectConfig { Name = "suite", Type = "cmake", Path = ".", BuildOutputs = request.Project.BuildOutputs } };
        var service = Service(factory, exitCode: 0, phases: phases);

        Task<string?> UnprovedAsync(BuildRequest project) => service.UnprovedAsync(Config(), project, token);

        await EditAsync(temp, "src/app.cpp", "#include \"config.h\"\n", HoursFromNow(-1), token);
        await BuildOnceAsync(factory, suite, token, service);
        LeaveCache(request, "Unix Makefiles");

        var made = LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", string.Empty);

        await BuildOnceAsync(factory, request, token, service);
        Assert.Equal((null, null), (await UnprovedAsync(request), await UnprovedAsync(suite)));

        temp.WriteFile(Path.Combine("src", "config.h"));
        await File.WriteAllTextAsync(Path.Combine(request.BuildDirectory, BuildProof.DirectoryName, "none.json"), "{", token);
        Assert.Null((await BuildOnceAsync(factory, request, token, service)).RebuiltFromClean);

        Assert.False(File.Exists(made));
        Assert.False(File.Exists(Path.Combine(request.BuildDirectory, BuildProof.DirectoryName, "none.json")));
        Assert.Null(await UnprovedAsync(request));
        Assert.Equal(
            "another project's build there has removed something to make it again, which what they run can need, and can be "
                + "nothing that one makes; build the leg",
            await UnprovedAsync(suite));

        await BuildOnceAsync(factory, suite, token, service);
        Assert.Null(await UnprovedAsync(suite));
    }

    /// <summary>
    /// A file of the tree that is written again while a build runs that does not run all its phases, or after it, whatever
    /// date it has then, can have been away as something was compiled: what that may have found it for is made again, by
    /// what its text names, and what is no text names nothing. So after the first build there too. After one that ran them,
    /// what it read was held to the tree, and nothing is; nor is what read the file, which its build tool sees.
    /// </summary>
    [Theory]
    [InlineData(1, false, 1, "#include \"config.h\"\n", true)]
    [InlineData(1, false, -2, "#include \"config.h\"\n", true)]
    [InlineData(1, true, 1, "#include \"config.h\"\n", true)]
    [InlineData(1, false, 1, "#if __has_include(\"config.h\")\n#endif\n", true)]
    [InlineData(1, false, 1, "\n", false)]
    [InlineData(1, false, 1, "\0\n#include \"config.h\"\n", false)]
    [InlineData(0, false, 1, "#include \"config.h\"\n", false)]
    public async Task AFileWrittenAgainAroundABuildThatDidNotFinish_CanHaveBeenAway(int exitCode, bool first, double hours, string text, bool again)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };
        var config = temp.WriteFile(Path.Combine("src", "config.h"));

        Task<BuildResult> BuildAsync(IProcessRunner? runner = null)
            => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: runner ?? phases));

        void Leave()
        {
            LeaveCache(request, "Unix Makefiles");
            LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", string.Empty);
            LeaveCompile(request, "Unix Makefiles", "obj/read.o", "src/app.cpp", string.Empty, target: "read", reads: config);
        }

        await EditAsync(temp, "src/app.cpp", text, HoursFromNow(-1), token);

        if (!first)
        {
            await BuildAsync();
            Leave();
        }

        // Where it is the first, what it compiled is all there is to judge.
        await BuildAsync(new ScriptedPhases(configuring: Leave, buildExitCode: exitCode));
        File.SetLastWriteTimeUtc(config, HoursFromNow(hours));
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        Assert.Equal((!again, true), (File.Exists(Path.Combine(request.BuildDirectory, "obj", "app.o")), File.Exists(Path.Combine(request.BuildDirectory, "obj", "read.o"))));
        Assert.Equal(
            again,
            (factory.StandardOutput.ToString() + factory.StandardError).Contains(
                "'src/config.h' was written again after the last build began, which never finished and may not have found it",
                StringComparison.Ordinal));
    }

    /// <summary>
    /// What an earlier build made and no rule makes any more can be read, run or asked for still, so the build starts from
    /// clean at once, and says why, as its own verdict: found as the configure says what is made, or the build phase does,
    /// by a build that went on from one that did not finish too, and of a build below. An object is removed, as are the
    /// others of CMake's own; what is there no more, or was never made by one, is nothing.
    /// </summary>
    [Theory]
    [InlineData("Ninja", "gen/old.h", "configure", true)]
    [InlineData("Unix Makefiles", "gen/old.h", "configure", true)]
    [InlineData("Ninja", "gen/old.h", "build", true)]
    [InlineData("Unix Makefiles", "gen/old.h", "unfinished", true)]
    [InlineData("Ninja", "gen/old.h", "unfinished", true)]
    [InlineData("Unix Makefiles", "dep/gen/old.h", "configure", true)]
    [InlineData("Ninja", "CMakeFiles/app.dir/old.o", "configure", false)]
    [InlineData("Unix Makefiles", "sub/CMakeFiles/app.dir/old.o", "configure", false)]
    [InlineData("Ninja", "gen/gone.h", "configure", false)]
    [InlineData("Ninja", "gen/never.h", "configure", false)]
    [InlineData("Unix Makefiles", "../elsewhere/old.h", "configure", false)]
    public async Task WhatNoRuleMakesAnyMore_IsNotBuiltOn(string generator, string old, string when, bool cleans)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var left = Path.GetFullPath(old, request.BuildDirectory);
        var below = old.StartsWith("dep/", StringComparison.Ordinal) ? "dep" : string.Empty;
        var stays = Path.Combine(request.BuildDirectory, below, "gen", "now.h");
        var until = when;

        void Leave(params string[] made)
        {
            LeaveCache(request, generator);
            LeaveRules(request, generator, [.. made, "gen/now.h"], below);
        }

        void Running(string phase)
        {
            if (phase == until)
            {
                Leave();
            }
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () => Running("build")) { Reads = [], Configuring = () => Running("configure") };

        Task<BuildResult> BuildAsync(IProcessRunner? runner = null)
            => BuildOnceAsync(
                factory, request, token, Service(factory, exitCode: 0, phases: runner ?? phases, dependencies: new RecordingRunner(Compiled(request, "app.o", "src/app.cpp"))));

        until = string.Empty;
        await BuildAsync();
        Leave(old == "gen/never.h" ? [] : [below.Length == 0 ? old : old["dep/".Length..]]);

        foreach (var file in old == "gen/gone.h" ? [stays] : new[] { left, stays })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, "made", token);
        }

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.True(File.Exists(stays));

        if (when == "unfinished")
        {
            Assert.NotEqual(LegVerdict.Passed, (await BuildAsync(new ScriptedPhases(building: () => Leave(), buildExitCode: 1))).Verdict.Verdict);
            Assert.True(File.Exists(left));
        }

        until = when;

        var before = phases.Started.Count;
        var result = await BuildAsync();

        Assert.Equal(
            (LegVerdict.Passed, cleans ? $"what no rule makes any more: '{old}' is there as an earlier build made it, for whatever reads, runs or looks for it" : null),
            (result.Verdict.Verdict, result.RebuiltFromClean));
        Assert.Equal(cleans ? when == "build" ? 4 : 3 : 2, phases.Started.Count - before);
        Assert.Equal(old is "gen/never.h" or "../elsewhere/old.h", File.Exists(left));
        Assert.Equal(!cleans, File.Exists(stays));
        Assert.Equal(cleans, (factory.StandardOutput.ToString() + factory.StandardError).Contains($"{Leg}: rebuilding from clean, because what no rule makes", StringComparison.Ordinal));

        until = string.Empty;
        Assert.Null((await BuildAsync()).RebuiltFromClean);
    }

    /// <summary>
    /// Leaves what says that the rules of <paramref name="request"/>'s build, or of the one that is <paramref name="below"/>
    /// it, make <paramref name="made"/>, as <paramref name="generator"/> does.
    /// </summary>
    private static void LeaveRules(BuildRequest request, string generator, string[] made, string below = "")
    {
        var build = Path.Combine(request.BuildDirectory, below);
        var files = generator == "Ninja"
            ? new[]
            {
                (NinjaDependencyCheck.ManifestFileName, $"rule make\n  command = make\nrule RERUN_CMAKE\n  command = cmake\nbuild {string.Join(' ', made)}: make\n"
                    + $"build gen/always.h: phony\nbuild build.ninja: RERUN_CMAKE\n"),
            }
            : new[]
            {
                ("CMakeFiles/Makefile.cmake", "set(CMAKE_MAKEFILE_DEPENDS\n  \"CMakeCache.txt\"\n  )\n"),
                ("CMakeFiles/TargetDirectories.txt", Path.Combine(build, "CMakeFiles", "made.dir").Replace('\\', '/') + "\n"),
                ("CMakeFiles/made.dir/cmake_clean.cmake", $"file(REMOVE_RECURSE\n{string.Concat(made.Select(one => $"  \"{one}\"\n"))})\n"),
            };

        foreach (var (name, content) in files)
        {
            var file = Path.GetFullPath(name, build);

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }
    }

    /// <summary>
    /// Where neither ninja nor make builds, nothing says what is no longer made, so where a file it is configured by is not
    /// as it was the build starts from clean: its own, and one that it runs.
    /// </summary>
    [Theory]
    [InlineData("Visual Studio 18 2026", false)]
    [InlineData("Xcode", true)]
    public async Task WhereNothingSaysWhatIsMade_AConfigureFromAnotherFileStartsFromClean(string generator, bool below)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };
        var dep = Path.Combine(request.BuildDirectory, "dep-prefix", "src", "dep-build");

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        temp.WriteFile("CMakeLists.txt", "1");
        await BuildAsync();
        LeaveCache(request, below ? "Ninja" : generator);

        if (below)
        {
            var says = Path.Combine(request.BuildDirectory, "dep-prefix", "tmp", "dep-mkdirs.cmake");

            Directory.CreateDirectory(dep);
            Directory.CreateDirectory(Path.GetDirectoryName(says)!);
            await File.WriteAllTextAsync(Path.Combine(dep, "CMakeCache.txt"), CacheOf(request, generator), token);
            await File.WriteAllTextAsync(says, $"file(MAKE_DIRECTORY \"{dep.Replace('\\', '/')}\")", token);
        }

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        await EditAsync(temp, "CMakeLists.txt", "2", HoursFromNow(1), token);
        Assert.Equal(
            "what its rules make is not told: 'CMakeLists.txt' is not as the last build here read it, and what they no longer make "
                + $"would stand; what they make is told where ninja or make builds it, and {generator} is neither",
            (await BuildAsync()).RebuiltFromClean);
    }

    /// <summary>
    /// Nothing lists what is below a link to a directory, so one in the build directory that a phase puts there, removes or
    /// leads elsewhere starts the build from clean at once; as does one that a build which did not finish did, but where
    /// that was the first, which made all there is. One that is put back as it was is the one it was, and one that leads to
    /// nothing is none, until a directory comes there.
    /// </summary>
    [Theory]
    [InlineData("nowhere", false)]
    [InlineData("somewhere", false)]
    [InlineData("came", false)]
    [InlineData("gone", false)]
    [InlineData("elsewhere", false)]
    [InlineData("again", false)]
    [InlineData("elsewhere", true)]
    [InlineData("first", true)]
    public async Task ALinkToADirectoryThatABuildMakes_StartsItFromClean(string how, bool unfinished)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var link = Path.Combine(request.BuildDirectory, "include", "lib");
        var building = string.Empty;

        void Lead(string to)
        {
            if (Directory.Exists(link))
            {
                Directory.Delete(link);
            }

            if (to.Length > 0)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(link)!);
                TestLinks.DirectoryLink(link, temp.Combine(to));
            }
        }

        void LeadNowhere()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(link)!);
            TestLinks.OrSkip(() => Directory.CreateSymbolicLink(link, temp.Combine("later")));
        }

        void Make()
        {
            if (building.Length > 0)
            {
                if (building == "somewhere")
                {
                    temp.WriteFile(Path.Combine("later", "config.h"));
                }
                else if (building == "nowhere")
                {
                    LeadNowhere();
                }
                else
                {
                    Lead(building switch { "gone" => string.Empty, "elsewhere" => "docs", _ => "src" });
                }

                building = string.Empty;
            }
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [], Configuring = Make };

        Task<BuildResult> BuildAsync(IProcessRunner? runner = null)
            => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: runner ?? phases));

        if (how != "first")
        {
            await BuildAsync();
            LeaveCache(request);
            Lead(how is "came" or "nowhere" or "somewhere" ? string.Empty : "src");

            if (how == "somewhere")
            {
                LeadNowhere();
            }

            Assert.Null((await BuildAsync()).RebuiltFromClean);
        }

        building = how;

        if (unfinished)
        {
            Assert.NotEqual(LegVerdict.Passed, (await BuildAsync(new ScriptedPhases(building: Make, buildExitCode: 1))).Verdict.Verdict);
        }

        var result = await BuildAsync();

        Assert.Equal(
            (LegVerdict.Passed, how is "again" or "nowhere" or "first"
                ? null
                : "a link to a directory that came, is gone or leads elsewhere: 'include/lib' is not as it was while what is there "
                    + "was made, and nothing lists what can be found below one"),
            (result.Verdict.Verdict, result.RebuiltFromClean));
    }

    /// <summary>
    /// What a phase makes has what an earlier build made removed once, and no more: where that is then as it was, to the
    /// date, as a step that keeps one leaves it, the build ends. It is told by its date being the one it was, whatever a
    /// clock has been set to since.
    /// </summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public async Task WhatABuildMakesAgain_ItMakesAgainOnce(double hours)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var output = Path.Combine(request.BuildDirectory, "obj", "app.o");
        var dated = HoursFromNow(hours);
        var runs = 0;

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () =>
        {
            if (runs > 0)
            {
                Assert.InRange(runs, 1, 5);
                Directory.CreateDirectory(Path.Combine(request.BuildDirectory, "gen", $"{runs}"));
                File.WriteAllText(Path.Combine(request.BuildDirectory, "gen", $"{runs++}", "config.h"), string.Empty);
                File.WriteAllText(output, "of an earlier build");
                File.SetLastWriteTimeUtc(output, dated);
            }
        })
        {
            Reads = [],
        };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        await EditAsync(temp, "src/app.cpp", "#include \"config.h\"\n", HoursFromNow(-2), token);
        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", "-Igen/1 -Igen/2");
        File.SetLastWriteTimeUtc(output, dated);
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        runs = 1;

        var result = await BuildAsync();

        Assert.Equal((LegVerdict.Passed, null, 3), (result.Verdict.Verdict, result.RebuiltFromClean, runs));
    }

    /// <summary>
    /// A file that a phase makes, and that a compile of an earlier build may include now, has what that made removed: before
    /// the build phase where the configure makes it, and where the build does, it runs again. It is looked for where it is
    /// generated beside the sources too, or outside the tree, and is said whole then. What this build compiled stays, as a
    /// build from clean would have made it so, whatever date what was there before it had; and so does all of it where
    /// nothing that came is named.
    /// </summary>
    [Theory]
    [InlineData("configure", "gen/config.h", false, 1, -1)]
    [InlineData("build", "gen/config.h", false, 2, -1)]
    [InlineData("build", "src/config.h", false, 2, -1)]
    [InlineData("build", "outside/config.h", false, 2, -1)]
    [InlineData("build", "gen/config.h", true, 1, -1)]
    [InlineData("build", "gen/config.h", true, 1, 1)]
    [InlineData("build", "gen/other.h", false, 1, -1)]
    public async Task AFileTheBuildMakes_HasWhatMayIncludeItMadeAgain(string phase, string made, bool compiled, int builds, double hours)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var file = made.StartsWith("src/", StringComparison.Ordinal) ? temp.Combine(made.Split('/'))
            : made.StartsWith("outside/", StringComparison.Ordinal) ? outside.Combine("config.h")
            : Path.Combine(request.BuildDirectory, made);
        var named = made.StartsWith("src/", StringComparison.Ordinal) ? made
            : made.StartsWith("outside/", StringComparison.Ordinal) ? file
            : $"build/{request.Variant.DirectoryName}/{made}";
        var output = Path.Combine(request.BuildDirectory, "obj", "app.o");
        var making = string.Empty;

        void Make(string running)
        {
            if (running == making)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, string.Empty);
            }

            if (running == "build" && making.Length > 0 && (compiled || !File.Exists(output)))
            {
                File.WriteAllText(output, "compiled");
            }
        }

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () => Make("build"))
        {
            Reads = [],
            Configuring = () => Make("configure"),
            Target = $$"""{ "sources": [ { "path": "{{(named == file ? file.Replace('\\', '/') : "src/config.h")}}", "isGenerated": true } ] }""",
        };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        await EditAsync(temp, "src/app.cpp", "#include \"config.h\"\n", HoursFromNow(-1), token);
        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", $"-Igen \"-I{outside.Path.Replace('\\', '/')}\"");
        File.SetLastWriteTimeUtc(output, HoursFromNow(hours));
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        making = phase;

        var before = phases.Started.Count;
        var result = await BuildAsync();

        Assert.Equal((LegVerdict.Passed, null), (result.Verdict.Verdict, result.RebuiltFromClean));
        Assert.Equal(1 + builds, phases.Started.Count - before);
        Assert.Equal(made != "gen/other.h", File.ReadAllText(output) == "compiled");
        Assert.Equal(
            !compiled && made != "gen/other.h",
            (factory.StandardOutput.ToString() + factory.StandardError).Contains(
                $"{Leg}: making 1 output(s) again that a build tool can miss, 'obj/app.o' among them: '{named}' came",
                StringComparison.Ordinal));

        // It is there from here on.
        before = phases.Started.Count;
        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.Equal(2, phases.Started.Count - before);
    }

    /// <summary>
    /// What a build that fails, or is stopped, made is for the next one to judge by, and the one after that, where that
    /// fails too: what was compiled before it goes, and what it compiled itself stays. Once a build has run all its phases
    /// nothing is left to judge.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatABuildThatDidNotFinishMade_IsForTheNextToJudgeBy(bool stopped)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };
        var before = Path.Combine(request.BuildDirectory, "obj", "before.o");
        var since = Path.Combine(request.BuildDirectory, "obj", "since.o");

        Task<BuildResult> BuildAsync(IProcessRunner? runner = null, CancellationToken? stop = null)
            => BuildOnceAsync(factory, request, stop ?? token, Service(factory, exitCode: 0, phases: runner ?? phases));

        await EditAsync(temp, "src/app.cpp", "#include \"config.h\"\n", HoursFromNow(-1), token);
        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveCompile(request, "Unix Makefiles", "obj/before.o", "src/app.cpp", "-Igen", target: "before");
        LeaveCompile(request, "Unix Makefiles", "obj/since.o", "src/app.cpp", "-Igen", target: "since");
        File.Delete(since);
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);

        void Make()
        {
            Directory.CreateDirectory(Path.Combine(request.BuildDirectory, "gen"));
            File.WriteAllText(Path.Combine(request.BuildDirectory, "gen", "config.h"), string.Empty);
            File.WriteAllText(since, "compiled");

            if (stopped)
            {
                limit.Cancel();
            }
        }

        var failing = new ScriptedPhases(building: Make, buildExitCode: 1);

        if (stopped)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BuildAsync(failing, limit.Token));
        }
        else
        {
            Assert.Equal(LegVerdict.Failed, (await BuildAsync(failing)).Verdict.Verdict);
        }

        Assert.True(File.Exists(before));

        // Stopped again, before anything is made: what the two leave is judged by the first of them.
        using (var again = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BuildAsync(new ScriptedPhases(configuring: again.Cancel), again.Token));
        }

        Assert.Equal((false, true), (File.Exists(before), File.Exists(since)));

        Assert.Equal(File.GetLastWriteTimeUtc(since), FilesFoundIn()!.Files[since]);
        Assert.Contains(Path.Combine(request.BuildDirectory, "gen", "config.h"), FilesFoundIn()!.Files.Keys);
        Assert.Equal(File.GetLastWriteTimeUtc(temp.Combine("src", "app.cpp")), BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Dated["src/app.cpp"]);

        phases.Reads = [];
        Assert.Equal((LegVerdict.Passed, true), (await BuildAsync() is var passed ? passed.Verdict.Verdict : default, File.Exists(since)));
        Assert.Null(FilesFoundIn());

        FilesFound? FilesFoundIn() => FilesFound.In(factory.FileSystem, temp.Path, request.BuildDirectory);
    }

    /// <summary>
    /// A source a build generates outside its directory is found as what is inside it is: a link to nothing at its name
    /// among it, as itself, with its own date (red where the look follows the link, <see cref="BuildService"/>'s Take).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASourceGeneratedOutside_IsFoundAsItself_ALinkToNothingToo(bool dangling)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var generated = temp.Combine("elsewhere", "made.cpp");
        var phases = new ConfiguringRunner("GNU", "13.2.0")
        {
            Reads = [],
            Target = $$"""{ "sources": [ { "path": "{{generated.Replace('\\', '/')}}", "isGenerated": true } ] }""",
        };
        var files = dangling ? new LinkToNothingAt(factory.FileSystem, generated) : factory.FileSystem;

        Task<BuildResult> BuildAsync(IProcessRunner runner)
            => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: runner, fileSystem: files));

        Directory.CreateDirectory(temp.Combine("elsewhere"));
        await File.WriteAllTextAsync(generated, "made", token);
        await BuildAsync(phases);
        LeaveCache(request, "Unix Makefiles");

        // One that did not finish keeps what it found.
        Assert.Equal(LegVerdict.Failed, (await BuildAsync(new ScriptedPhases(buildExitCode: 1))).Verdict.Verdict);
        Assert.Equal(File.GetLastWriteTimeUtc(generated), FilesFound.In(factory.FileSystem, temp.Path, request.BuildDirectory)!.Files[generated]);
    }

    /// <summary>
    /// Where what a build makes cannot be looked through for what may include it, or this build would not make again what
    /// may, it starts from clean at once, which says why; and where it is stopped before it has, the next one does.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task WhereWhatABuildMakesCannotBeLookedInto_ItStartsFromClean(bool elsewhere, bool stopped)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var making = false;
        var info = Path.Combine(request.BuildDirectory, "CMakeFiles", "app.dir", "DependInfo.cmake");
        var phases = new ConfiguringRunner("GNU", "13.2.0")
        {
            Reads = [],
            Configuring = () =>
            {
                if (making)
                {
                    making = false;
                    File.WriteAllText(Path.Combine(request.BuildDirectory, "config.h"), string.Empty);

                    if (!elsewhere)
                    {
                        File.WriteAllText(info, "set(CMAKE_DEPENDS_CHECK_C \"a\")");
                    }
                }
            },
        };

        Task<BuildResult> BuildAsync(IFileSystem? fileSystem = null)
            => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases, fileSystem: fileSystem));

        await EditAsync(temp, "src/app.cpp", "#include \"config.h\"\n", HoursFromNow(-1), token);
        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveCompile(request, "Unix Makefiles", "../elsewhere/app.o", "src/app.cpp", "-I.");
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        making = true;

        var expected = elsewhere
            ? NotMadeAgain($"'build/{request.Variant.DirectoryName}/config.h' came", "../elsewhere/app.o")
            : "what this build made could not be told, nor whether what was compiled before would include it: "
                + $"'{info}' does not name what its target makes in rows of 2";

        if (stopped)
        {
            await Assert.ThrowsAsync<IOException>(() => BuildAsync(new StoppingAsItRemoves(factory.FileSystem, Path.Combine(request.BuildDirectory, BuildRecord.FileName), request.TreeRoot)));
        }

        var result = await BuildAsync();

        Assert.Equal((LegVerdict.Passed, expected), (result.Verdict.Verdict, result.RebuiltFromClean));
        Assert.Null((await BuildAsync()).RebuiltFromClean);
    }

    /// <summary>
    /// Nothing lists what is below a link to a directory, so one of the tree's that came, or is gone, starts the build from
    /// clean, wherever it leads. Nothing is told of one into a leg's build, or the harness's own directory, nor of one git
    /// is told to ignore, be it a link git lists or a junction, which git on Windows takes for a directory; and one to a
    /// file, to nothing, or to a place the isolation hides, which is not there, leads to none.
    /// </summary>
    [Theory]
    [InlineData("outside", true)]
    [InlineData("hidden", false)]
    [InlineData("nothing", false)]
    [InlineData("build/other/gen", false)]
    [InlineData(".harness-config/runs", false)]
    [InlineData("ignored", false)]
    [InlineData("ignored symbolic link", false)]
    [InlineData("file", false)]
    public async Task ALinkToADirectoryThatCameOrIsGone_StartsItsBuildFromClean(string to, bool counts)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };
        var target = to.Contains('/', StringComparison.Ordinal) ? temp.Combine(to.Split('/')) : outside.Combine("held");
        var link = temp.Combine("src", "chosen");

        if (to != "nothing")
        {
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "first.h"), string.Empty);
        }

        temp.WriteFile(".gitignore", to.StartsWith("ignored", StringComparison.Ordinal) ? "build/\n.harness-config/\nsrc/chosen\n" : "build/\n.harness-config/\n");

        if (to.StartsWith("build/", StringComparison.Ordinal))
        {
            temp.WriteFile(Path.Combine("build", "other", BuildRecord.FileName), "clean\nother\n");
        }

        async Task<string?> RebuiltAsync()
        {
            LeaveCache(request);

            using var held = to == "hidden" ? TestIsolation.Hiding(outside.Path) : null;

            return (await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases))).RebuiltFromClean;
        }

        var expected = counts ? "a link to a directory that came, or is gone: 'src/chosen', and nothing lists what can be found below one" : null;

        await RebuiltAsync();
        Assert.Null(await RebuiltAsync());

        if (to == "file")
        {
            TestLinks.OrSkip(() => File.CreateSymbolicLink(link, Path.Combine(target, "first.h")));
        }
        else if (to is "nothing" or "ignored symbolic link")
        {
            TestLinks.OrSkip(() => Directory.CreateSymbolicLink(link, target));
        }
        else
        {
            TestLinks.DirectoryLink(link, target);
        }

        Assert.Equal(expected, await RebuiltAsync());
        Assert.Equal(to is "outside" or "hidden" or "nothing" or "file", BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Links.ContainsKey("src/chosen"));
        Assert.Null(await RebuiltAsync());

        // As a link, wherever it leads: asked of the file system, which on Unix answers "link" of one to nothing as well, where
        // Directory.Delete looks the path up through the link and finds no directory behind it.
        UnfollowedFiles.DeleteDirectory(factory.FileSystem, request.TreeRoot, link);

        Assert.Equal(expected, await RebuiltAsync());
        Assert.Null(await RebuiltAsync());
    }

    /// <summary>
    /// A file that came is found by each name that leads to it, whichever link is on the way: one of the tree's, one git is
    /// told to ignore, or one in the build directory; in what a compile looks in, or in the name that its text has; and
    /// where the file is generated, as where it is one of the tree's.
    /// </summary>
    [Theory]
    [InlineData("src/lib", "-I../../src", "lib/second.h", "held")]
    [InlineData("src/lib", "-I../../src/lib", "second.h", "held")]
    [InlineData("ignored/lib", "-I../../ignored", "lib/second.h", "held")]
    [InlineData("build/v/include/lib", "-Iinclude", "lib/second.h", "held")]
    [InlineData("build/v/include/lib", "-Iinclude", "lib/second.h", "build/v/gen")]
    public async Task AFileThatCame_IsFoundByEachNameThatLeadsToIt(string link, string flags, string name, string held)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var builds = link.StartsWith("build/", StringComparison.Ordinal);
        var generates = string.Empty;

        string Whole(string path) => temp.Combine([.. path.Split('/').Select(part => part == "v" ? request.Variant.DirectoryName : part)]);

        var phases = new ConfiguringRunner("GNU", "13.2.0")
        {
            Reads = [],
            Configuring = () =>
            {
                if (generates.Length > 0)
                {
                    File.WriteAllText(generates, string.Empty);
                }
            },
        };

        Task<BuildResult> BuildAsync() => BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));

        // To a directory that holds something, as git on Windows lists what is below one, and nothing of one to nothing.
        void Link()
        {
            Directory.CreateDirectory(Whole(held));
            File.WriteAllText(Path.Combine(Whole(held), "first.h"), string.Empty);
            Directory.CreateDirectory(Path.GetDirectoryName(Whole(link))!);
            TestLinks.DirectoryLink(Whole(link), Whole(held));
        }

        temp.WriteFile(".gitignore", "build/\n.harness-config/\nignored/\n");
        await EditAsync(temp, "src/app.cpp", $"#include <{name}>\n", HoursFromNow(-1), token);
        await BuildAsync();

        // One of the tree's that comes starts it from clean.
        if (!builds)
        {
            Link();
            await BuildAsync();
        }

        LeaveCache(request, "Unix Makefiles");

        if (builds)
        {
            Link();
        }

        var made = LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", flags);

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.True(File.Exists(made));

        var came = Path.Combine(Whole(held), "second.h");

        if (held == "held")
        {
            File.WriteAllText(came, string.Empty);
        }
        else
        {
            generates = came;
        }

        Assert.Null((await BuildAsync()).RebuiltFromClean);
        Assert.False(File.Exists(made));
    }

    /// <summary>
    /// What a configure says it read in a place the isolation hides is not there, whatever is: nothing it comes to changes
    /// what the build does; and no name counts that a file there holds which a compile says it read.
    /// </summary>
    [Fact]
    public async Task WhatABuildNamesInAHiddenPlace_IsNotThere()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var secret = outside.WriteFile("secret.h", "#include \"config.h\"\n");
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [secret.Replace('\\', '/')] };
        var cache = Path.Combine(request.BuildDirectory, BuildDirectoryGuard.CMakeCacheFileName);

        async Task<bool> KeepsItsCacheAsync(bool hidden)
        {
            LeaveCache(request, "Unix Makefiles");

            using var held = hidden ? TestIsolation.Hiding(outside.Path) : null;

            Assert.Null((await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases))).RebuiltFromClean);

            return File.Exists(cache);
        }

        Assert.False(await KeepsItsCacheAsync(hidden: true));
        Assert.Equal([BuildRecord.Absent], BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Configured!.Values.Distinct());
        Assert.True(await KeepsItsCacheAsync(hidden: true));

        File.Delete(secret);
        Assert.True(await KeepsItsCacheAsync(hidden: true));

        File.WriteAllText(secret, "#include \"config.h\"\n");
        File.SetLastWriteTimeUtc(secret, HoursFromNow(-1));
        Assert.False(await KeepsItsCacheAsync(hidden: false));
        Assert.True(await KeepsItsCacheAsync(hidden: false));

        phases.Reads = [];
        Assert.True(await KeepsItsCacheAsync(hidden: false));

        foreach (var hidden in new[] { true, false })
        {
            LeaveCache(request, "Unix Makefiles");

            var made = LeaveCompile(request, "Unix Makefiles", "obj/app.o", "src/app.cpp", "-I../../src", reads: secret);

            Assert.True(await KeepsItsCacheAsync(hidden));

            var came = temp.WriteFile(Path.Combine("src", "config.h"));

            Assert.True(await KeepsItsCacheAsync(hidden));
            Assert.Equal(hidden, File.Exists(made));

            File.Delete(came);
            Assert.True(await KeepsItsCacheAsync(hidden));
        }
    }

    /// <summary>
    /// Nothing is there of a file in a place the isolation hides, though git lists it: nothing is kept of how big it is, or
    /// of what one that says what there is to build holds, and none of it changes what the build does. One of the build's
    /// own inputs that a link leads into such a place is not there either.
    /// </summary>
    [Fact]
    public async Task WhatGitListsInAHiddenPlace_IsNotThere()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0") { Reads = [] };

        async Task<BuildResult> BuildAsync()
        {
            LeaveCache(request);

            using var held = TestIsolation.Hiding(temp.Combine("keys"), outside.Path);

            return await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 0, phases: phases));
        }

        temp.WriteFile("keys/key.txt", "secret");
        temp.WriteFile("keys/key.cmake", "secret($ENV{SECRET})");
        await BuildAsync();

        var kept = BuildRecord.In(factory.FileSystem, request.BuildDirectory)!;

        Assert.Equal((LegVerdict.Passed, null), (await BuildAsync() is var built ? built.Verdict.Verdict : default, built.RebuiltFromClean));
        Assert.Contains("VERSION", kept.Tree!.Keys);
        Assert.DoesNotContain(kept.Tree.Keys.Concat(kept.Defined!.Keys), path => path.StartsWith("keys", StringComparison.Ordinal));

        temp.WriteFile("keys/key.cmake", "another");
        temp.WriteFile("keys/more.cmake", "more");
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        var secret = outside.WriteFile("app.cpp", "secret");

        Directory.Delete(temp.Combine("src"), recursive: true);
        TestLinks.DirectoryLink(temp.Combine("src"), outside.Path);
        await BuildAsync();

        Assert.DoesNotContain(
            FileContentHash.Of(await File.ReadAllBytesAsync(secret, token)),
            await File.ReadAllTextAsync(Path.Combine(request.BuildDirectory, BuildRecord.FileName), token),
            StringComparison.Ordinal);
    }

    /// <summary>What <c>ninja -t deps</c> says of <paramref name="output"/>, compiled from <paramref name="source"/> alone.</summary>
    private static string Compiled(BuildRequest request, string output, string source)
        => $"obj/{output}: #deps 1, deps mtime 1 (VALID)\n    {Path.Combine(request.TreeRoot, source).Replace('\\', '/')}\n";

    /// <summary>
    /// Leaves one compile of <paramref name="source"/> as <paramref name="generator"/>'s build tool keeps it, with the
    /// <paramref name="output"/> it made an hour ago: what it read is its source, or <paramref name="reads"/> too, and with
    /// make that is one <paramref name="target"/>'s in the build that is <paramref name="below"/> the leg's, and can be what
    /// <paramref name="cl"/> said that it read, which is neither.
    /// </summary>
    private static string LeaveCompile(
        BuildRequest request,
        string? generator,
        string output,
        string source,
        string flags,
        string below = "",
        string target = "app",
        string? reads = null,
        bool cl = false)
    {
        var build = Path.Combine(request.BuildDirectory, below);
        var whole = Path.Combine(request.TreeRoot, source).Replace('\\', '/');
        var made = Path.GetFullPath(generator?.StartsWith("Ninja", StringComparison.Ordinal) == true || !output.Contains('/', StringComparison.Ordinal) ? "obj/" + output : output, build);

        if (generator?.StartsWith("Ninja", StringComparison.Ordinal) == true)
        {
            Write(NinjaDependencyCheck.RecordsFileName, string.Empty);
            Write(
                NinjaDependencyCheck.ManifestFileName,
                $"rule cc\n  deps = gcc\n  command = c++ -I{Path.Combine(request.TreeRoot, "src").Replace('\\', '/')} -c $in\nbuild obj/{output}: cc {whole.Replace(":", "$:", StringComparison.Ordinal).Replace(" ", "$ ", StringComparison.Ordinal)}\n");
        }
        else if (generator?.Contains("Makefiles", StringComparison.Ordinal) == true)
        {
            var kept = $"CMakeFiles/{target}.dir/";
            var relative = Path.GetRelativePath(build, made).Replace('\\', '/');
            var targets = Path.Combine(build, "CMakeFiles", "TargetDirectories.txt");

            Write("CMakeFiles/TargetDirectories.txt", (File.Exists(targets) ? File.ReadAllText(targets) : string.Empty) + $"{Path.Combine(build, kept).Replace('\\', '/')}\n");

            Write(kept + "DependInfo.cmake", $"set(CMAKE_DEPENDS_DEPENDENCY_FILES\n  \"{whole}\" \"{relative}\" \"{(cl ? "msvc" : "gcc")}\" \"{kept}app.o.d\"\n  )\n");
            Write(kept + "app.o.d", cl ? string.Empty : $"{relative}: {Spelled(whole)}{(reads is null ? string.Empty : " " + Spelled(reads.Replace('\\', '/')))}\n");
            Write(kept + "build.make", $"\tc++ -I\"{Path.Combine(request.TreeRoot, "src").Replace('\\', '/')}\" {flags} -c \"{whole}\"\n");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(made)!);
        File.WriteAllText(made, "of an earlier build");
        File.SetLastWriteTimeUtc(made, HoursFromNow(-1));

        return made;

        static string Spelled(string path) => path.Replace(" ", "\\ ", StringComparison.Ordinal);

        void Write(string name, string content)
        {
            var file = Path.GetFullPath(name, build);

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }
    }

    /// <summary>
    /// A directory that is to start from clean loses its record before anything else there, so where that is stopped part
    /// way what is left is of no build that is known: the next build starts from clean, and tests that run without one
    /// prove nothing, though what an earlier build came to is still there.
    /// </summary>
    [Fact]
    public async Task ADirectoryStoppedAsItIsRemoved_IsOfNoBuildThatIsKnown()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        await BuildOnceAsync(factory, request, token);
        Assert.Null(await Service(factory, exitCode: 0).UnprovedAsync(Config(), request, token));

        var other = request with { Project = new ProjectConfig { Name = "app", Type = "cmake", Path = ".", BuildOutputs = request.Project.BuildOutputs, CacheVars = { ["Other"] = "1" } } };
        var stopping = new StoppingAsItRemoves(factory.FileSystem, request.BuildDirectory);

        await Assert.ThrowsAsync<IOException>(() => BuildOnceAsync(factory, other, token, Service(factory, exitCode: 0, fileSystem: stopping)));
        Assert.False(File.Exists(RecordOf(request, temp)));
        Assert.NotNull(BuildProof.Of(factory.FileSystem, temp.Path, request.BuildDirectory, "app"));

        Assert.StartsWith(
            "nothing says what the last build of project 'app' where they run came to or was given, ",
            await Service(factory, exitCode: 0).UnprovedAsync(Config(), request, token),
            StringComparison.Ordinal);
        Assert.NotNull((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
    }

    /// <summary>
    /// A directory that holds only what the harness keeps there, as tests run without building where nothing is built leave
    /// it, holds nothing a build left: the first build there starts from nothing, and gives no reason to.
    /// </summary>
    [Fact]
    public async Task ADirectoryThatHoldsOnlyWhatTheHarnessKeeps_IsOneNothingIsBuiltIn()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] } };

        new MSBuildWitness(factory.FileSystem, temp.Path, request.BuildDirectory, temp.Combine("App.slnx")).BeginTests("test");

        Assert.NotEmpty(Directory.GetFiles(request.BuildDirectory, "*", SearchOption.AllDirectories));
        Assert.Null(await Service(factory, exitCode: 0).UnprovedAsync(Config(), request, token));
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
    }

    /// <summary>
    /// A .NET build starts from clean where a response file MSBuild reads unasked says otherwise than it did for the last
    /// build there: one added, changed or gone, or one it names. One that cannot all be told starts each build from clean
    /// until it can be, and the first after that too, though it is gone: what the last build was given is not known.
    /// </summary>
    [Fact]
    public async Task ADotnetBuildWhoseResponseFilesSayOtherwise_StartsFromClean()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with
        {
            Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "src/App.csproj", BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] },
        };

        async Task ExpectAsync(string changed)
        {
            Assert.StartsWith($"a build given otherwise: {changed} is not as the last build here recorded it", (await BuildOnceAsync(factory, request, token)).RebuiltFromClean, StringComparison.Ordinal);
            Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        }

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        temp.WriteFile("Directory.Build.rsp", "-p:Edition=pro");
        await ExpectAsync("its Directory.Build.rsp");

        temp.WriteFile("Directory.Build.rsp", "@more.rsp");
        temp.WriteFile("more.rsp", "-p:Edition=pro");
        await ExpectAsync("its Directory.Build.rsp");

        temp.WriteFile("more.rsp", "-p:Edition=free");
        await ExpectAsync("its Directory.Build.rsp");

        var beside = temp.WriteFile(Path.Combine("src", "MSBuild.rsp"), "-v:m");
        await ExpectAsync("its MSBuild.rsp");

        File.Delete(beside);
        await ExpectAsync("its MSBuild.rsp");

        File.Delete(temp.Combine("more.rsp"));

        foreach (var _ in new[] { 1, 2 })
        {
            Assert.Equal(
                "a build given what cannot all be told: its Directory.Build.rsp, as a file that says it cannot be read, so nothing "
                + "here can say it is what the last build here was given",
                (await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
        }

        File.Delete(temp.Combine("Directory.Build.rsp"));
        await ExpectAsync("its Directory.Build.rsp");
    }

    /// <summary>
    /// Two .NET projects built alike in one directory go on from each other's builds, and what MSBuild says each made is
    /// kept apart: building one leaves what its tests are held to as it was for the other.
    /// </summary>
    [Fact]
    public async Task ProjectsThatShareADirectory_GoOnFromEachOthersBuilds_EachHeldToItsOwn()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var app = tracked with { Project = new ProjectConfig { Name = "app", Type = "dotnet", Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] } };
        var tool = tracked with { Project = new ProjectConfig { Name = "tool", Type = "dotnet", Path = "Tool.slnx", BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] } };

        string? UnprovedOf(BuildRequest of)
            => new MSBuildWitness(factory.FileSystem, temp.Path, of.BuildDirectory, temp.Combine(of.Project.Path)).Unproved("test", [], new Dictionary<string, string?>());

        foreach (var request in new[] { app, tool, app, tool })
        {
            Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
            Assert.DoesNotContain("no build of", UnprovedOf(request), StringComparison.Ordinal);
        }

        Assert.Equal(LegVerdict.Failed, (await BuildOnceAsync(factory, tool, token, Service(factory, exitCode: 2))).Verdict.Verdict);
        Assert.StartsWith("no build of ", UnprovedOf(tool), StringComparison.Ordinal);
        Assert.DoesNotContain("no build of", UnprovedOf(app), StringComparison.Ordinal);
    }

    /// <summary>
    /// A .NET build has MSBuild say what it makes, and leave what every leg builds out of what a project takes by itself:
    /// each directory a leg's settings name, its own, and each a build recorded itself in, and no other below build. It has
    /// nothing said of it until it has passed, and what MSBuild says there is no part of what it left. A CMake build starts
    /// with none of it.
    /// </summary>
    [Theory]
    [InlineData("dotnet")]
    [InlineData("cmake")]
    public async Task ADotnetBuild_HasMSBuildSayWhatItMakes_AndLeaveOutWhatLegsBuild(string type)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var project = new ProjectConfig { Name = "app", Type = type, Path = "App.slnx", BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] };
        var request = tracked with { Project = project };
        var config = new HarnessConfig
        {
            Defaults = new HarnessDefaults { StallSeconds = 0 },
            Projects = [project],
            BuildConfigs = { ["never"] = new BuildConfiguration() },
            Legs = { ["unbuilt"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "never" } },
        };
        var unbuilt = VariantKey.For(config, config.Legs["unbuilt"], PlatformNames.Linux).DirectoryUnder(temp.Path);

        temp.WriteFile(Path.Combine("build", "removed-leg", BuildRecord.FileName), "clean\nremoved-leg\n");
        temp.WriteFile(Path.Combine("build", "mine", "Rules.cs"), "class Rules { }");

        var witness = new MSBuildWitness(factory.FileSystem, temp.Path, request.BuildDirectory, temp.Combine("App.slnx"));
        var saved = MSBuildWitness.SavedOf(temp.Path, request.BuildDirectory, temp.Combine("App.slnx"));
        var runner = new Seeing(started => Assert.False(Directory.Exists(saved), string.Join(' ', started.Arguments)));

        foreach (var exitCode in new[] { 0, 0, 2 })
        {
            runner.ExitCode = exitCode;
            await Service(factory, exitCode: 0, phases: runner).BuildAsync(config, request, token);

            Assert.Equal(type == "dotnet" && exitCode == 0, Directory.Exists(saved));

            // What it left, and the record, and nothing of what MSBuild says, whose targets file alone is longer.
            Assert.InRange(BuildRecord.In(factory.FileSystem, request.BuildDirectory)!.Bytes!.Value, "built".Length, MSBuildWitness.Targets.Length - 1);
        }

        Assert.All(runner.Started, started =>
        {
            var said = started.Environment.GetValueOrDefault(MSBuildWitness.Imports);

            if (type == "cmake")
            {
                Assert.Null(said);
                Assert.DoesNotContain(started.Arguments, argument => argument.Contains("DssHarness", StringComparison.Ordinal));
                Assert.False(Directory.Exists(Path.Combine(request.BuildDirectory, MSBuildWitness.DirectoryName)));

                return;
            }

            Assert.Equal(witness.MadeArgument, started.Arguments[^1]);
            Assert.Equal(MSBuildWitness.Targets, File.ReadAllText(said!));
            Assert.Equal(
                new[] { request.BuildDirectory, unbuilt, temp.Combine("build", "removed-leg") }.Select(directory => Path.Combine(directory, "**")).Order(StringComparer.Ordinal),
                started.Environment["DssHarnessLegsBuilds"]!.Split(';').Order(StringComparer.Ordinal));
        });
    }

    /// <summary>
    /// Tests run on what is built without building it prove nothing where the last build of their project there did not
    /// pass, or where what says which tests there are has changed since: a file of the build changed, gone, or added, git
    /// tracking it or not - and no more once it is what it was. What a test or the code is written in is none of it, nor a
    /// file git ignores. Where nothing was built, nothing is said; Dart's tests need no build.
    /// </summary>
    [Theory]
    [InlineData("cmake", "CMakeLists.txt", "tests/CMakeLists.txt")]
    [InlineData("dotnet", "App.csproj", "tests/T.csproj")]
    [InlineData("dart", "pubspec.yaml", null)]
    public async Task TestsOfABuildTheTreeHasMovedPast_ProveNothing_SayingWhatMoved(string type, string defining, string? added)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Project = new ProjectConfig { Name = "app", Type = type, Path = ".", BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] } };

        temp.WriteFile(defining, "as it was");
        temp.WriteFile("VERSION", "1, in a file of no kind");
        temp.WriteFile(".gitignore", "build/\nignored/\n.harness-config/\n");
        await factory.CommitAllAsync(temp.Path, "what says which tests there are", token);

        Task<string?> UnprovedAsync() => Service(factory, exitCode: 0).UnprovedAsync(Config(), request, token);

        async Task ExpectAsync(params string[] changed) => Assert.Equal(
            changed.Length == 0 || added is null ? null
                : "what says which tests there are has changed since the last build of project 'app' where they run, and a test "
                    + $"added since is in no build: {string.Join(", ", changed)}; build the leg",
            await UnprovedAsync());

        Assert.Null(await UnprovedAsync());

        await BuildOnceAsync(factory, request, token);
        await EditAsync(temp, "src/app.cpp", "int main(){ return 1; }\n", HoursFromNow(1), token);
        temp.WriteFile(Path.Combine("ignored", Path.GetFileName(defining)), "another");
        temp.WriteFile("VERSION", "2");
        await ExpectAsync();

        temp.WriteFile(defining, "as it is now");
        await ExpectAsync(defining);

        var extra = temp.WriteFile(added ?? "tests/none", "a test more");

        await ExpectAsync(defining, added ?? "");

        File.Delete(temp.Combine(defining));
        await ExpectAsync(defining, added ?? "");

        temp.WriteFile(defining, "as it was");
        File.Delete(extra);
        await ExpectAsync();

        // Built since with one more: what is told is told of the last build, whichever way it ended.
        temp.WriteFile(added ?? "tests/none", "a test more");
        await BuildOnceAsync(factory, request, token, Service(factory, exitCode: 2));

        Assert.Equal(
            added is null ? null : "the last build of project 'app' where they run came to 'failed', so what they run can be what an earlier one left; build the leg",
            await UnprovedAsync());

        await BuildOnceAsync(factory, request, token);
        await ExpectAsync();

        // Gone as it was built, and so from what git tracks since: that is the same tree.
        File.Delete(temp.Combine(defining));
        await BuildOnceAsync(factory, request, token);
        await factory.CommitAllAsync(temp.Path, "gone", token);
        await ExpectAsync();
    }

    /// <summary>
    /// Tests run without building prove nothing where a build would now be given otherwise than the last one of their
    /// project was, or asked to build something else - its targets, or its file - or where what it would be given cannot
    /// be told; and no more once it is what it was. Another project built there, though it passes and is given the same,
    /// says nothing of theirs.
    /// </summary>
    [Theory]
    [InlineData("cmake")]
    [InlineData("dotnet")]
    public async Task TestsOfABuildGivenOtherwise_ProveNothing_SayingWhatChanged(string type)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);

        BuildRequest Of(string name, string path = ".", params string[] targets) => tracked with
        {
            Project = new ProjectConfig { Name = name, Type = type, Path = path, Targets = [.. targets], BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] },
        };

        Task<string?> UnprovedAsync(BuildRequest request, HarnessConfig? config = null) => Service(factory, exitCode: 0).UnprovedAsync(config ?? Config(), request, token);

        async Task ExpectAsync(string changed, BuildRequest request, HarnessConfig? config = null) => Assert.Equal(
            $"{changed} is not as the last build of project 'app' where they run recorded it, so a build would make other than "
            + "what they run; build the leg",
            await UnprovedAsync(request, config));

        var app = Of("app", ".", "a");

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, app, token)).Verdict.Verdict);
        Assert.Null(await UnprovedAsync(app));

        await ExpectAsync("what it builds", Of("app", ".", "a", "b"));
        await ExpectAsync("what it builds", Of("app", "other", "a"));
        await ExpectAsync($"the variable '{EnvironmentVariables.NameOn(new HostPlatform().Current, "Flavor")}'", app with { LegEnvironment = new LegEnvironment(new Dictionary<string, string> { ["Flavor"] = "x" }, []) });
        await ExpectAsync("its developer environment", app with { DeveloperEnvironment = new DeveloperEnvironmentFact("vs", "D:/VS", "17.1", "14.2", "amd64") });

        var config = Config();

        config.BuildConfigs[app.Variant.Config] = new BuildConfiguration { CmakeBuildType = "Other", DotnetConfiguration = "Other" };
        await ExpectAsync("what its arguments choose", app, config);

        // Another project's build there, and then this one's, which fails, and the other's again.
        var tool = Of("tool", ".", "b");

        Assert.Equal(
            "nothing says what the last build of project 'tool' where they run came to or was given, as no build of it this "
            + "version made is recorded there, so what they run can be of any tree; build the leg",
            await UnprovedAsync(tool));
        Assert.Null((await BuildOnceAsync(factory, tool, token)).RebuiltFromClean);
        Assert.Null(await UnprovedAsync(tool));
        Assert.Null(await UnprovedAsync(app));

        await BuildOnceAsync(factory, app, token, Service(factory, exitCode: 0, phases: new Seeing(_ => { }) { ExitCode = 2 }));
        Assert.Null((await BuildOnceAsync(factory, tool, token)).RebuiltFromClean);
        Assert.Null(await UnprovedAsync(tool));
        Assert.StartsWith("the last build of project 'app' where they run came to 'failed', ", await UnprovedAsync(app), StringComparison.Ordinal);
    }

    /// <summary>
    /// Tests run without building prove nothing where another project was built there since, of files that said otherwise,
    /// though those say now what they said for their own project's build: it can have made what they run.
    /// </summary>
    [Theory]
    [InlineData("cmake", "CMakeLists.txt")]
    [InlineData("dotnet", "Directory.Build.props")]
    public async Task TestsOfABuild_ThatAnotherWasBuiltOver_OfOtherFiles_ProveNothing(string type, string defining)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);

        BuildRequest Of(string name) => tracked with
        {
            Project = new ProjectConfig { Name = name, Type = type, Path = ".", BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] },
        };

        Task<string?> UnprovedAsync(string name) => Service(factory, exitCode: 0).UnprovedAsync(Config(), Of(name), token);

        await EditAsync(temp, defining, "one", HoursFromNow(1), token);
        await BuildOnceAsync(factory, Of("app"), token);
        Assert.Null(await UnprovedAsync("app"));

        // A .NET one starts from clean for it, which leaves nothing that says what the first project's build came to.
        var startsFromClean = type == "dotnet";

        await EditAsync(temp, defining, "two", HoursFromNow(2), token);
        Assert.Equal(startsFromClean, (await BuildOnceAsync(factory, Of("tool"), token)).RebuiltFromClean is not null);
        await EditAsync(temp, defining, "one", HoursFromNow(3), token);

        const string Nothing = "nothing says what the last build of project 'app' where they run came to or was given, as no build of it "
            + "this version made is recorded there, so what they run can be of any tree; build the leg";

        Assert.Equal(
            startsFromClean
                ? Nothing
                : "what says which tests there are said otherwise when another project was last built where they run, which can "
                    + $"have made what they run: {defining}; build the leg",
            await UnprovedAsync("app"));

        Assert.Equal(startsFromClean, (await BuildOnceAsync(factory, Of("tool"), token)).RebuiltFromClean is not null);
        Assert.Equal(startsFromClean ? Nothing : null, await UnprovedAsync("app"));
    }

    /// <summary>
    /// Tests run without building are held to what each configure read: their own project's last, though another's since
    /// read none of it, and that one's too, which is what their directory was configured by.
    /// </summary>
    [Fact]
    public async Task TestsOfABuild_AreHeldToWhatTheirOwnConfigureRead_AndTheLastOneThere()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var phases = new ConfiguringRunner("GNU", "13.2.0");

        BuildRequest Of(string name) => tracked with
        {
            Project = new ProjectConfig { Name = name, Type = "cmake", Path = ".", BuildOutputs = tracked.Project.BuildOutputs },
        };

        Task<string?> UnprovedAsync() => Service(factory, exitCode: 0).UnprovedAsync(Config(), Of("app"), token);

        foreach (var name in new[] { "app", "tool" })
        {
            File.SetLastWriteTimeUtc(temp.WriteFile(name + ".txt", "1"), HoursFromNow(-1));
            phases.Reads = [name + ".txt"];
            LeaveCache(tracked);
            Assert.Null((await BuildOnceAsync(factory, Of(name), token, Service(factory, exitCode: 0, phases: phases))).RebuiltFromClean);
        }

        Assert.Null(await UnprovedAsync());

        foreach (var (name, said) in new[]
        {
            ("app", "what says which tests there are has changed since the last build of project 'app' where they run, and a test "
                + "added since is in no build: app.txt; build the leg"),
            ("tool", "what says which tests there are said otherwise when another project was last built where they run, which "
                + "can have made what they run: tool.txt; build the leg"),
        })
        {
            temp.WriteFile(name + ".txt", "2");
            Assert.Equal(said, await UnprovedAsync());

            temp.WriteFile(name + ".txt", "1");
            Assert.Null(await UnprovedAsync());
        }
    }

    /// <summary>
    /// Tests run without building prove nothing where nothing says what they run on: a build that never finished; files
    /// that could not be told; a directory an earlier version built, or that holds files no record is of. One that holds
    /// none is nothing to doubt.
    /// </summary>
    [Theory]
    [InlineData("verdict", "the last build of project 'app' where they run never finished, so what they run can be what an earlier one left; build the leg")]
    [InlineData("defined", "the files that say which tests there are could not be told, for the last build of project 'app' where they run or now, so nothing says that build made them all; build the leg")]
    [InlineData("earlier", "nothing says what the last build of project 'app' where they run came to or was given, as no build of it this version made is recorded there, so what they run can be of any tree; build the leg")]
    [InlineData("unrecorded", "nothing says what the last build of project 'app' where they run came to or was given, as no build of it this version made is recorded there, so what they run can be of any tree; build the leg")]
    [InlineData("nothing", null)]
    public async Task WhatNothingSaysOfABuild_IsSaidOfItsTests(string left, string? said)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal("app", request.Project.Name);
        await BuildOnceAsync(factory, request, token);

        var proofs = Path.Combine(request.BuildDirectory, BuildProof.DirectoryName);
        var proof = BuildProof.Of(factory.FileSystem, temp.Path, request.BuildDirectory, "app")!;

        Assert.Equal("passed", proof.Verdict);
        Assert.Empty(proof.Defined!);
        Assert.Null(await Service(factory, exitCode: 0).UnprovedAsync(Config(), request, token));

        switch (left)
        {
            case "verdict":
                (proof with { Verdict = null }).Write(factory.FileSystem, temp.Path, request.BuildDirectory);
                break;

            case "defined":
                (proof with { Defined = null }).Write(factory.FileSystem, temp.Path, request.BuildDirectory);
                break;

            case "earlier":
                Directory.Delete(proofs, recursive: true);
                break;

            case "unrecorded":
                Directory.Delete(proofs, recursive: true);
                File.Delete(RecordOf(request, temp));
                break;

            default:
                Directory.Delete(request.BuildDirectory, recursive: true);
                break;
        }

        Assert.Equal(said, await Service(factory, exitCode: 0).UnprovedAsync(Config(), request, token));
    }

    /// <summary>What a build records of its project, for tests run without building, is said as it begins, and how it ended as it ends.</summary>
    [Fact]
    public async Task ABuildUnderWay_IsRecordedAsOneThatHasNotFinished()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);
        var runner = new Seeing(_ => Assert.Null(BuildProof.Of(factory.FileSystem, temp.Path, request.BuildDirectory, request.Project.Name)!.Verdict));

        foreach (var (exitCode, verdict) in new[] { (0, "passed"), (2, "failed"), (0, "passed") })
        {
            runner.ExitCode = exitCode;
            await Service(factory, exitCode: 0, phases: runner).BuildAsync(Config(), request, token);

            Assert.Equal(verdict, BuildProof.Of(factory.FileSystem, temp.Path, request.BuildDirectory, request.Project.Name)!.Verdict);
        }

        Assert.NotEmpty(runner.Started);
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
        LeaveCache(request);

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
        LeaveCache(request);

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
    /// Only a CMake build is read for what ninja said: a dotnet build that exits 1 without a word of ninja's, as MSBuild ends
    /// one that failed, is failed, though a CMake cache in the directory it builds in names ninja.
    /// </summary>
    [Fact]
    public async Task ABuildOfAnotherKind_IsFailed_ThoughACMakeCacheWhereItBuildsNamesNinja()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (_, factory) = await TrackedWithFactoryAsync(temp, token);
        var request = Request(temp, [App]);
        var buildDirectory = request.Variant.DirectoryUnder(temp.Path);

        var building = Service(
            factory,
            exitCode: 0,
            phases: new Seeing(_ => File.WriteAllText(
                Path.Combine(buildDirectory, BuildDirectoryGuard.CMakeCacheFileName),
                "CMAKE_GENERATOR:INTERNAL=Ninja\n")) { ExitCode = 1 });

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
        LeaveCache(request);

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
        LeaveCache(request);

        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);
    }

    /// <summary>
    /// After a build that never finished, and so recorded no newest file, the directory is read for its
    /// own; one that cannot be read leaves nothing to date a change against, which rebuilds from clean
    /// for that reason alone, and says so. The decision reads it only where an input changed; where none
    /// did, a CMake one is read for what is there before this build makes more, and starts from clean
    /// where that cannot be, and any other is kept, and the one walk of it is the build's own, as it ends. What a CMake
    /// one made that is not its own is told of one more, where nothing had it read since it was built.
    /// </summary>
    [Theory]
    [InlineData("cmake", true)]
    [InlineData("cmake", false)]
    [InlineData("dotnet", true)]
    [InlineData("dotnet", false)]
    public async Task AnUnreadableBuildDirectory_RebuildsFromClean_WhereItIsRead(string type, bool changed)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token, [".cpp"]);
        var request = tracked with
        {
            Project = new ProjectConfig { Name = "app", Type = type, Path = ".", BuildOutputs = tracked.Project.BuildOutputs, RebuildableFormats = [".cpp"] },
        };

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            // One of .NET's as it waits for its process slot: once begun, it is started from clean whatever changed.
            async Task<Admission?> Waiting(string phase, CancellationToken stop)
            {
                await limit.CancelAsync();
                stop.ThrowIfCancellationRequested();
                return null;
            }

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => Service(factory, exitCode: 0, phases: new ConfiguringRunner("GNU", "13.2.0", building: limit.Cancel) { Reads = [] })
                    .BuildAsync(Config(), type == "cmake" ? request : request with { ProcessSlot = Waiting }, limit.Token));
        }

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
            Assert.Equal(
                type == "cmake"
                    ? "an unreadable build directory: what it holds, and what its rules make there, could not be read: "
                        + UnreadableBuildDirectory.Refusal.TrimEnd('.')
                    : null,
                again.RebuiltFromClean);
        }

        // One before it builds, where there is one; what CMake made that is not its own; and the build's own as it ended.
        Assert.Equal(type == "cmake" ? 3 : changed ? 2 : 1, unreadable.Walks);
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
        LeaveCache(request);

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
    /// A source of a submodule is an input of the build as one of the tree's own is, by the submodule's own index: moved
    /// while a build ran, that build is of no tree, and one whose date hides that it changed has the next start from clean.
    /// By the tree's index alone it was watched by nothing.
    /// </summary>
    [Fact]
    public async Task ASourceOfASubmodule_IsAnInputOfTheBuild()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Directory.CreateDirectory(temp.Combine("libs", "inner"));
        await File.WriteAllTextAsync(temp.Combine("libs", "inner", "lib.cpp"), "int lib();\n", token);
        await factory.InitializeGitRepositoryAsync(temp.Combine("libs", "inner"), token);
        await factory.CommitAllAsync(temp.Combine("libs", "inner"), "the library", token);
        await factory.CommitAllAsync(temp.Path, "a submodule", token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);
        Assert.Null((await BuildOnceAsync(factory, request, token)).RebuiltFromClean);

        await EditAsync(temp, "libs/inner/lib.cpp", "int changed();\n", HoursFromNow(-2.0), token);
        Assert.StartsWith(
            "a change a build system could miss: 'libs/inner/lib.cpp' differs from what this directory was last given to build",
            (await BuildOnceAsync(factory, request, token)).RebuiltFromClean,
            StringComparison.Ordinal);

        var editing = Service(
            factory,
            exitCode: 0,
            phases: new ScriptedPhases(building: () => File.WriteAllText(temp.Combine("libs", "inner", "lib.cpp"), "int moved();\n")));

        Assert.Equal(LegVerdict.InputsMoved, (await BuildOnceAsync(factory, request, token, editing)).Verdict.Verdict);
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

        await KeepInRecordAsync(RecordOf(request, temp), line => !line.StartsWith("in ", StringComparison.Ordinal), token);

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

        await File.WriteAllTextAsync(record, EarlierRecord.Unordered(await File.ReadAllTextAsync(record, token)), token);

        var again = await BuildOnceAsync(factory, request, token);

        Assert.NotNull(again.RebuiltFromClean);
        Assert.StartsWith("an unordered build:", again.RebuiltFromClean, StringComparison.Ordinal);
    }

    /// <summary>
    /// A record that says neither when each input was written, as none could be dated, nor which file its
    /// build left newest is read as one a build that never finished left: an input whose content held
    /// keeps the directory, and one that changed is dated against the directory as it stands - kept where
    /// dated after it, started from clean where dated no later.
    /// </summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData(1.0, false)]
    [InlineData(-2.0, true)]
    public async Task ARecordThatDatesNothing_IsReadAsOneABuildThatNeverFinishedLeft(double? editedAt, bool rebuilds)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, request) = await TrackedTreeAsync(temp, token);

        Assert.Equal(LegVerdict.Passed, (await BuildOnceAsync(factory, request, token)).Verdict.Verdict);

        await KeepInRecordAsync(
            RecordOf(request, temp),
            line => !line.StartsWith("at ", StringComparison.Ordinal) && !line.StartsWith("newest ", StringComparison.Ordinal),
            token);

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

    /// <summary>What CMake's cache holds of a build of <paramref name="request"/> that <paramref name="generator"/> generated.</summary>
    private static string CacheOf(BuildRequest request, string generator = "Ninja")
        => $"CMAKE_HOME_DIRECTORY:INTERNAL={Path.GetFullPath(request.Project.Path, request.TreeRoot).Replace('\\', '/')}\nCMAKE_GENERATOR:INTERNAL={generator}\n";

    /// <summary>
    /// Leaves the cache a configure would where <paramref name="request"/>'s build left a directory, so that it says what
    /// built there, which compiled nothing: where none is there, nothing says that.
    /// </summary>
    private static void LeaveCache(BuildRequest request, string generator = "Ninja")
    {
        if (request.Project.Type == "cmake" && Directory.Exists(request.BuildDirectory))
        {
            File.WriteAllText(Path.Combine(request.BuildDirectory, BuildDirectoryGuard.CMakeCacheFileName), CacheOf(request, generator));
        }
    }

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

    /// <summary>Leaves in the record of a build the lines <paramref name="keeps"/> says.</summary>
    private static async Task KeepInRecordAsync(string record, Func<string, bool> keeps, CancellationToken cancellationToken)
    {
        var lines = await File.ReadAllLinesAsync(record, cancellationToken);
        var kept = lines.Where(keeps).ToList();

        Assert.True(kept.Count < lines.Length);
        await File.WriteAllTextAsync(record, string.Join('\n', kept) + "\n", cancellationToken);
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
    /// A file that a command of the project's own takes in is never passed over where the build's steps are not read: a leg Visual Studio builds says it of each file such a command lists, names, or finds in
    /// a directory it names, of a program of the build it runs that the change reaches, and of one that may be read only as a command runs; and of no other. CMake's own step, by which each project
    /// configures again, is none of them.
    /// </summary>
    /// <param name="changed">The changed file.</param>
    /// <param name="command">What the command runs, after its first lines.</param>
    /// <param name="said">How why nothing is told begins; null where the change is told to come to none.</param>
    /// <param name="notRead">How what is said to be unread begins, where that leaves no test to run.</param>
    /// <param name="targets">The targets CMake names.</param>
    /// <param name="after">What runs after the link, beside what copies.</param>
    /// <param name="depends">What of the build the command depends on beside the schema, and does not name.</param>
    [Theory]
    [InlineData("schema/table.schema", "tool -o table.h", "a command of the build takes in 'schema/table.schema', and what it makes of it is not read where generator 'Visual Studio 18 2026' builds the leg - MSBuild's records of 'calc.exe' are not beside its objects: with generator Ninja the tests of it alone run")]
    [InlineData("tools/rules.txt", "tool ROOT/tools/rules.txt", "a command of the build takes in 'tools/rules.txt', ")]
    [InlineData("tools/deep/rules.txt", "tool -DFROM=ROOT/tools", "a command of the build takes in 'tools/deep/rules.txt', ")]
    [InlineData("src/own.c", "BUILD/Debug/writer.exe table.h", "a command of the build runs 'writer.exe', which the change reaches, ")]
    [InlineData("notes.txt", "cmake -E cmake_transform_depfile VisualStudio table.d", "whether a command of the build, one of which says only as it runs what it read, takes in 'notes.txt' is not read ")]
    [InlineData("src/own.c", "cmake -E cmake_transform_depfile VisualStudio table.d", null, "whether a command of the build, one of which says only as it runs what it read, takes in a changed source, ")]
    [InlineData("src/own.c", "tool -o table.h", "a command of the build runs 'given.exe', which the change reaches, ", null, "calc", "Debug/given.exe")]
    [InlineData("notes.txt", "tool -o table.h", "whether a command of the build's target 'sharp', whose project is none of C or C++ that CMake names by it, takes in 'notes.txt' is not read ", null, "calc sharp")]
    [InlineData("src/other.c", "tool -o table.h", null, "whether a command of the build's target 'sharp', whose project is none of C or C++ that CMake names by it, takes in a changed source, ", "calc sharp")]
    [InlineData("data/limit.txt", "tool -o table.h", "a command of the build takes in 'data/limit.txt', ")]
    [InlineData("assets/deep/one.png", "tool -o table.h", "a command of the build takes in 'assets/deep/one.png', ")]
    [InlineData("src/one.cpp", "tool -o table.h", null, null, "calc", "table.txt", "cmake -D TEST_EXECUTABLE=BUILD/Debug/calc.exe -D TEST_WORKING_DIR=ROOT -P C:/cmake/GoogleTestAddTests.cmake")]
    [InlineData("README.md", "tool -o table.h", null, null, "calc", "table.txt", "cmake -D TEST_EXECUTABLE=BUILD/Debug/calc.exe -D TEST_WORKING_DIR=ROOT -P C:/cmake/GoogleTestAddTests.cmake")]
    [InlineData("README.md", "tool -o table.h", "a command of the build takes in 'README.md', ", null, "calc", "table.txt", "check ROOT")]
    [InlineData("libs/given.lib", "tool -o table.h", "a command of the build takes in 'libs/given.lib', ")]
    [InlineData("deep/rules.txt", "cd /D ROOT/deep\ntool rules.txt", "a command of the build takes in 'deep/rules.txt', ")]
    [InlineData("notes.txt", "BUILD/Debug/writer.exe table.h", null)]
    [InlineData("tools/cmake.txt", "tool -o table.h", null)]
    public async Task WhatACommandTakesIn_OfALegVisualStudioBuilds_IsSaidNotTold(string changed, string command, string? said, string? notRead = null, string targets = "calc", string depends = "table.txt", string after = "sign BUILD/Debug/calc.exe")
    {
        using var temp = new TempDirectory();
        var request = Request(temp, outputs: []) with { Project = new ProjectConfig { Name = "app", Type = "cmake", Path = "." } };
        var (root, build) = (temp.Path.Replace('\\', '/'), request.BuildDirectory.Replace('\\', '/'));
        Directory.CreateDirectory(Path.Combine(request.BuildDirectory, "CMakeFiles"));
        LeaveCache(request, "Visual Studio 18 2026");

        // Built, and nothing says of what.
        Directory.CreateDirectory(Path.Combine(request.BuildDirectory, "Debug"));
        await File.WriteAllTextAsync(Path.Combine(request.BuildDirectory, "Debug", "calc.exe"), "a program", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(request.BuildDirectory, "CMakeFiles", "TargetDirectories.txt"), string.Concat(targets.Split(' ').Select(target => $"{build}/CMakeFiles/{target}.dir\n")), TestContext.Current.CancellationToken);

        // As CMake 4.3.2 writes it for Visual Studio 18, but for what no step is told by.
        await File.WriteAllTextAsync(
            Path.Combine(request.BuildDirectory, "calc.vcxproj"),
            $"""
            <?xml version="1.0" encoding="utf-8"?>
            <Project DefaultTargets="Build" ToolsVersion="17.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <PropertyGroup>
                <OutDir Condition="'$(Configuration)|$(Platform)'=='Debug|x64'">{Path.Combine(request.BuildDirectory, "Debug") + Path.DirectorySeparatorChar}</OutDir>
                <TargetName Condition="'$(Configuration)|$(Platform)'=='Debug|x64'">calc</TargetName>
                <TargetExt Condition="'$(Configuration)|$(Platform)'=='Debug|x64'">.exe</TargetExt>
              </PropertyGroup>
              <ItemDefinitionGroup Condition="'$(Configuration)|$(Platform)'=='Debug|x64'">
                <Link><AdditionalDependencies>{temp.Combine("libs", "given.lib")};kernel32.lib</AdditionalDependencies></Link>
                <PostBuildEvent>
                  <Command>setlocal
            cmake -E copy {root}/data/limit.txt {build}/limit.txt
            if %errorlevel% neq 0 goto :cmEnd
            cmake -E copy_directory {root}/assets {build}/assets
            {after.Replace("ROOT", root, StringComparison.Ordinal).Replace("BUILD", build, StringComparison.Ordinal)}
            if %errorlevel% neq 0 goto :cmEnd</Command>
                </PostBuildEvent>
              </ItemDefinitionGroup>
              <ItemGroup>
                <CustomBuild Include="{request.BuildDirectory}\CMakeFiles\ed2388\table.h.rule">
                  <Command Condition="'$(Configuration)|$(Platform)'=='Debug|x64'">setlocal
            {command.Replace("ROOT", root, StringComparison.Ordinal).Replace("BUILD", build, StringComparison.Ordinal)}
            if %errorlevel% neq 0 goto :cmEnd</Command>
                  <AdditionalInputs Condition="'$(Configuration)|$(Platform)'=='Debug|x64'">{temp.Combine("schema", "table.schema")};{Path.Combine(request.BuildDirectory, depends)};%(AdditionalInputs)</AdditionalInputs>
                  <Outputs Condition="'$(Configuration)|$(Platform)'=='Debug|x64'">{Path.Combine(request.BuildDirectory, "table.h")}</Outputs>
                </CustomBuild>
                <CustomBuild Include="{temp.Combine("CMakeLists.txt")}">
                  <Command>cmake -S{root} -B{build}</Command>
                  <AdditionalInputs>{temp.Combine("tools", "cmake.txt")};%(AdditionalInputs)</AdditionalInputs>
                  <Outputs>{Path.Combine(request.BuildDirectory, "CMakeFiles", "generate.stamp")}</Outputs>
                </CustomBuild>
              </ItemGroup>
            </Project>
            """,
            TestContext.Current.CancellationToken);

        var changes = await Service(new HarnessFactory(), exitCode: 0)
            .ChangedAsync(Config(), request, [FileBefore.Of(changed, "before\n"u8.ToArray())], programs => changed is "src/own.c" or "src/one.cpp" ? programs : [], TestContext.Current.CancellationToken);

        Assert.True(said is null ? changes.Why is null : changes.Why?.StartsWith(said, StringComparison.Ordinal) == true, changes.Why ?? "nothing");
        Assert.True(notRead is null ? changes.NotRead is null : changes.NotRead?.StartsWith(notRead, StringComparison.Ordinal) == true, changes.NotRead ?? "nothing");
        Assert.Empty(changes.Files);
    }

    /// <summary>
    /// Where MSBuild's own records of a leg Visual Studio builds say what each compile and link read, what a changed schema makes otherwise is told as of a build by ninja: the header a command writes, the object
    /// that read it or the resource, and the program linked of that, and no other program's, though the records spell each path in capitals; and a file copied after a link is its program's alone. A library a link names by its name alone, and a module's
    /// interface, are followed as any other.
    /// </summary>
    /// <param name="changed">The changed file.</param>
    /// <param name="made">What is made otherwise, from the build directory.</param>
    [Theory]
    [InlineData("schema/table.schema", "Debug/table.exe", "table.dir/Debug/table.obj", "table.h")]
    [InlineData("data/limit.txt", "Debug/other.exe")]
    [InlineData("schema/deep.schema", "Debug/table.exe", "calc.dir/Debug/calc.obj", "calc.lib", "deep.h")]
    [InlineData("schema/part.schema", "Debug/other.exe", "other.dir/Debug/other.obj", "other.dir/Debug/part.ifc", "other.dir/Debug/part.obj", "part.h")]
    [InlineData("schema/icon.txt", "Debug/other.exe", "icon.rc", "other.dir/Debug/icon.res")]
    [InlineData("notes.txt")]
    public async Task WhatACommandTakesIn_OfALegVisualStudioBuilds_IsToldByMSBuildsRecords(string changed, params string[] made)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var request = Request(temp, outputs: []) with { Project = new ProjectConfig { Name = "app", Type = "cmake", Path = "." } };
        var build = request.BuildDirectory;
        Directory.CreateDirectory(build);
        LeaveCache(request, "Visual Studio 18 2026");
        string At(string path) => Path.Combine([build, .. path.Split('/')]);

        async Task WriteAsync(string path, string text, Encoding? encoding = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
            await File.WriteAllTextAsync(At(path), text, encoding ?? new UTF8Encoding(false), token);
        }

        await WriteAsync("CMakeFiles/TargetDirectories.txt", string.Concat(new[] { "table", "calc", "other" }.Select(name => $"{build}/CMakeFiles/{name}.dir\n")));

        string Runs(string made, string from) => $"<CustomBuild Include='{At($"CMakeFiles/ed/{made}.rule")}'><Command>tool -o {made}</Command><AdditionalInputs>{temp.Combine("schema", from)}</AdditionalInputs><Outputs>{At(made)}</Outputs></CustomBuild>";
        Task RecordAsync(string name, string record, params string[] lines) => WriteAsync($"{name}.dir/Debug/{name}.tlog/{record}.1.tlog", string.Concat(lines.Select(line => line + "\r\n")).ToUpperInvariant(), Encoding.Unicode);
        string Source(string name) => temp.Combine("src", name);

        async Task ProjectAsync(string name, string makes, string steps, string after, params string[] sources)
        {
            await WriteAsync($"{name}.vcxproj", $"""
                <Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
                  <PropertyGroup><ConfigurationType>{(makes.EndsWith(".lib", StringComparison.Ordinal) ? "StaticLibrary" : "Application")}</ConfigurationType></PropertyGroup>
                  <PropertyGroup><OutDir>{Path.GetDirectoryName(At(makes)) + Path.DirectorySeparatorChar}</OutDir><IntDir>{name}.dir/Debug/</IntDir><TargetName>{name}</TargetName><TargetExt>{Path.GetExtension(makes)}</TargetExt></PropertyGroup>
                  <ItemDefinitionGroup><PostBuildEvent><Command>{after}</Command></PostBuildEvent></ItemDefinitionGroup><ItemGroup>{steps}</ItemGroup>
                </Project>
                """);
            await WriteAsync(makes, "made");
            await WriteAsync($"{name}.dir/Debug/{name}.tlog/Cl.items.tlog", string.Concat(sources.Select(source => $"{Source(source)};{At($"{name}.dir/Debug/{Path.ChangeExtension(source, ".obj")}")}\r\n")));

            foreach (var source in sources)
            {
                await WriteAsync($"{name}.dir/Debug/{Path.ChangeExtension(source, ".obj")}", "an object");
            }
        }

        foreach (var file in new[] { "table.h", "deep.h", "part.h", "icon.rc", "other.dir/Debug/icon.res", "other.dir/Debug/part.ifc" })
        {
            await WriteAsync(file, "1");
        }

        var (table, calc, other, part) = (At("table.dir/Debug/table.obj"), At("calc.dir/Debug/calc.obj"), At("other.dir/Debug/other.obj"), At("other.dir/Debug/part.obj"));
        await ProjectAsync("table", "Debug/table.exe", Runs("table.h", "table.schema"), string.Empty, "table.c");
        await RecordAsync("table", "CL.read", $"^{Source("table.c")}", At("table.h"));
        await RecordAsync("table", "CL.write", $"^{Source("table.c")}", $@"\\?\{table}");

        // It names the library by its name alone, as where that stands beside the program or a directory is given to look in.
        await RecordAsync("table", "link.command", $"^{table}", "/OUT:\"table.exe\" calc.lib kernel32.lib");
        await RecordAsync("table", "link.read", $"^{table}", table, At("calc.lib"), At("table.dir/Debug/vc145.pdb"));
        await RecordAsync("table", "link.write", $"^{table}", At("Debug/table.exe"), At("Debug/table.pdb"));

        await ProjectAsync("calc", "calc.lib", Runs("deep.h", "deep.schema"), string.Empty, "calc.c");
        await RecordAsync("calc", "CL.read", $"^{Source("calc.c")}", At("deep.h"));
        await RecordAsync("calc", "CL.write", $"^{Source("calc.c")}", calc);
        await RecordAsync("calc", "Lib-link.read", $"^{calc}", calc);
        await RecordAsync("calc", "Lib-link.write", $"^{calc}", At("calc.lib"));

        // Two compiled at once, one of them a module the other is compiled with.
        await ProjectAsync("other", "Debug/other.exe", Runs("part.h", "part.schema") + Runs("icon.rc", "icon.txt"), $"cmake -E copy {temp.Combine("data", "limit.txt")} limit.txt", "other.cpp", "part.ixx");
        await RecordAsync("other", "CL.read", $"^{Source("other.cpp")}", At("other.dir/Debug/part.ifc"), $"^{Source("part.ixx")}", At("part.h"));
        await RecordAsync("other", "CL.write", $"^{Source("other.cpp")}|{Source("part.ixx")}", other, part, At("other.dir/Debug/part.ifc"), At("other.dir/Debug/vc145.pdb"));
        await RecordAsync("other", "rc.read", $"^{At("icon.rc")}");
        await RecordAsync("other", "rc.write", $"^{At("icon.rc")}", At("other.dir/Debug/icon.res"));
        await RecordAsync("other", "link.read", $"^{other}|{part}|{At("other.dir/Debug/icon.res")}", other, part, At("other.dir/Debug/icon.res"));
        await RecordAsync("other", "link.write", $"^{other}|{part}|{At("other.dir/Debug/icon.res")}", At("Debug/other.exe"));

        var changes = await Service(new HarnessFactory(), exitCode: 0).ChangedAsync(Config(), request, [FileBefore.Of(changed, "before\n"u8.ToArray())], _ => [], token);

        Assert.Null(changes.Why);
        Assert.Null(changes.NotRead);
        Assert.Equal(made, changes.Made.Keys.Select(file => Path.GetRelativePath(build, file).Replace('\\', '/')).Order(StringComparer.Ordinal));
    }

    /// <summary>What a leg makes otherwise by Visual Studio's own generator is told of its own configuration, though a build of another left its records and its program beside them.</summary>
    [Fact]
    public async Task WhatACommandTakesIn_OfALegVisualStudioBuilds_IsOfTheLegsOwnConfiguration()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var request = Request(temp, outputs: []) with { Project = new ProjectConfig { Name = "app", Type = "cmake", Path = "." } };
        var build = request.BuildDirectory;
        Directory.CreateDirectory(build);
        LeaveCache(request, "Visual Studio 18 2026");

        // What the build was told, and not what a project set in the cache for itself.
        await File.AppendAllTextAsync(Path.Combine(build, BuildDirectoryGuard.CMakeCacheFileName), "\nCMAKE_BUILD_TYPE:STRING=Debug\n", token);
        await File.WriteAllTextAsync(Path.Combine(build, BuildRecord.FileName), new BuildRecord(null, "v", null, new Dictionary<string, string>(), new Dictionary<string, DateTime>()) { Configuration = "Release" }.Write(), token);
        string At(string path) => Path.Combine([build, .. path.Split('/')]);
        var source = temp.Combine("src", "one.c");

        void Write(string path, string text, Encoding? encoding = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
            File.WriteAllText(At(path), text, encoding ?? new UTF8Encoding(false));
        }

        string Each(string name, Func<string, string> value)
            => string.Concat(new[] { "Debug", "Release" }.Select(built => $"<{name} Condition=\"'$(Configuration)|$(Platform)'=='{built}|x64'\">{value(built)}</{name}>"));

        Write("CMakeFiles/TargetDirectories.txt", $"{build}/CMakeFiles/one.dir\n");
        Write("one.h", "1");
        Write("one.vcxproj", $"""
            <Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <PropertyGroup><ConfigurationType>Application</ConfigurationType></PropertyGroup>
              <PropertyGroup>{Each("OutDir", built => At(built) + Path.DirectorySeparatorChar)}{Each("IntDir", built => $"one.dir/{built}/")}{Each("TargetName", _ => "one")}{Each("TargetExt", _ => ".exe")}</PropertyGroup>
              <ItemGroup><CustomBuild Include='{At("CMakeFiles/ed/one.h.rule")}'><Command>tool -o one.h</Command><AdditionalInputs>{temp.Combine("schema", "one.schema")}</AdditionalInputs><Outputs>{At("one.h")}</Outputs></CustomBuild></ItemGroup>
            </Project>
            """);

        foreach (var built in new[] { "Debug", "Release" })
        {
            var made = At($"one.dir/{built}/one.obj");
            void Record(string record, params string[] lines) => Write($"one.dir/{built}/one.tlog/{record}.1.tlog", string.Concat(lines.Select(line => line + "\r\n")).ToUpperInvariant(), Encoding.Unicode);

            Write($"{built}/one.exe", "made");
            Write($"one.dir/{built}/one.obj", "an object");
            Write($"one.dir/{built}/one.tlog/Cl.items.tlog", $"{source};{made}\r\n");
            Record("CL.read", $"^{source}", At("one.h"));
            Record("CL.write", $"^{source}", made);
            Record("link.read", $"^{made}", made);
            Record("link.write", $"^{made}", At($"{built}/one.exe"));
        }

        var changes = await Service(new HarnessFactory(), exitCode: 0).ChangedAsync(Config(), request, [FileBefore.Of("schema/one.schema", "before\n"u8.ToArray())], _ => [], token);

        Assert.Null(changes.Why);
        Assert.Equal(["Release/one.exe", "one.dir/Release/one.obj", "one.h"], changes.Made.Keys.Select(file => Path.GetRelativePath(build, file).Replace('\\', '/')).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What another generator writes is not read at all: there a changed file that is no source a compiler reads may be a command's, and is said to be; and so is any where Visual Studio's own cannot be read.
    /// </summary>
    [Theory]
    [InlineData("Xcode", "schema/table.schema", "whether a command of the build takes in 'schema/table.schema' is not read where generator 'Xcode' builds the leg: with generator Ninja the tests of it alone run")]
    [InlineData("Xcode", "src/table.c", null)]
    [InlineData("Visual Studio 18 2026", "src/table.c", "what the build's own commands take in could not be read: ")]
    public async Task WhatACommandTakesIn_WhereTheBuildsStepsAreNotRead_IsSaidNotTold(string generator, string changed, string? said)
    {
        using var temp = new TempDirectory();
        var request = Request(temp, outputs: []) with { Project = new ProjectConfig { Name = "app", Type = "cmake", Path = "." } };
        Directory.CreateDirectory(request.BuildDirectory);
        LeaveCache(request, generator);

        var changes = await Service(new HarnessFactory(), exitCode: 0)
            .ChangedAsync(Config(), request, [FileBefore.Of(changed, "before\n"u8.ToArray())], _ => [], TestContext.Current.CancellationToken);

        Assert.True(said is null ? changes.Why is null : changes.Why?.StartsWith(said, StringComparison.Ordinal) == true, changes.Why ?? "nothing");
        Assert.Equal(
            said is null
                ? "whether a command of the build takes in a changed source, as one that makes code of a header does, is not read where generator 'Xcode' builds the leg, so none is chosen for that: with generator Ninja the tests of it alone run"
                : null,
            changes.NotRead);
    }

    /// <summary>
    /// What the configure of the side before puts in the way of what is removed after it - a link to a directory that holds one of the tree's name - is never followed: what it leads to stands, and every test
    /// is left to run.
    /// </summary>
    [Fact]
    public async Task TheSideBefore_WhoseConfigurePutsALinkInItsWay_IsRemovedByWayOfNone()
    {
        using var temp = new TempDirectory();
        using var others = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var name = Path.GetFileName(temp.Path);
        others.WriteFile($"{name}/kept.c", "int kept;");
        await factory.InitializeGitRepositoryAsync(temp.Path, token);
        temp.WriteFile("CMakeLists.txt", "project(b)\n");
        await factory.CommitAllAsync(temp.Path, "initial", token);
        var request = Request(temp, outputs: []) with { Project = new ProjectConfig { Name = "app", Type = "cmake", Path = "." } };
        Directory.CreateDirectory(request.BuildDirectory);
        LeaveCache(request);

        var trees = Path.Combine(request.BuildDirectory, BuildService.BeforeDirectoryName, "t");
        var service = Service(factory, exitCode: 0, phases: new Seeing(_ =>
        {
            Directory.Move(trees, trees + "-moved");
            TestLinks.OrSkip(() => Directory.CreateSymbolicLink(trees, others.Path));
        }));

        var changes = await service.ChangedAsync(Config(), request, [FileBefore.Of("CMakeLists.txt", "project(a)\n"u8.ToArray())], _ => [], token);

        Assert.NotNull(changes.Why);
        Assert.True(File.Exists(others.Combine(name, "kept.c")));

        // Nor is the link, as the next one begins.
        _ = await service.ChangedAsync(Config(), request, [FileBefore.Of("CMakeLists.txt", "project(a)\n"u8.ToArray())], _ => [], token);
        Assert.True(File.Exists(others.Combine(name, "kept.c")));
    }

    /// <summary>
    /// The side before a change of how a leg is built is configured within the leg's floor: where its machine has less room it is stopped, every test is left to run, saying why, and its copy of the tree
    /// is gone.
    /// </summary>
    [Fact]
    public async Task TheSideBefore_IsNotConfigured_WhereItLeavesLessRoomThanTheLegsFloor()
    {
        using var temp = new TempDirectory();
        using var tick = new SemaphoreSlim(0);
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var rooms = new Rooms(factory.FileSystem);
        var copies = 0;
        BuildRequest request = null!;
        var service = await FlooredAsync(
            temp,
            factory,
            rooms,
            new UntilStopped(() =>
            {
                copies = Directory.GetFiles(Path.Combine(request.BuildDirectory, BuildService.BeforeDirectoryName, "t"), "CMakeLists.txt", SearchOption.AllDirectories).Length;
                rooms.Space = _ => new DiskSpace(1L << 30, 200L << 30, "/data");
                tick.Release();
            }),
            (_, cancel) => tick.WaitAsync(cancel),
            token,
            tracked: "CMakeLists.txt");
        request = Request(temp, outputs: []) with { Project = new ProjectConfig { Name = "app", Type = "cmake", Path = "." }, Floor = RoomFloor.Of(Leg, 2L << 30) };
        Directory.CreateDirectory(request.BuildDirectory);
        LeaveCache(request);

        var changes = await service.ChangedAsync(Config(), request, [FileBefore.Of("CMakeLists.txt", "project(a)\n"u8.ToArray())], _ => [], token);

        Assert.Equal(1, copies);
        Assert.StartsWith("the tree as it was before the change was not configured: stopped with 1 GiB free on '/data'", changes.Why, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(request.BuildDirectory, BuildService.BeforeDirectoryName, "t", Path.GetFileName(temp.Path))));
    }

    /// <summary>
    /// A build its floor stops whose phase's stop left something on its way out is stopped saying why, then what the stop
    /// left - never dropped with the stop the floor asked. Red where the floor's stop answers in its own words alone
    /// (BuildService's floor catch).
    /// </summary>
    [Fact]
    public async Task ABuildItsFloorStops_WhosePhasesStopLeftSomething_SaysWhatItLeft_AfterWhy()
    {
        const string Left = "'obj/a.o.part', the temporary copy made for 'obj/a.o', could not be removed: it is held";
        using var temp = new TempDirectory();
        using var tick = new SemaphoreSlim(0);
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var rooms = new Rooms(factory.FileSystem);
        var service = await FlooredAsync(
            temp,
            factory,
            rooms,
            new UntilStopped(
                () =>
                {
                    rooms.Space = _ => new DiskSpace(1L << 30, 200L << 30, "/data");
                    tick.Release();
                },
                Left),
            (_, cancel) => tick.WaitAsync(cancel),
            token);
        var request = Request(temp, [App]) with { Floor = RoomFloor.Of(Leg, 2L << 30) };

        var result = await service.BuildAsync(Config(), request, token);

        Assert.Equal(
            (LegVerdict.Stopped,
                "stopped with 1 GiB free on '/data', under the 2 GiB admission.minFreeGiB keeps free for every leg there; what it "
                + $"built is left for 'dssharness clean --legs {Leg}'. Then, met beside it: {Left}."),
            (result.Verdict.Verdict, result.Verdict.Detail));
    }

    /// <summary>
    /// A build its floor stops whose phase's stop met something more on its way out - raised beside the stop, as every way
    /// out raises what it met - is read as the floor's stop however it was raised: stopped, saying why, then what was met
    /// beside the stop, then what the stop left where it left something, as every stop's end is said - never dropped with it
    /// (KnownCauses.Stopped, KnownCauses.StopWords, StoppedLeavingException.Told). A place the walk could not see past among
    /// it is taken beside the stop: the leg's line kept stopped, with the floor's why and the place said after it, and the
    /// place carried to refuse the run (13) once the line is kept (BuildResult.EndsTheRun, LegEntry.EndsTheRun); a defect is
    /// no stop of the floor's, raised as it came for the leg's end to say. Red where the floor's catch reads the stop by its
    /// type alone, missing a stop raised beside a failure, says what the stop left before what was met, or raises a place
    /// past the line, or drops it.
    /// </summary>
    /// <param name="met">What the stop met: a failure of a file, one by a stop that left something too, a place, or a defect.</param>
    [Theory]
    [InlineData("failure")]
    [InlineData("left and failure")]
    [InlineData("place")]
    [InlineData("defect")]
    public async Task ABuildItsFloorStops_WhosePhasesStopMetMoreOnItsWayOut_SaysItAfterWhy_ARefusalOrADefectRaised(string met)
    {
        const string Full = "There is not enough space on the disk.";
        const string Left = "'obj/a.o.part', the temporary copy made for 'obj/a.o', could not be removed: it is held";
        using var temp = new TempDirectory();
        using var tick = new SemaphoreSlim(0);
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var rooms = new Rooms(factory.FileSystem);
        var leaves = met == "left and failure";
        Exception beside = met switch
        {
            "failure" or "left and failure" => new IOException(Full),
            "place" => new UntoldPathException(temp.Combine("locked", "x"), temp.Combine("locked"), "is a directory this process may not look in"),
            _ => new InvalidOperationException("the table is broken"),
        };
        var service = await FlooredAsync(
            temp,
            factory,
            rooms,
            new UntilStopped(
                () =>
                {
                    rooms.Space = _ => new DiskSpace(1L << 30, 200L << 30, "/data");
                    tick.Release();
                },
                leaves ? Left : null,
                metBeside: beside),
            (_, cancel) => tick.WaitAsync(cancel),
            token);
        var request = Request(temp, [App]) with { Floor = RoomFloor.Of(Leg, 2L << 30) };

        if (met == "defect")
        {
            var raised = await Assert.ThrowsAnyAsync<Exception>(() => service.BuildAsync(Config(), request, token));

            Assert.Null(KnownCauses.RefusalAmong(raised));
            Assert.True(KnownCauses.MeaningAmong(raised).Defect);
            return;
        }

        var result = await service.BuildAsync(Config(), request, token);

        if (met == "place")
        {
            var refusal = Assert.IsType<HarnessException>(result.EndsTheRun);
            var line = result.Line(Leg, emulated: false, TimeSpan.Zero);

            Assert.Equal(LegVerdict.Stopped, result.Verdict.Verdict);
            Assert.StartsWith(
                "stopped with 1 GiB free on '/data', under the 2 GiB admission.minFreeGiB keeps free for every leg there; what it "
                + $"built is left for 'dssharness clean --legs {Leg}'. Then, met beside it: ",
                result.Verdict.Detail,
                StringComparison.Ordinal);
            Assert.Contains(((UntoldPathException)beside).Place, result.Verdict.Detail, StringComparison.Ordinal);
            Assert.Equal((HarnessExit.Refused, ((UntoldPathException)beside).Place), (refusal.ExitCode, refusal.Untold?.Place));
            Assert.Same(refusal, line.EndsTheRun);
            Assert.Equal(LegVerdict.Stopped, line.Verdict);
            return;
        }

        Assert.Equal(
            (LegVerdict.Stopped,
                "stopped with 1 GiB free on '/data', under the 2 GiB admission.minFreeGiB keeps free for every leg there; what it "
                + $"built is left for 'dssharness clean --legs {Leg}'. Then, met beside it: {Full}" + (leaves ? $" Then, met beside it: {Left}." : string.Empty)),
            (result.Verdict.Verdict, result.Verdict.Detail));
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
            new Seeing(_ => rooms.Space = _ => new DiskSpace(full ? 1L << 30 : 100L << 30, 200L << 30, "/data")) { ExitCode = 1 },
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
    /// A phase under its build's floor whose lines beside its log cannot be told - the echo of what it printed and the warning
    /// of a process holding its output, the disk they go to full - and, where <paramref name="logUnclosed"/>, whose log
    /// cannot be closed either, raises them together once it has ended (PhaseRunner.LinesSaid): the build is stopped for
    /// want of room all the same, as for one write that failed - several failures of a file raised together read as one
    /// where each is (KnownCauses.EachIs) - never a failure that ends every leg of its run. Red where the floor's catch reads
    /// the type they were raised together as.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APhaseUnderItsFloorWhoseLinesFailTogether_StopsTheBuild_ForWantOfRoom(bool logUnclosed)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var rooms = new Rooms(factory.FileSystem);
        var full = new IOException(Unwritten);
        var output = new UntellableOutput(new HarnessFactory(verbose: true).Output, _ => true, full);
        var service = await FlooredAsync(
            temp,
            factory,
            rooms,
            new PrintsLeavingItsOutputHeld(() => rooms.Space = _ => new DiskSpace(1L << 30, 200L << 30, "/data")),
            (_, cancel) => Task.Delay(Timeout.Infinite, cancel),
            token,
            phaseOutput: output,
            phaseFiles: logUnclosed ? new UnwritableFiles(factory.FileSystem, path => path.EndsWith(".log", StringComparison.Ordinal), full, unclosed: true) : null);
        var request = Request(temp, [App]) with { Floor = RoomFloor.Of(Leg, 2L << 30) };

        var result = await service.BuildAsync(Config(), request, token);

        Assert.Equal(LegVerdict.Stopped, result.Verdict.Verdict);
        Assert.StartsWith("stopped with 1 GiB free on '/data', under the 2 GiB admission.minFreeGiB", result.Verdict.Detail, StringComparison.Ordinal);
        Assert.Equal(["first", $"{Leg}: {PrintsLeavingItsOutputHeld.Held}"], output.Untold);
        Assert.Contains(
            Prose.Words(
                "So is a build whose own write fails then - a phase's log, its record - however many of its lines that could not be "
                + "told failed with it, each a write (`KnownCauses.EachIs`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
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
    /// A write of the build's own that fails where its room, read again to judge the failure, leads past a place the walk
    /// could not see past raises that place - never a failure the room does not explain, read as the build's own, nor one
    /// it does: the run is refused naming the place.
    /// </summary>
    [Fact]
    public async Task AWriteThatFails_WhereTheRoomIsUntoldPastAPlace_RaisesThePlace()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var rooms = new Rooms(factory.FileSystem);
        var clock = new SteppingClock();
        var untold = new UntoldPathException(temp.Path, "/data/locked", "is a directory this process may not look in");
        var service = await FlooredAsync(
            temp,
            factory,
            rooms,
            new PassingAfter(() =>
            {
                clock.Step(TimeSpan.FromSeconds(25));
                rooms.Space = _ => throw untold;
                rooms.Full = true;
            }),
            (_, cancel) => Task.Delay(Timeout.Infinite, cancel),
            token,
            clock);
        var request = Request(temp, [App]) with { Floor = RoomFloor.Of(Leg, 2L << 30) };

        Assert.Same(untold, await Assert.ThrowsAsync<UntoldPathException>(() => service.BuildAsync(Config(), request, token)));
    }

    /// <summary>
    /// Why a build is to start from clean is recorded before it does; where there is no room left for that, on a filesystem
    /// under its floor, it is stopped for want of room, as by any write of its own that fails then.
    /// </summary>
    [Fact]
    public async Task WhyToStartFromClean_WithNoRoomLeftForIt_StopsTheBuild_ForWantOfRoom()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (factory, tracked) = await TrackedTreeAsync(temp, token);
        var request = tracked with { Floor = RoomFloor.Of(Leg, 2L << 30) };
        var rooms = new Rooms(factory.FileSystem);
        var fills = false;

        var phases = new ConfiguringRunner("GNU", "13.2.0", building: () =>
        {
            if (fills)
            {
                LeaveRules(request, "Unix Makefiles", ["gen/now.h"]);
                rooms.Space = _ => new DiskSpace(1L << 30, 200L << 30, "/data");
                rooms.Full = true;
            }
        })
        {
            Reads = [],
        };

        Task<BuildResult> BuildAsync()
            => BuildOnceAsync(
                factory,
                request,
                token,
                Service(factory, exitCode: 0, phases: phases, fileSystem: rooms, floorWait: (_, cancel) => Task.Delay(Timeout.Infinite, cancel)));

        await BuildAsync();
        LeaveCache(request, "Unix Makefiles");
        LeaveRules(request, "Unix Makefiles", ["gen/now.h", "gen/old.h"]);
        Leave(request, "gen/old.h");
        Assert.Null((await BuildAsync()).RebuiltFromClean);

        fills = true;

        var result = await BuildAsync();

        Assert.Equal((LegVerdict.Stopped, null), (result.Verdict.Verdict, result.RebuiltFromClean));
        Assert.StartsWith("stopped with 1 GiB free on '/data'", result.Verdict.Detail, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.GetFullPath("gen/old.h", request.BuildDirectory)));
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
    /// unless a test says otherwise. Its phases say what they say beside their logs through <paramref name="phaseOutput"/>,
    /// and write their logs through <paramref name="phaseFiles"/>, where a test gives them.
    /// </summary>
    private static async Task<BuildService> FlooredAsync(
        TempDirectory temp,
        HarnessFactory factory,
        Rooms rooms,
        IProcessRunner phases,
        Func<TimeSpan, CancellationToken, Task> wait,
        CancellationToken cancellationToken,
        TimeProvider? wallClock = null,
        string tracked = "src.cs",
        IHarnessOutput? phaseOutput = null,
        IFileSystem? phaseFiles = null,
        IProcessIdentity? identity = null)
    {
        await factory.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
        await File.WriteAllTextAsync(temp.Combine(tracked), "class App;" + Environment.NewLine, cancellationToken);
        await factory.CommitAllAsync(temp.Path, "initial", cancellationToken);

        return Service(factory, 0, phases: phases, fileSystem: rooms, wallClock: wallClock, floorWait: wait, phaseOutput: phaseOutput, phaseFiles: phaseFiles, identity: identity);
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

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (Full)
            {
                throw new IOException(Unwritten);
            }

            base.WriteAtomic(path, write, cancellationToken);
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
            LegEnvironment = new LegEnvironment(new Dictionary<string, string> { ["CC"] = "gcc", ["PATH"] = temp.Combine("empty-path") }, []),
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
    /// A build's words take no name in braces - its cache entries reach configure as written, a directory's name among them
    /// unfilled - so a build names no place of the tree's .harness-config by one, and a leg tool's build in the tree, given
    /// no reader of the commit's, reads the tree as its words name it. Red where a build's word is filled in.
    /// </summary>
    [Fact]
    public async Task ABuildsWords_TakeNoNameInBraces_ACacheEntryReachingConfigureAsWritten()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (factory, request) = await TrackedTreeAsync(temp, cancellationToken);
        var runner = new ConfiguringRunner("GNU", "13.2.0");
        var asked = request with
        {
            Project = request.Project.WithCacheVarsBeneath(new Dictionary<string, string> { ["TOOL"] = "{harnessDir}/tools/x", ["BUILT"] = "{buildDir}/y" }),
        };

        await Service(factory, exitCode: 0, phases: runner).BuildAsync(Config(), asked, cancellationToken);

        var configure = runner.Started.Single(arguments => arguments is ["-S", ..]);

        Assert.Equal(["-DBUILT={buildDir}/y", "-DTOOL={harnessDir}/tools/x"], configure.Where(argument => argument.StartsWith("-DBUILT=", StringComparison.Ordinal) || argument.StartsWith("-DTOOL=", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A build asked to unset cache entries first removes them before it sets its own, in the one configure: what an
    /// earlier configure of the directory was given, and this one is not, is the project's own default again, never
    /// what the cache still held; one asked to unset nothing removes nothing. One given another of what it removes goes on
    /// from the last build.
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

        var moved = asked with { Project = request.Project.WithCacheVarsBeneath(new Dictionary<string, string> { ["FETCHCONTENT_SOURCE_DIR_JSON"] = "/w/moved" }) };

        Assert.Null((await Service(factory, exitCode: 0, phases: plain).BuildAsync(Config(), moved, cancellationToken)).RebuiltFromClean);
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

        /// <summary>The files each configure from here on answers that it read, as CMake names them; none said where <see langword="null"/>.</summary>
        public IReadOnlyList<string>? Reads { get; set; }

        /// <summary>What each configure answers that its one target is; nothing said where <see langword="null"/>.</summary>
        public string? Target { get; init; }

        /// <summary>What happens as each configure from here on runs, before it answers.</summary>
        public Action? Configuring { get; set; }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            _started.Add(request.Arguments);

            if (request.Arguments is ["--build", ..])
            {
                building?.Invoke();
            }

            if (request.Arguments is ["-S", _, "-B", var build, ..])
            {
                Configuring?.Invoke();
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
                        $$"""{ "reply": { "toolchains-v1": { "jsonFile": "toolchains-v1-{{moment}}.json" }, "cmakeFiles-v1": { "jsonFile": "cmakeFiles-v1-{{moment}}.json" }, "codemodel-v2": { "jsonFile": "codemodel-v2.json" } } }""");
                    File.WriteAllText(
                        Path.Combine(replies, $"toolchains-v1-{moment}.json"),
                        $$"""{ "toolchains": [ { "language": "C", "compiler": { "id": "{{id}}", "version": "{{version}}" } }, { "language": "CXX", "compiler": { "id": "{{id}}", "version": "{{version}}" } } ] }""");

                    File.WriteAllText(
                        Path.Combine(replies, "codemodel-v2.json"),
                        $$"""{ "paths": { "source": "{{request.Arguments[1].Replace('\\', '/')}}" }, "configurations": [ { "targets": [ { "jsonFile": "target-app.json" } ] } ] }""");
                    File.WriteAllText(Path.Combine(replies, "target-app.json"), Target ?? "{}");

                    if (Reads is { } reads)
                    {
                        File.WriteAllText(
                            Path.Combine(replies, $"cmakeFiles-v1-{moment}.json"),
                            System.Text.Json.JsonSerializer.Serialize(new { paths = new { source = request.Arguments[1] }, inputs = reads.Select(path => new { path }) }));
                    }
                }
            }

            return Task.FromResult(new ProcessResult(exitCode, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>Where a test puts the compilers its build's PATH names, outside anything the build reads.</summary>
    private const string ToolchainDirectory = "toolchain-bin";

    /// <summary>What a tracked tree's project declares its build produces, and what a build leaves unless told otherwise.</summary>
    private const string App = "bin/app";

    /// <summary>
    /// A build service over <paramref name="factory"/>, whose phases exit with
    /// <paramref name="exitCode"/> unless another runner is given, and whose build phase leaves
    /// <paramref name="leaves"/> - <see cref="App"/> unless told otherwise - below the directory it
    /// builds; <paramref name="fileSystem"/> is what the service and every reader of it that follows a
    /// link - its fingerprints, its toolchain reader and its build directory guard - read the tree and
    /// the build directory through, so a double of it answers every such read of a build alike,
    /// <paramref name="wallClock"/> the clock its phases are timed against,
    /// <paramref name="compilers"/> what answers a compiler asked its version, and
    /// <paramref name="processTable"/> the machine its guards find - a quiet one unless told otherwise; its phases say what
    /// they say beside their logs through <paramref name="phaseOutput"/> and write their logs through
    /// <paramref name="phaseFiles"/> - the factory's, unless told otherwise.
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
        IWatchKind? watch = null,
        IProcessRunner? globs = null,
        IHarnessOutput? phaseOutput = null,
        IFileSystem? phaseFiles = null,
        IProcessIdentity? identity = null)
        => new(
            new PhaseRunner(new Leaving(phases ?? new QuietRunner(exitCode), leaves ?? [App]), phaseFiles ?? factory.FileSystem, phaseOutput ?? factory.Output, wallClock ?? new SteppingClock()),
            new BuildDirectoryGuard(fileSystem ?? factory.FileSystem, factory.Platform, factory.FilePermissions),
            new CMakeToolchainReader(fileSystem ?? factory.FileSystem, factory.Platform),
            new NinjaDependencyCheck(dependencies ?? new QuietRunner(exitCode), factory.FileSystem, factory.Platform),

            // Asked of its own runner: the dependency check's is counted by tests that ask it alone.
            new NinjaDeadOutputCheck(deadOutputs ?? new QuietRunner(1), factory.FileSystem),

            // What a build's own cmake says of its globs: that none finds otherwise, unless a test says what it says.
            new CMakeGlobCheck(globs ?? new QuietRunner(0), factory.FileSystem),
            new CompilerVersionProbe(compilers ?? new QuietRunner(exitCode), fileSystem ?? factory.FileSystem),

            // This machine's own watcher, unless a test says what watches: one that will not start, say.
            watch is null
                ? new InputFingerprint(fileSystem ?? factory.FileSystem, factory.Platform, factory.Output)
                : new InputFingerprint(fileSystem ?? factory.FileSystem, factory.Platform, watch),
            new ProcessSampler(processTable ?? new QuietProcessTable(), factory.Platform, factory.Output),
            factory.GitClient,
            fileSystem ?? factory.FileSystem,
            factory.Windows,
            factory.Platform,
            identity ?? factory.Identity,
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
    /// On Linux and macOS an output <c>config.json</c> writes with a backslash is the file its check at load reads - either
    /// slash parting the names of every configured path - so a build that leaves <c>bin/app</c> is witnessed by
    /// <c>bin\app</c>. Red where it was joined to the build directory as this machine spells a path, its backslash a
    /// character of one name, and the build refused as having made nothing.
    /// </summary>
    [Fact]
    public async Task OnLinuxAndMacOs_AnOutputWrittenWithABackslash_IsLookedForAsItsCheckAtLoadReadsIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows a backslash parts the names of every path.");

        using var temp = new TempDirectory();

        var result = await (await TrackedAsync(temp, TestContext.Current.CancellationToken, leaves: ["bin/app"])).BuildAsync(
            Config(),
            Request(temp, [(BuildOutput)@"bin\app"], "linux"),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
    }

    /// <summary>
    /// The product a leg's steps name (<c>{product}</c>) is its one output as the configuration reads every path, either slash
    /// parting its names on every system: the file a build is held to, never another spelling of it. Red where the product
    /// was read as written while a build was held to the configuration's reading.
    /// </summary>
    [Fact]
    public void AProductWrittenWithABackslash_IsNamedAsABuildIsHeldToIt()
    {
        var project = new ProjectConfig { Name = "app", Type = "cmake", BuildOutputs = [(BuildOutput)@"bin\app", Keyed(("windows", @"bin\app.exe"))] };

        Assert.Equal<(string?, string?)>(("bin/app", null), project.Product("linux"));
        Assert.Equal(["bin/app", "bin/app.exe"], project.DeclaredOutputs("windows"));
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

        // Built once, and configured as CMake would have configured it then, saying it read no file: the
        // directory and its cache are kept for the build that follows, which reads what that configure wrote.
        await BuildOnceAsync(factory, request, cancellationToken, Service(factory, exitCode: 0, phases: new ConfiguringRunner("MSVC", "19.51") { Reads = [] }));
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
    /// own tree - spelt as ccache reads it over one the host declares in another case, which a system
    /// that tells spellings apart would give the build instead.
    /// </summary>
    [Fact]
    public async Task TheHostsEnvironment_ReachesEveryPhaseAndTheCheck_BeneathTheVariants()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (factory, tracked) = await TrackedTreeAsync(temp, cancellationToken);
        var request = tracked with
        {
            LegEnvironment = new LegEnvironment(new Dictionary<string, string>
            {
                ["RH_HOST"] = "host",
                ["RH_BOTH"] = "host",
                ["CCACHE_DIR"] = temp.Combine("cache"),
                ["ccache_basedir"] = temp.Combine("elsewhere"),
            }, []),
        };
        var buildDirectory = request.Variant.DirectoryUnder(temp.Path);

        var config = Config();
        config.Toolchains["gcc"] = new ToolchainConfig { Platforms = [PlatformNames.Linux], Env = { ["RH_BOTH"] = "variant" } };

        // Built once, given the same, and configured as CMake would have configured it then: the directory is kept for
        // the build that follows, whose dependency records are read.
        await Service(factory, exitCode: 0).BuildAsync(config, request, cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(buildDirectory, NinjaDependencyCheck.ManifestFileName), string.Empty, cancellationToken);

        var phases = new RecordingRunner(string.Empty);
        var dependencies = new RecordingRunner("app.o: #deps 1, deps mtime 1 (VALID)\n    app.h\n");

        _ = await Service(factory, exitCode: 0, dependencies, phases).BuildAsync(config, request, cancellationToken);

        Assert.NotEmpty(phases.Started);
        Assert.Single(dependencies.Started);

        foreach (var started in phases.Started.Concat(dependencies.Started))
        {
            Assert.Equal("host", started.Environment["RH_HOST"]);
            Assert.Equal("variant", started.Environment["RH_BOTH"]);
            Assert.Equal(
                new KeyValuePair<string, string?>("CCACHE_BASEDIR", temp.Path),
                Assert.Single(started.Environment, pair => EnvironmentVariables.ConfiguredNames.Equals(pair.Key, "CCACHE_BASEDIR")));
            Assert.Equal(temp.Path, ProcessRunner.Sees(started.Environment)["CCACHE_BASEDIR"]);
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
        var request = tracked with { LegEnvironment = new LegEnvironment(new Dictionary<string, string> { ["CC"] = "clang-17" }, []) };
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
            LegEnvironment = new LegEnvironment(new Dictionary<string, string> { ["CC"] = "ccache clang", ["PATH"] = temp.Combine(ToolchainDirectory) }, []),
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
            LegEnvironment = new LegEnvironment(new Dictionary<string, string> { ["CC"] = "clang", ["PATH"] = temp.Combine("empty-path") }, []),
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

        _ = await new NinjaDependencyCheck(runner, new HarnessFactory().FileSystem, new HostPlatform())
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

        var failure = await Assert.ThrowsAsync<HarnessException>(() => new NinjaDependencyCheck(runner, new HarnessFactory().FileSystem, new HostPlatform())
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

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>Each phase does <paramref name="starting"/> as it starts, and then runs until it is stopped - to the bound at most.</summary>
    private sealed class UntilStopped(Action starting, string? left = null, Exception? metBeside = null, int? unended = null) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            starting();

            try
            {
                await Task.Delay(TestBound.Hang.Span, cancellationToken);
            }
            catch (OperationCanceledException) when (unended is not null)
            {
                throw new ProcessStoppedException($"pid {unended} could not be ended", cancellationToken) { Unended = [unended.Value] };
            }
            catch (OperationCanceledException stopped) when (left is not null || metBeside is not null)
            {
                // A stop that could not take back what the phase made says what it left, as such a stop does; one that met
                // something more on its way out is raised beside it, as every way out raises what it met.
                Exception stop = left is null ? stopped : new StoppedLeavingException(left, cancellationToken, stopped);

                throw metBeside is null ? stop : KnownCauses.BesideFailure(stop, metBeside);
            }

            throw new TimeoutException("A phase that runs until it is stopped ran to the bound, and nothing stopped it.");
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>
    /// Each phase ends, having printed nothing, once the room of <paramref name="rooms"/> has been read three times.
    /// </summary>
    private sealed class ReadThrice(Rooms rooms) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            await TestWaits.UntilAsync(() => rooms.Asked.Count >= 3, cancellationToken);

            return new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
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

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>
    /// Each phase does <paramref name="happening"/>, prints one line, <c>first</c>, and passes, a process it left running
    /// holding its output (<see cref="Held"/>).
    /// </summary>
    private sealed class PrintsLeavingItsOutputHeld(Action happening) : IProcessRunner
    {
        /// <summary>What the process it left running holds, as its result says it.</summary>
        public const string Held = "a process it left running holds its output";

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            happening();
            request.OnStarted?.Invoke();
            request.OnOutputLine?.Invoke("first");

            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false) { OutputHeld = Held });
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>Each phase does <paramref name="happening"/>, then passes, having printed nothing.</summary>
    private sealed class PassingAfter(Action happening) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            happening();

            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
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

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>
    /// Each phase does <paramref name="starting"/>, runs until something stops it - to the bound at most - then does
    /// <paramref name="stopped"/>, and is stopped: a caller asking to stop a build its floor stopped first.
    /// </summary>
    private sealed class StoppedTwice(Action starting, Action stopped) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            starting();

            try
            {
                await Task.Delay(TestBound.Hang.Span, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                stopped();
                throw;
            }

            throw new TimeoutException("A phase that runs until it is stopped ran to the bound, and nothing stopped it.");
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>A runner that starts nothing, prints nothing, and exits as it was told to.</summary>
    private sealed class QuietRunner(int exitCode) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new ProcessResult(exitCode, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>Every phase is seen as it starts, kept, and exits as told.</summary>
    private sealed class Seeing(Action<ProcessRequest> seen) : IProcessRunner
    {
        /// <summary>Every phase started, in order.</summary>
        public List<ProcessRequest> Started { get; } = [];

        /// <summary>What each phase from here on exits with.</summary>
        public int ExitCode { get; set; }

        /// <summary>Whether each phase from here on is stopped by its bound.</summary>
        public bool TimedOut { get; set; }

        /// <summary>What each phase from here on says where it does not exit 0: as MSBuild ends a build that failed, unless told.</summary>
        public string Last { get; set; } = "    1 Error(s)\n\nTime Elapsed 00:00:01.32";

        /// <summary>What a stop of each phase from here on could not end.</summary>
        public IReadOnlyList<int> Unended { get; set; } = [];

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            seen(request);
            Started.Add(request);

            foreach (var line in ExitCode == 0 ? [] : Last.Split('\n'))
            {
                request.OnOutputLine?.Invoke(line);
            }

            return Task.FromResult(new ProcessResult(ExitCode, string.Empty, string.Empty, TimeSpan.Zero, TimedOut) { Unended = Unended });
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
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

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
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

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>
    /// A build system's leavings: as the build phase starts, <paramref name="files"/> are written below the
    /// directory it builds - what <c>cmake --build</c> names, or a dotnet build's property for it - before
    /// <paramref name="inner"/> runs it. Written while the build runs, never before it: a directory holding
    /// files and no record is one nothing says what was built from, and it starts from clean.
    /// </summary>
    private sealed class Leaving(IProcessRunner inner, IReadOnlyList<string> files) : IProcessRunner
    {
        /// <summary>What a dotnet build names the directory it builds in with.</summary>
        private const string ArtifactsPath = "-p:ArtifactsPath=";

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

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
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

    /// <summary>
    /// A file system whose removal of one directory, or file, is stopped before anything of it is gone: what is asked of it
    /// otherwise is asked from another place than <paramref name="from"/>, where that is given, or holds that place itself, as a
    /// look for a link on the way does before it passes on, where a removal holds the directory what it removes is in.
    /// </summary>
    private sealed class StoppingAsItRemoves(IFileSystem inner, string removed, string? from = null) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => !make && asked is not null && (from ?? anchor) == anchor && Path.GetFullPath(asked) == Path.GetFullPath(removed)
                && Path.GetFullPath(directory) == Path.GetDirectoryName(Path.GetFullPath(removed))
                ? throw new IOException("stopped")
                : base.Hold(anchor, directory, make, asked);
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

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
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
