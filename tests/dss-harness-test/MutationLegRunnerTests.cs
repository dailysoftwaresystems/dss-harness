using System.Collections.Concurrent;
using System.Text.Json;
using NSubstitute;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Mutations;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;
using DssHarness.Core.Testing;
using DssHarness.Core.Waiting;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// One leg's sweep, driven through doubles of what builds and runs: every worker synced from the one reading of the tree,
/// each test binary controlled once before its arms, each arm judged from its own build and run with its sites put back
/// and checked against that reading, a worker that cannot go on retired, and the leg's line the worst of its own and its
/// arms' - each arm beneath it, with its records.
/// </summary>
public sealed partial class MutationLegRunnerTests
{
    private const string LegName = "native";
    private const string SiteObject = "CMakeFiles/fixture.dir/src/fixture.cpp.o";
    private const string Program = "bin/fixture_tests";

    /// <summary>What an arm stopped with its sweep says, once its sites are back.</summary>
    private const string StoppedWhileDriven = "the sweep was stopped while it was driven, and each site was put back as it was";

    /// <summary>What an arm no worker drove before its sweep was stopped says.</summary>
    private const string StoppedUndriven = "the sweep was stopped before a worker drove it";

    /// <summary>How long a test waits for a sweep that should have ended, before it fails rather than hangs.</summary>
    private static readonly TestBound Patience = TestBound.Hang;

    private static readonly VariantKey Variant = new("x86_64", "gcc", "debug", null);

    /// <summary>The tree every sweep here reads: a source, a header, and the texts its arms cite.</summary>
    private static readonly Dictionary<string, string> TreeFiles = new(StringComparer.Ordinal)
    {
        ["src/fixture.cpp"] = "bool within(int c, int b) { return c <= b; }\nbool positive(int c) { return c > 0; }\n",
        ["src/budget.hpp"] = "constexpr int depth = 3;\n",
        ["CMakeLists.txt"] = "add_library(fixture src/fixture.cpp)\n",
        ["texts/charge.before"] = "c <= b",
        ["texts/charge.after"] = "c < b",
        ["texts/charge.diag"] = "charge exceeded",
        ["texts/floor.before"] = "c > 0",
        ["texts/floor.after"] = "c >= 0",
        ["texts/depth.before"] = "int depth = 3",
        ["texts/depth.after"] = "int depth = three",
        ["texts/depth.control-before"] = "int depth = 3",
        ["texts/depth.control-after"] = "int depth = 4",
        ["texts/empty.before"] = string.Empty,
        ["texts/charge.same"] = "c <= b",
        ["texts/depth.control-same"] = "int depth = 3",
        ["texts/twice.before"] = "int c",
    };

    /// <summary>A TEST-RED arm whose mutation reddens one case of three, and says its diagnostic.</summary>
    private static readonly MutationArm ChargeBound = new()
    {
        Id = "charge-bound",
        Line = 1,
        Own = new MutationSite("src/fixture.cpp", "texts/charge.before", "texts/charge.after", 1),
        Kind = RedKind.TestRed,
        Target = "fixture",
        Runner = "fixture_tests",
        Cases = 3,
        Diagnostic = "texts/charge.diag",
        Why = "the charge is pinned",
        Reds = ["Fixture.Charge"],
        Greens = ["Fixture.Depth"],
    };

    /// <summary>A BUILD-RED arm, with its paired positive control.</summary>
    private static readonly MutationArm DepthType = new()
    {
        Id = "depth-type",
        Line = 4,
        Own = new MutationSite("src/budget.hpp", "texts/depth.before", "texts/depth.after", 4),
        Kind = RedKind.BuildRed,
        Target = "fixture",
        Runner = MutationRegistryParser.NoRunner,
        Cases = 0,
        Diagnostic = MutationRegistryParser.PairedControlToken,
        Why = "a depth that is no integer does not compile",
        Control = new PairedControl("texts/depth.control-before", "texts/depth.control-after", 5),
    };

    /// <summary>Another TEST-RED arm of the same binary, reddening another case.</summary>
    private static readonly MutationArm ChargeFloor = ChargeBound with
    {
        Id = "charge-floor",
        Line = 7,
        Own = new MutationSite("src/fixture.cpp", "texts/floor.before", "texts/floor.after", 7),
        Reds = ["Fixture.Floor"],
    };

    /// <summary>
    /// Every build a sweep makes - each worker's whole build, each arm's and each control's - is held to the leg's floor as
    /// the leg's own build is, and one stopped under it names the leg itself as what cleans it: 'clean --legs native'
    /// removes the leg's workers with its build, where no worker's own name is a leg clean takes.
    /// </summary>
    [Fact]
    public async Task EveryBuildASweepMakes_IsHeldToTheLegsFloor_NamingTheLegItselfAsWhatCleansIt()
    {
        var floor = RoomFloor.Beside(LegName, 2L << 30, "/mnt/c", ", where WSL keeps its disk");
        using var sweep = new Sweep { Floor = floor };

        var entry = await sweep.RunAsync([ChargeBound, DepthType]);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.Equal(6, sweep.Builder.Builds.Count);
        Assert.All(sweep.Builder.Builds, build => Assert.Same(floor, build.Floor));
    }

    /// <summary>
    /// Each arm is driven in a worker synced from the one reading of the tree: built as the arm builds - its target, and a
    /// TEST-RED arm's runner - witnessed rebuilt, and run whole or paired with its control, each judged as declared; and
    /// every site is put back as the tree held it. Each arm's line names its worker and its records, which hold its
    /// record; each worker was made under a unit of its own, built whole as the leg builds, and given up.
    /// </summary>
    [Fact]
    public async Task EachArm_IsDrivenInAWorkerSyncedFromOneReading_AndEverySiteIsPutBack()
    {
        using var sweep = new Sweep();

        var entry = await sweep.RunAsync([ChargeBound, DepthType]);

        Assert.Equal((LegVerdict.Passed, "2 arm(s): 2 passed"), (entry.Verdict, entry.Detail));
        Assert.Empty(entry.TimingNotes);
        Assert.Equal(
            [
                ("charge-bound", LegVerdict.Passed, "ran 3 case(s), 1 red as declared, and said its diagnostic"),
                ("depth-type", LegVerdict.Passed, $"the mutation stops the build at {SiteObject}, and its paired control builds"),
            ],
            entry.Arms.Select(arm => (arm.Arm, arm.Verdict, arm.Detail)));

        var charge = entry.Arms[0];
        var depth = entry.Arms[1];

        Assert.Equal(3, charge.Cases);
        Assert.Equal(3, charge.DeclaredCases);
        Assert.Equal(["Fixture.Charge"], charge.Reds);
        Assert.Equal(["Fixture.Charge"], charge.DeclaredReds);
        Assert.Null(depth.Cases);
        Assert.Equal(0, depth.DeclaredCases);
        Assert.Null(depth.Reds);

        foreach (var arm in entry.Arms)
        {
            Assert.Contains(arm.Worker, new int?[] { 1, 2 });
            Assert.Equal(sweep.Records(arm.Arm), arm.Records);

            using var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(arm.Records!, MutationRecords.ArmRecordFileName)));

            Assert.Equal(arm.Arm, record.RootElement.GetProperty("arm").GetString());
            Assert.Equal("passed", record.RootElement.GetProperty("verdict").GetString());
            Assert.Equal(arm.Worker, record.RootElement.GetProperty("worker").GetInt32());
        }

        // One reading, every worker synced from it, and every site as the tree held it once the sweep is done.
        Assert.Equal(1, sweep.Reader!.Reads);
        Assert.Equal([sweep.Worker(1), sweep.Worker(2)], sweep.Copies.Synced.Select(sync => sync.Worker).Order(StringComparer.Ordinal));
        Assert.All(sweep.Copies.Synced, sync => Assert.Same(sweep.Reading, sync.Reading));
        Assert.Equal([sweep.Worker(1), sweep.Worker(2)], sweep.Copies.Released.Order(StringComparer.Ordinal));

        foreach (var worker in new[] { sweep.Worker(1), sweep.Worker(2) })
        {
            foreach (var site in new[] { "src/fixture.cpp", "src/budget.hpp" })
            {
                Assert.Equal(TreeFiles[site], File.ReadAllText(Path.Combine(worker, site)));
            }
        }

        // Each build where the sweep's rules put it, in a worker and never the tree, building what it was meant to.
        var builds = sweep.Builder.Builds.ToDictionary(build => build.Leg, StringComparer.Ordinal);

        Assert.Equal(
            [
                "native/arms/charge-bound",
                "native/arms/depth-type",
                "native/arms/depth-type/control",
                "native/controls/fixture_tests",
                "native/workers/1",
                "native/workers/2",
            ],
            builds.Keys.Order(StringComparer.Ordinal));
        Assert.All(sweep.Builder.Builds, build => Assert.Contains(build.TreeRoot, new[] { sweep.Worker(1), sweep.Worker(2) }));
        Assert.Null(builds["native/workers/1"].Project.Targets);
        Assert.Equal(["fixture", "fixture_tests"], builds["native/arms/charge-bound"].Project.Targets);
        Assert.Equal(["bin/fixture", Program], builds["native/arms/charge-bound"].Project.BuildOutputs.Select(output => output.For("linux")));
        Assert.Equal(["fixture"], builds["native/arms/depth-type"].Project.Targets);
        Assert.Equal(["fixture"], builds["native/arms/depth-type/control"].Project.Targets);
        Assert.Equal(["fixture_tests"], builds["native/controls/fixture_tests"].Project.Targets);
        Assert.Equal([Program], builds["native/controls/fixture_tests"].Project.BuildOutputs.Select(output => output.For("linux")));

        // The control unbounded, run once; the arm bounded by it, told its diagnostic, its records its own.
        var runs = sweep.Tests.Runs.ToDictionary(run => run.Leg, StringComparer.Ordinal);
        var control = runs["native/controls/fixture_tests"];
        var mutated = runs["native/arms/charge-bound"];

        Assert.Equal(2, sweep.Tests.Runs.Count);
        Assert.Equal((null, null), (control.Bound, control.Diagnostic));
        Assert.Equal(Path.Combine(sweep.RunDirectory, LegName, MutationRecords.ControlsDirectory, "fixture_tests"), control.RecordDirectory);
        // The fixture's report gives its cases no time, so the whole unmutated run is its start and exit.
        Assert.Equal(PristineJudge.Bound(Tests.Took, Tests.Took, 10), mutated.Bound);
        Assert.Equal("charge exceeded", mutated.Diagnostic);
        Assert.Equal(sweep.Records("charge-bound"), mutated.RecordDirectory);
        Assert.Equal(Path.Combine(sweep.WorkerBuild(charge.Worker!.Value), Program), mutated.Program);
        Assert.Equal(["--gtest_output=xml:{report}"], mutated.ReportArgs);
        Assert.Equal(sweep.Worker(charge.Worker!.Value), mutated.WorkingDirectory);

        // A unit for each worker and each arm, the room a worker's copy needs claimed by it alone, and only the first settles.
        var units = sweep.Admissions.ToList();

        Assert.Equal(["charge-bound", "depth-type", "worker-1", "worker-2"], units.Select(unit => unit.Unit).Order(StringComparer.Ordinal));
        Assert.Equal(TreeFiles.Values.Sum(text => (long)text.Length), units.Single(unit => unit.Unit == "worker-1").Room?.Bytes);
        Assert.All(units.Where(unit => !unit.Unit.StartsWith("worker-", StringComparison.Ordinal)), unit => Assert.Null(unit.Room));
        Assert.StartsWith("worker-", Assert.Single(units, unit => unit.Settle).Unit, StringComparison.Ordinal);

        // What each takes of the memory is kept as its kind's: an arm says what the next arm takes, and a worker what the next worker.
        Assert.All(units, unit => Assert.Equal(unit.Unit.StartsWith("worker-", StringComparison.Ordinal) ? "workers" : "arms", unit.CountedAs));

        // Each worker's abandoned claim released before it was claimed; what depends on an arm's sites asked of what its
        // build builds; and no build started while a site it builds was dated ahead of the clock.
        Assert.Equal([sweep.Worker(1), sweep.Worker(2)], sweep.Copies.Abandoned.Order(StringComparer.Ordinal));
        Assert.Contains(sweep.Builder.Graph.AskedOfTargets, targets => targets.SequenceEqual(["fixture", "fixture_tests"]));
        Assert.Contains(sweep.Builder.Graph.AskedOfTargets, targets => targets.SequenceEqual(["fixture"]));
        Assert.Empty(sweep.Builder.DatedAhead);
    }

    /// <summary>
    /// Each worker is synced and built for the leg's own variant, its sanitizer included: kept under that variant's key, it
    /// builds in its own build/&lt;key&gt; - the directory its sync withholds as the sweep's own - never in the directory the
    /// variant's name gives the tree's own build, which spelt that name out a second time in a worker's every path. What
    /// the sweep says as it makes and builds each names the variant, which the key in its paths does not.
    /// </summary>
    [Fact]
    public async Task EachWorker_IsSyncedAndBuiltForTheLegsOwnVariant_InABuildDirectoryNamedByItsKey()
    {
        var sanitized = Variant with { Sanitizer = "asan" };
        using var sweep = new Sweep { LegVariant = sanitized };
        var family = MutationWorkers.Of(sweep.Tree, sanitized);

        await sweep.RunAsync([ChargeBound, DepthType]);

        Assert.Equal([family.PathOf(1), family.PathOf(2)], sweep.Copies.Synced.Select(sync => sync.Worker).Order(StringComparer.Ordinal));
        Assert.Equal(
            [Path.Combine(family.PathOf(1), "build", sanitized.CopyKey), Path.Combine(family.PathOf(2), "build", sanitized.CopyKey)],
            sweep.Builder.Builds.Select(build => build.BuildDirectory).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        Assert.All(sweep.Builder.Builds, build => Assert.Equal(sanitized, build.Variant));
        Assert.Contains($"worker 1: making '{family.PathOf(1)}' the tree as it was read, for {sanitized.DirectoryName}", sweep.Said);
        Assert.Contains($"worker 1: building {sanitized.DirectoryName} whole, in '{family.BuildDirectoryOf(1)}'", sweep.Said);
    }

    /// <summary>
    /// A worker an earlier sweep left holds its copy already, so making it again claims no room for one; a worker not yet
    /// made claims the room its copy takes.
    /// </summary>
    [Fact]
    public async Task AWorkerAlreadyThere_ClaimsNoRoomForItsCopy()
    {
        using var sweep = new Sweep();
        Directory.CreateDirectory(sweep.Worker(1));

        await sweep.RunAsync([ChargeBound, DepthType]);

        var units = sweep.Admissions.ToList();

        Assert.Null(units.Single(unit => unit.Unit == "worker-1").Room);
        Assert.Equal(TreeFiles.Values.Sum(text => (long)text.Length), units.Single(unit => unit.Unit == "worker-2").Room?.Bytes);
    }

    /// <summary>
    /// Where the room for its workers cannot be measured, the sweep runs every worker it wants, warning of it at once - a
    /// sweep can take hours - and saying so on the leg's line.
    /// </summary>
    [Fact]
    public async Task RoomThatCannotBeMeasured_IsWarnedOfAtOnce_AndSaidOnTheLegsLine()
    {
        using var sweep = new Sweep();
        sweep.Files = new ScriptedRoom(sweep.Harness.FileSystem, 0) { Unreadable = "the disk would not say" };

        var entry = await sweep.RunAsync([ChargeBound, DepthType]);

        const string Why = "the room for its workers could not be measured: the disk would not say";

        Assert.Equal((LegVerdict.Passed, $"2 arm(s): 2 passed; {Why}"), (entry.Verdict, entry.Detail));
        Assert.Contains($"native: {Why}", sweep.Harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Equal(2, sweep.Copies.Synced.Count);
    }

    /// <summary>
    /// An arm whose target the leg's build does not build, or whose runner builds no program there, is violated before
    /// anything of it is built or run: its declaration names what this leg cannot give it.
    /// </summary>
    [Fact]
    public async Task AnArmWhoseTargetOrRunnerTheBuildDoesNotMake_IsViolated_BeforeAnythingIsBuilt()
    {
        using var sweep = new Sweep { Workers = 1 };

        var entry = await sweep.RunAsync(
        [
            ChargeBound with { Id = "ghost-target", Target = "ghost" },
            ChargeBound with { Id = "ghost-runner", Line = 9, Runner = "ghost_tests" },
        ]);

        Assert.Equal(
            [
                (LegVerdict.Violated, "target 'ghost' is built by no line of the leg's build"),
                (LegVerdict.Violated, "runner 'ghost_tests' is built by no line of the leg's build"),
            ],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
        Assert.DoesNotContain(sweep.Builder.Builds, build => build.Leg.Contains("/arms/", StringComparison.Ordinal));
    }

    /// <summary>
    /// An unmutated binary that does not build decides the leg's own verdict, as its build's, and stops each of its arms
    /// unrun; an arm of no binary is still driven.
    /// </summary>
    [Fact]
    public async Task AControlThatDoesNotBuild_DecidesTheLeg_AndStopsItsBinarysArms()
    {
        using var sweep = new Sweep { Workers = 1 };
        sweep.Builder.Answer = request => request.Leg.EndsWith("/controls/fixture_tests", StringComparison.Ordinal)
            ? ReachedVerdict.Of(LegVerdict.Failed, "build exited 1")
            : null;

        var entry = await sweep.RunAsync([ChargeBound, DepthType]);

        Assert.Equal(
            (LegVerdict.Failed, "the unmutated build of fixture_tests: build exited 1; 2 arm(s): 1 stopped, 1 passed"),
            (entry.Verdict, entry.Detail));
        Assert.Equal(
            [
                (LegVerdict.Stopped, "the unmutated build of fixture_tests did not pass"),
                (LegVerdict.Passed, $"the mutation stops the build at {SiteObject}, and its paired control builds"),
            ],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
        Assert.Empty(sweep.Tests.Runs);
    }

    /// <summary>
    /// The unmutated run of a binary is controlled once, whatever number of its arms there are; one that does not pass
    /// decides the leg's own verdict and stops each of its arms, saying why, with nothing of them built or run.
    /// </summary>
    [Fact]
    public async Task AControlThatDoesNotPass_DecidesTheLeg_AndStopsEachArmOfItsBinary()
    {
        using var sweep = new Sweep { Workers = 1 };
        sweep.Tests.Answer = request => request.Bound is null ? Tests.Ran(["Fixture.Depth"]) : Tests.Judged(request);

        var entry = await sweep.RunAsync([ChargeBound, ChargeFloor]);

        Assert.Equal(LegVerdict.Failed, entry.Verdict);
        Assert.Equal("the unmutated fixture_tests has 1 red: Fixture.Depth; 2 arm(s): 2 stopped", entry.Detail);
        Assert.All(entry.Arms, arm => Assert.Equal(
            (LegVerdict.Stopped, $"the unmutated fixture_tests has 1 red, so no mutation of it proves anything; its run's log: '{sweep.ControlLog("fixture_tests")}'", null, null),
            (arm.Verdict, arm.Detail, arm.Worker, arm.Records)));
        Assert.Single(sweep.Tests.Runs);
        Assert.DoesNotContain(sweep.Builder.Builds, build => build.Leg.Contains("/arms/", StringComparison.Ordinal));
    }

    /// <summary>
    /// A red control names its log on each arm it stops, and the leg's line carries the control itself beneath its arms:
    /// its verdict, its red cases, where its records are - and nothing of ctest, which it was not asked (the subject's
    /// tests run through no runner here).
    /// </summary>
    [Fact]
    public async Task ARedControl_NamesItsLogOnEachArmItStops()
    {
        using var sweep = new Sweep { Workers = 1 };
        sweep.Tests.Answer = request => request.Bound is null ? Tests.Ran(["Fixture.Depth"]) : Tests.Judged(request);

        var entry = await sweep.RunAsync([ChargeBound, ChargeFloor]);

        var control = Assert.Single(entry.Controls);

        Assert.Equal(
            ("fixture_tests", "failed", "the unmutated fixture_tests has 1 red: Fixture.Depth", "Fixture.Depth", sweep.Controls("fixture_tests"), null, null),
            (control.Runner, control.Verdict, control.Detail, Assert.Single(control.Reds), control.Records, control.Ctest?.Matched, control.Ctest?.Unread));
        Assert.All(entry.Arms, arm => Assert.EndsWith($"; its run's log: '{sweep.ControlLog("fixture_tests")}'", arm.Detail, StringComparison.Ordinal));
    }

    /// <summary>
    /// A red control asks ctest what it registers for its red cases once per runner per sweep, in the worker that ran the
    /// control, after its build - as the control itself is asked - with the binary that control ran and the cases it
    /// reddened. A green control asks nothing, and nothing is said of ctest where the answer said nothing.
    /// </summary>
    [Fact]
    public async Task ARedControl_AsksCtest_OncePerRunner_WithItsBinaryAndRedCases()
    {
        using var throughCtest = new Sweep { Workers = 1, Test = CtestSettings() };
        throughCtest.Tests.Answer = request => request.Bound is null ? Tests.Ran(["Fixture.Depth"]) : Tests.Judged(request);

        var entry = await throughCtest.RunAsync([ChargeBound, ChargeFloor]);

        Assert.Equal(LegVerdict.Failed, entry.Verdict);

        var asked = Assert.Single(throughCtest.Ctests.Asked);

        Assert.Equal(["Fixture.Depth"], asked.RedCases);
        Assert.StartsWith(throughCtest.Worker(1), asked.Program, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        Assert.EndsWith("fixture_tests", asked.Program, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

        using var green = new Sweep { Workers = 1, Test = CtestSettings() };

        var passed = await green.RunAsync([ChargeBound, ChargeFloor]);

        Assert.Empty(passed.Controls);
        Assert.Empty(green.Ctests.Asked);
    }

    /// <summary>
    /// What ctest could not say is said - on the leg's line, after the red cases, and beneath the leg, as the control's
    /// why - and changes no verdict: the arms are stopped by the red control alone, and what ctest registered, where it
    /// answered, is said the same way.
    /// </summary>
    [Fact]
    public async Task WhatCtestCouldNotSay_IsSaid_AndChangesNoVerdict()
    {
        using var unread = new Sweep { Workers = 1, Test = CtestSettings() };
        unread.Tests.Answer = request => request.Bound is null ? Tests.Ran(["Fixture.Depth"]) : Tests.Judged(request);
        unread.Ctests.Answer = _ => CtestAsked.Refused("ctest exited 1");

        var entry = await unread.RunAsync([ChargeBound]);

        Assert.Equal(LegVerdict.Failed, entry.Verdict);
        Assert.Equal(
            "the unmutated fixture_tests has 1 red: Fixture.Depth; what ctest registers for it could not be read: ctest exited 1; 1 arm(s): 1 stopped",
            entry.Detail);
        Assert.Equal((null, "ctest exited 1"), (Assert.Single(entry.Controls).Ctest?.Matched, Assert.Single(entry.Controls).Ctest?.Unread));
        Assert.StartsWith("the unmutated fixture_tests has 1 red, so no mutation of it proves anything", Assert.Single(entry.Arms).Detail, StringComparison.Ordinal);
        Assert.EndsWith($"; its run's log: '{unread.ControlLog("fixture_tests")}'", Assert.Single(entry.Arms).Detail, StringComparison.Ordinal);

        using var answered = new Sweep { Workers = 1, Test = CtestSettings() };
        answered.Tests.Answer = request => request.Bound is null ? Tests.Ran(["Fixture.Depth"]) : Tests.Judged(request);
        answered.Ctests.Answer = _ => CtestAsked.Said(CtestMatch.Of(
            CtestMatched.ByName,
            [new CtestTestLine("lex.depth", ["Fixture.Depth"], [new NotApplied("TIMEOUT", ["120"])])],
            "ctest registers 'Fixture.Depth' as test 'lex.depth', whose TIMEOUT (120) a sweep does not apply"));

        var said = await answered.RunAsync([ChargeBound]);

        Assert.Equal(
            "the unmutated fixture_tests has 1 red: Fixture.Depth; ctest registers 'Fixture.Depth' as test 'lex.depth', whose TIMEOUT (120) a sweep does not apply; 1 arm(s): 1 stopped",
            said.Detail);

        var ctest = Assert.Single(said.Controls).Ctest!;

        Assert.Equal("by-name", ctest.Matched);
        Assert.Null(ctest.Unread);
        Assert.Equal([("lex.depth", "Fixture.Depth", "TIMEOUT", "120")], ctest.Tests.Select(test => (test.Test, string.Join(", ", test.Cases), test.NotApplied[0].Name, test.NotApplied[0].Value[0])));
    }

    /// <summary>The test settings of a leg whose tests run through ctest, started in the build directory it made.</summary>
    private static TestConfig CtestSettings() => new()
    {
        All = new TestInvocation { Runner = "ctest", Args = ["--test-dir", "{buildDir}"], WorkingDirectory = "{buildDir}" },
    };

    /// <summary>
    /// A control that cannot be built and run at all is the leg's own verdict, as it would be for a build of the leg, and
    /// stops only its binary's arms: every other arm is still driven.
    /// </summary>
    [Fact]
    public async Task AControlThatCannotRun_IsTheLegsOwn_AndStopsOnlyItsBinarysArms()
    {
        using var sweep = new Sweep { Workers = 1 };
        sweep.Builder.Throws = request => request.Leg.EndsWith("controls/fixture_tests", StringComparison.Ordinal)
            ? new HarnessException(HarnessExit.ToolMissing, "cmake is missing")
            : null;

        var entry = await sweep.RunAsync([ChargeBound, DepthType]);

        Assert.Equal("the unmutated fixture_tests could not be built and run: cmake is missing; 2 arm(s): 1 stopped, 1 passed", entry.Detail);
        Assert.Equal(LegVerdict.Stopped, entry.Verdict);
        Assert.Equal(
            [
                (LegVerdict.Stopped, "the unmutated fixture_tests could not be built and run, so nothing could tell what a mutation of it changed"),
                (LegVerdict.Passed, $"the mutation stops the build at {SiteObject}, and its paired control builds"),
            ],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
    }

    /// <summary>
    /// A site its worker's copy does not hold as the sweep read it cannot be put back as the tree held it: the arm is
    /// poisoned, whatever its run said, and its worker is retired, so with no other worker every arm after it is stopped,
    /// saying why.
    /// </summary>
    [Fact]
    public async Task ASiteThatCannotBePutBack_PoisonsItsArm_AndRetiresItsWorker()
    {
        using var sweep = new Sweep { Workers = 1 };
        sweep.Copies.AfterSync = worker => File.AppendAllText(Path.Combine(worker, "src", "fixture.cpp"), "// stray\n");

        var entry = await sweep.RunAsync([ChargeBound, ChargeFloor]);

        const string Why = "'src/fixture.cpp' does not hold what the tree held when the sweep read it";

        Assert.Equal((LegVerdict.Poisoned, "2 arm(s): 1 poisoned, 1 stopped"), (entry.Verdict, entry.Detail));
        Assert.Equal(
            [
                (LegVerdict.Poisoned, $"a site could not be put back as it was, so its worker drives no other arm: {Why}"),
                (LegVerdict.Stopped, $"no worker was left to drive it: worker 1 was retired, a site of arm 'charge-bound' could not be put back as it was: {Why}"),
            ],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
        Assert.Equal(sweep.Records("charge-bound"), entry.Arms[0].Records);
    }

    /// <summary>
    /// A worker retired for a site it could not put back drives no other arm, and the other workers drive the rest: the
    /// write that failed is named beside what the site held after it.
    /// </summary>
    [Fact]
    public async Task AWorkerRetiredForASite_LeavesTheOtherWorkersToDriveTheRest()
    {
        using var sweep = new Sweep();
        sweep.Sites = site => new FailingRestore(site, "budget.hpp", TreeFiles["src/budget.hpp"]);

        var entry = await sweep.RunAsync([ChargeBound, DepthType, ChargeFloor]);

        Assert.Equal((LegVerdict.Poisoned, "3 arm(s): 1 poisoned, 2 passed"), (entry.Verdict, entry.Detail));
        Assert.Equal(
            "a site could not be put back as it was, so its worker drives no other arm: writing 'src/budget.hpp' back failed: the disk went away; "
            + "'src/budget.hpp' does not hold what the tree held when the sweep read it",
            entry.Arms.Single(arm => arm.Arm == "depth-type").Detail);
        Assert.All(entry.Arms.Where(arm => arm.Arm != "depth-type"), arm => Assert.Equal(LegVerdict.Passed, arm.Verdict));
    }

    /// <summary>
    /// Each site of an arm is put back on its own: one whose writing back fails keeps no other from being put back, and
    /// only it is named as not holding what the tree held.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASiteThatCannotBePutBack_KeepsNoOtherSiteOfItsArmFromBeingPutBack(bool denied)
    {
        using var sweep = new Sweep { Workers = 1 };
        sweep.Sites = site => new FailingRestore(site, "fixture.cpp", TreeFiles["src/fixture.cpp"], denied);

        var coupled = ChargeBound with { Coupled = [new MutationSite("src/budget.hpp", "texts/depth.control-before", "texts/depth.control-after", 2)] };

        var entry = await sweep.RunAsync([coupled]);

        Assert.Equal(
            (LegVerdict.Poisoned, "a site could not be put back as it was, so its worker drives no other arm: writing 'src/fixture.cpp' back failed: the disk went away; 'src/fixture.cpp' does not hold what the tree held when the sweep read it"),
            (entry.Arms[0].Verdict, entry.Arms[0].Detail));
        Assert.Equal(TreeFiles["src/budget.hpp"], File.ReadAllText(Path.Combine(sweep.Worker(1), "src", "budget.hpp")));
        Assert.Contains("c < b", File.ReadAllText(Path.Combine(sweep.Worker(1), "src", "fixture.cpp")), StringComparison.Ordinal);
    }

    /// <summary>
    /// A site gone once its writing back failed cannot be put back as the tree held it: said gone, it poisons its arm.
    /// </summary>
    [Fact]
    public async Task ASiteGone_PoisonsItsArm()
    {
        using var gone = new Sweep { Workers = 1 };
        gone.Sites = site => new FailingRestore(site, "fixture.cpp", TreeFiles["src/fixture.cpp"]);
        gone.Tests.Answer = request => Tests.Ran(request.Bound is null ? [] : ["Fixture.Charge"]);
        gone.Tests.Before = (request, _) =>
        {
            if (request.Bound is not null)
            {
                File.Delete(Path.Combine(request.WorkingDirectory, "src", "fixture.cpp"));
            }

            return Task.CompletedTask;
        };

        var lost = await gone.RunAsync([ChargeBound]);

        Assert.Equal(
            (LegVerdict.Poisoned, "a site could not be put back as it was, so its worker drives no other arm: writing 'src/fixture.cpp' back failed: the disk went away; 'src/fixture.cpp' is gone"),
            (lost.Arms[0].Verdict, lost.Arms[0].Detail));
    }

    /// <summary>
    /// A site a row spells otherwise than the tree spells it - found all the same where the file system folds case, and
    /// then nothing its putting back could be checked against - is violated before it is written, naming the tree's
    /// spelling, on every machine alike: its own site, or a coupled one. Its worker is not retired, and drives the next arm.
    /// </summary>
    [Fact]
    public async Task ASiteSpeltInAnotherCase_IsViolatedBeforeItIsWritten()
    {
        using var sweep = new Sweep { Workers = 1 };
        RecordingWrites writes = null!;
        sweep.Sites = site => writes = new RecordingWrites(site);

        var shouted = ChargeBound with { Id = "charge-shouted", Own = ChargeBound.Own with { Site = "src/Fixture.cpp" } };
        var coupled = ChargeBound with { Id = "charge-coupled", Line = 2, Coupled = [new MutationSite("SRC/budget.hpp", "texts/depth.control-before", "texts/depth.control-after", 3)] };

        var entry = await sweep.RunAsync([shouted, coupled, ChargeFloor]);

        Assert.Equal(
            [
                (LegVerdict.Violated, "site 'src/Fixture.cpp' is spelt 'src/fixture.cpp' in the tree, and a row names a file as the tree spells it"),
                (LegVerdict.Violated, "site 'SRC/budget.hpp' is spelt 'src/budget.hpp' in the tree, and a row names a file as the tree spells it"),
                (LegVerdict.Passed, "ran 3 case(s), 1 red as declared, and said its diagnostic"),
            ],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
        Assert.Equal(["native/arms/charge-floor"], sweep.Builder.Builds.Select(build => build.Leg).Where(leg => leg.Contains("/arms/", StringComparison.Ordinal)));

        // Written twice, both for the arm that was driven: mutated, and put back.
        Assert.Equal(2, writes.Written.Count);
    }

    /// <summary>
    /// A site its worker holds that the sweep's reading of the tree does not - a file a build made there after the tree
    /// was read - is violated before it is written: nothing could vouch for what it held once it was put back. Its worker
    /// is not retired.
    /// </summary>
    [Fact]
    public async Task ASiteTheReadingNeverHeld_IsViolatedBeforeItIsWritten()
    {
        using var sweep = new Sweep { Workers = 1 };
        RecordingWrites writes = null!;
        sweep.Sites = site => writes = new RecordingWrites(site);
        sweep.Copies.AfterSync = worker =>
        {
            Directory.CreateDirectory(Path.Combine(worker, "src", "gen"));
            File.WriteAllText(Path.Combine(worker, "src", "gen", "fixture.cpp"), TreeFiles["src/fixture.cpp"]);
        };

        var entry = await sweep.RunAsync([ChargeBound with { Id = "charge-made", Own = ChargeBound.Own with { Site = "src/gen/fixture.cpp" } }, ChargeFloor]);

        Assert.Equal(
            [
                (LegVerdict.Violated, "site 'src/gen/fixture.cpp' is no file the sweep's reading of the tree holds - one a build makes there, or one sync leaves out - so nothing vouches for what it holds"),
                (LegVerdict.Passed, "ran 3 case(s), 1 red as declared, and said its diagnostic"),
            ],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
        Assert.Equal(2, writes.Written.Count);
        Assert.All(writes.Written, path => Assert.EndsWith(Path.Combine("src", "fixture.cpp"), path, StringComparison.Ordinal));
    }

    /// <summary>
    /// A mutation that changes nothing - its after-text its before-text again - is violated before anything of the arm is
    /// built or written: built and run it would redden nothing, and read as a mutation no test caught. So is a paired
    /// control that changes nothing, which would build as the unmutated tree builds and prove nothing of the site; and
    /// so is a coupled site's, naming that site and never the arm's own.
    /// </summary>
    [Fact]
    public async Task AMutationThatChangesNothing_IsViolated_BeforeAnythingIsBuilt()
    {
        using var sweep = new Sweep { Workers = 1 };
        RecordingWrites writes = null!;
        sweep.Sites = site => writes = new RecordingWrites(site);

        var same = ChargeBound with { Id = "charge-same", Own = ChargeBound.Own with { After = "texts/charge.same" } };
        var idle = DepthType with { Id = "depth-idle", Line = 9, Control = new PairedControl("texts/depth.control-before", "texts/depth.control-same", 10) };
        var coupled = ChargeBound with { Id = "charge-coupled", Line = 12, Coupled = [new MutationSite("src/budget.hpp", "texts/depth.control-before", "texts/depth.control-same", 13)] };
        var own = same with { Id = "charge-own-same", Line = 15, Coupled = [new MutationSite("src/budget.hpp", "texts/depth.before", "texts/depth.after", 16)] };

        var entry = await sweep.RunAsync([same, idle, coupled, own]);

        Assert.Equal(
            [
                (LegVerdict.Violated, "the text in 'texts/charge.same' is the text in 'texts/charge.before', so replacing one with the other changes nothing in 'src/fixture.cpp'"),
                (LegVerdict.Violated, "the text in 'texts/depth.control-same' is the text in 'texts/depth.control-before', so replacing one with the other changes nothing in 'src/budget.hpp'"),
                (LegVerdict.Violated, "the text in 'texts/depth.control-same' is the text in 'texts/depth.control-before', so replacing one with the other changes nothing in 'src/budget.hpp'"),
                (LegVerdict.Violated, "the text in 'texts/charge.same' is the text in 'texts/charge.before', so replacing one with the other changes nothing in 'src/fixture.cpp'"),
            ],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
        Assert.DoesNotContain(sweep.Builder.Builds, build => build.Leg.Contains("/arms/", StringComparison.Ordinal));
        Assert.Empty(writes.Written);
    }

    /// <summary>
    /// A before-text its site does not hold exactly once is violated before anything of the arm is built or written,
    /// saying how often it occurs and nothing else: no times, where the site moved under the arm; twice, where the arm
    /// does not say which it hits; a paired control's, counted in the site as the tree holds it; and a coupled site's,
    /// counted in that site and naming it, never the arm's own - which here holds it twice.
    /// </summary>
    [Fact]
    public async Task ABeforeTextNotThereExactlyOnce_IsViolated_SayingHowOften()
    {
        using var sweep = new Sweep { Workers = 1 };
        RecordingWrites writes = null!;
        sweep.Sites = site => writes = new RecordingWrites(site);

        var moved = DepthType with { Id = "depth-moved", Own = DepthType.Own with { Before = "texts/depth.after", After = "texts/depth.before" } };
        var twice = ChargeBound with { Id = "charge-twice", Line = 6, Own = ChargeBound.Own with { Before = "texts/twice.before" } };
        var control = DepthType with { Id = "depth-control", Line = 9, Control = new PairedControl("texts/depth.after", "texts/depth.control-after", 10) };
        var coupled = ChargeBound with { Id = "charge-coupled", Line = 12, Coupled = [new MutationSite("src/budget.hpp", "texts/twice.before", "texts/depth.control-after", 13)] };
        var own = twice with { Id = "charge-own-twice", Line = 15, Coupled = [new MutationSite("src/budget.hpp", "texts/depth.before", "texts/depth.after", 16)] };

        var entry = await sweep.RunAsync([moved, twice, control, coupled, own]);

        Assert.Equal(
            [
                (LegVerdict.Violated, "the text in 'texts/depth.after' stands nowhere in 'src/budget.hpp'"),
                (LegVerdict.Violated, "the text in 'texts/twice.before' stands twice in 'src/fixture.cpp', not once"),
                (LegVerdict.Violated, "the text in 'texts/depth.after' stands nowhere in 'src/budget.hpp'"),
                (LegVerdict.Violated, "the text in 'texts/twice.before' stands nowhere in 'src/budget.hpp'"),
                (LegVerdict.Violated, "the text in 'texts/twice.before' stands twice in 'src/fixture.cpp', not once"),
            ],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
        Assert.DoesNotContain(sweep.Builder.Builds, build => build.Leg.Contains("/arms/", StringComparison.Ordinal));
        Assert.Empty(writes.Written);
    }

    /// <summary>
    /// A site that is no file at all - the worker's copy does not hold it, and the sweep's reading of the tree holds it
    /// under no spelling - is violated before anything of the arm is built, said missing and nothing else: its own
    /// site, or a coupled one.
    /// </summary>
    [Fact]
    public async Task ASiteThatIsNoFile_IsViolated_SaidMissing()
    {
        using var sweep = new Sweep { Workers = 1 };

        var entry = await sweep.RunAsync([ChargeBound with { Id = "charge-nowhere", Own = ChargeBound.Own with { Site = "src/nowhere.cpp" } }]);

        Assert.Equal(
            (LegVerdict.Violated, "site 'src/nowhere.cpp' is not a file in the worker's copy of the tree"),
            (entry.Arms[0].Verdict, entry.Arms[0].Detail));
        Assert.DoesNotContain(sweep.Builder.Builds, build => build.Leg.Contains("/arms/", StringComparison.Ordinal));

        // A coupled site that is no file is said missing as its arm's own is, though its own is there.
        var coupled = ChargeBound with
        {
            Id = "charge-coupled",
            Line = 2,
            Coupled = [new MutationSite("src/nowhere.hpp", "texts/depth.control-before", "texts/depth.control-after", 3)],
        };

        var beside = await sweep.RunAsync([coupled]);

        Assert.Equal(
            (LegVerdict.Violated, "site 'src/nowhere.hpp' is not a file in the worker's copy of the tree"),
            (beside.Arms[0].Verdict, beside.Arms[0].Detail));
        Assert.DoesNotContain(sweep.Builder.Builds, build => build.Leg.Contains("/arms/", StringComparison.Ordinal));
    }

    /// <summary>
    /// An arm that reaches its run with no unmutated run to bound it - its control found no program where its
    /// pre-flight then found one, which the two never do - says so, as the defect it is: never run with no bound, nor
    /// stopped the moment it starts and read as a hang.
    /// </summary>
    [Fact]
    public async Task AnArmReachingItsRunWithNothingToBoundIt_IsPoisoned_SayingSo_AndIsNeverRun()
    {
        using var sweep = new Sweep { Workers = 1 };
        var asked = 0;

        // The control asks first, and is told the runner builds no program; whoever asks after it is told it builds one.
        sweep.Builder.Graph.Programs = target => Interlocked.Increment(ref asked) == 1 ? WorkerProgram.None($"runner '{target}' builds no program") : null;

        var entry = await sweep.RunAsync([ChargeBound]);

        Assert.Equal(
            [(LegVerdict.Poisoned, "the sweep could not judge this arm, InvalidOperationException: no unmutated run of 'fixture_tests' bounds the run of arm 'charge-bound'")],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
        Assert.Empty(sweep.Tests.Runs);
        Assert.Equal(TreeFiles["src/fixture.cpp"], File.ReadAllText(Path.Combine(sweep.Worker(1), "src", "fixture.cpp")));
    }

    /// <summary>
    /// A defect of the harness's in one arm poisons that arm, naming it, and retires its worker, whose copy nothing then
    /// vouches for; the site is still put back.
    /// </summary>
    [Fact]
    public async Task ADefectInOneArm_PoisonsIt_AndRetiresItsWorker_AndTheSiteIsPutBack()
    {
        using var sweep = new Sweep { Workers = 1 };
        sweep.Tests.Before = (request, _) => request.Bound is null ? Task.CompletedTask : throw new InvalidOperationException("the report vanished");

        var entry = await sweep.RunAsync([ChargeBound, ChargeFloor]);

        const string Defect = "the sweep could not judge this arm, InvalidOperationException: the report vanished";

        Assert.Equal(
            [
                (LegVerdict.Poisoned, Defect),
                (LegVerdict.Stopped, $"no worker was left to drive it: worker 1 was retired, arm 'charge-bound' ended in a defect: {Defect}"),
            ],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
        Assert.Equal(TreeFiles["src/fixture.cpp"], File.ReadAllText(Path.Combine(sweep.Worker(1), "src", "fixture.cpp")));
    }

    /// <summary>
    /// A refusal of the run from inside an arm ends the sweep, as it ends any leg's work, once every site is put back -
    /// and the leg's line is still its answer, naming the refusal as what ends the run: each arm judged before it keeps
    /// its verdict, the arm it was raised in is stopped saying so, and each arm no worker reached is stopped too.
    /// </summary>
    [Fact]
    public async Task ARefusalFromInsideAnArm_EndsTheSweep_OnceEverySiteIsPutBack_AndTheLegsLineIsKept()
    {
        using var sweep = new Sweep { Workers = 1 };
        sweep.Builder.Throws = request => request.Leg == "native/arms/charge-bound"
            ? new HarnessException(HarnessExit.ConfigInvalid, "a setting is wrong.")
            : null;

        var entry = await sweep.RunAsync([DepthType, ChargeBound, ChargeFloor]);

        Assert.Equal((HarnessExit.ConfigInvalid, "a setting is wrong."), (entry.EndsTheRun?.ExitCode, entry.EndsTheRun?.Message));
        Assert.Equal((LegVerdict.Stopped, "3 arm(s): 2 stopped, 1 passed"), (entry.Verdict, entry.Detail));
        Assert.Equal(
            [
                ("charge-bound", LegVerdict.Stopped, "a refusal of the run ended the sweep while it was driven, and each site was put back as it was: a setting is wrong"),
                ("depth-type", LegVerdict.Passed, $"the mutation stops the build at {SiteObject}, and its paired control builds"),
                ("charge-floor", LegVerdict.Stopped, StoppedUndriven),
            ],
            entry.Arms.Select(arm => (arm.Arm, arm.Verdict, arm.Detail)));
        sweep.AssertEverySiteAsTheTreeHoldsIt();
        Assert.Equal([sweep.Worker(1)], sweep.Copies.Released);
    }

    /// <summary>
    /// A refusal of the run raised while an arm still waits for its machine ends the sweep as one from inside an arm
    /// does: the arm, of which nothing was written, is stopped with those no worker drove, and the arms judged before it
    /// are kept on the leg's line.
    /// </summary>
    [Fact]
    public async Task ARefusalAsAnArmWaitsForItsMachine_EndsTheSweep_AndTheLegsLineIsKept()
    {
        using var sweep = new Sweep
        {
            Workers = 1,
            Admit = unit => unit.Unit == "charge-bound"
                ? throw new HarnessException(HarnessExit.Refused, "the record of this machine's heavy legs could not be read")
                : (Admission?)null,
        };

        var entry = await sweep.RunAsync([DepthType, ChargeBound, ChargeFloor]);

        Assert.Equal(HarnessExit.Refused, entry.EndsTheRun?.ExitCode);
        Assert.Equal(
            [
                ("charge-bound", LegVerdict.Stopped, StoppedUndriven),
                ("depth-type", LegVerdict.Passed, $"the mutation stops the build at {SiteObject}, and its paired control builds"),
                ("charge-floor", LegVerdict.Stopped, StoppedUndriven),
            ],
            entry.Arms.Select(arm => (arm.Arm, arm.Verdict, arm.Detail)));
        Assert.Equal([sweep.Worker(1)], sweep.Copies.Released);
    }

    /// <summary>
    /// A refusal from inside one worker's arm ends a sweep of two workers once both have put their sites back and been
    /// given up: the other worker's arm, in the middle of its run, is stopped and its site put back before the leg's
    /// line, naming the refusal, is the sweep's answer.
    /// </summary>
    [Fact]
    public async Task ARefusalFromInsideAnArm_EndsASweepOfTwoWorkers_OnceBothSitesArePutBack()
    {
        using var sweep = new Sweep();
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        sweep.Tests.Before = async (request, token) =>
        {
            if (request.Bound is not null)
            {
                running.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
        };
        sweep.Builder.Before = (request, token) => request.Leg == "native/arms/depth-type" ? running.Task.WaitAsync(token) : Task.CompletedTask;
        sweep.Builder.Throws = request => request.Leg == "native/arms/depth-type" ? new HarnessException(HarnessExit.ConfigInvalid, "a setting is wrong") : null;

        var entry = await sweep.RunAsync([ChargeBound, DepthType]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal((HarnessExit.ConfigInvalid, "a setting is wrong"), (entry.EndsTheRun?.ExitCode, entry.EndsTheRun?.Message));
        Assert.Equal(
            [
                (LegVerdict.Stopped, StoppedWhileDriven),
                (LegVerdict.Stopped, "a refusal of the run ended the sweep while it was driven, and each site was put back as it was: a setting is wrong"),
            ],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
        sweep.AssertEverySiteAsTheTreeHoldsIt();
        Assert.Equal([sweep.Worker(1), sweep.Worker(2)], sweep.Copies.Released.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A path whose destination could not be told, met inside an arm, ends the sweep as a refusal of the run, naming the
    /// place the walk could not see past - the harness could not run there, never the arm failing nor a defect - once its
    /// site is put back and its worker given up.
    /// </summary>
    [Fact]
    public async Task AnUntoldPathInsideAnArm_EndsTheSweepRefused_NamingThePlace_OnceItsSiteIsPutBack()
    {
        using var sweep = new Sweep { Workers = 1 };
        var untold = new UntoldPathException("/tree/.m/w1/locked/x", "/tree/.m/w1/locked", "is a directory this process may not look in");
        var refused = KnownCauses.Refusal(untold).Message;
        sweep.Builder.Throws = request => request.Leg == "native/arms/depth-type" ? untold : null;

        var entry = await sweep.RunAsync([DepthType]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal((HarnessExit.Refused, refused), (entry.EndsTheRun?.ExitCode, entry.EndsTheRun?.Message));
        Assert.Same(untold, entry.EndsTheRun?.InnerException);
        Assert.Equal(
            [(LegVerdict.Stopped, $"a refusal of the run ended the sweep while it was driven, and each site was put back as it was: {refused.TrimEnd('.')}")],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
        sweep.AssertEverySiteAsTheTreeHoldsIt();
        Assert.Equal([sweep.Worker(1)], sweep.Copies.Released);
    }

    /// <summary>
    /// A place the walk could not see past, met beside the stop at an arm's run's bound - its slot given back as it ended -
    /// ends the sweep as a refusal of the run, naming the place, once the arm's line is kept saying the stop and the place
    /// after it (ArmRunResult.EndsTheRun). Red where the run's refusal is dropped with the stop it was met beside.
    /// </summary>
    [Fact]
    public async Task APlaceMetBesideAnArmsStopAtItsBound_EndsTheSweepRefused_OnceTheArmsLineIsKept()
    {
        using var sweep = new Sweep { Workers = 1 };
        var untold = new UntoldPathException("/tree/.m/w1/locked/x", "/tree/.m/w1/locked", "is a directory this process may not look in");
        var refusal = KnownCauses.Refusal(untold);
        var bound = new RunBound(TimeSpan.FromSeconds(100), "10x the unmutated run");
        sweep.Tests.Answer = request => request.Leg == "native/arms/charge-bound" ? ArmRun.StoppedAt(bound, refusal.Message) : Tests.Judged(request);
        sweep.Tests.EndsTheRun = request => request.Leg == "native/arms/charge-bound" ? refusal : null;

        var entry = await sweep.RunAsync([ChargeBound]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Same(refusal, entry.EndsTheRun);
        Assert.Equal(
            [(LegVerdict.Unattributed, $"ran past 10x the unmutated run, 1m40s, and was stopped. Then, met beside it: {refusal.Message}")],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
        sweep.AssertEverySiteAsTheTreeHoldsIt();
    }

    /// <summary>
    /// A build its floor stopped beside a place the walk could not see past - an arm's, or a worker's of the unmutated tree -
    /// carries the place (BuildResult.EndsTheRun), and the sweep keeps the line of what it was built for, stopped, then ends
    /// refused naming the place, as an arm's bound's stop beside one does - never dropping it. Red where a sweep reads such a
    /// build by its verdict alone.
    /// </summary>
    /// <param name="leg">The build that met the place: an arm's, or a worker's.</param>
    [Theory]
    [InlineData("native/arms/depth-type")]
    [InlineData("native/workers/1")]
    public async Task ABuildItsFloorStoppedBesideAPlace_EndsTheSweepRefused_OnceItsLineIsKept(string leg)
    {
        using var sweep = new Sweep { Workers = 1 };
        var untold = new UntoldPathException("/tree/.m/w1/locked/x", "/tree/.m/w1/locked", "is a directory this process may not look in");
        var refusal = KnownCauses.Refusal(untold);
        var why = "stopped with 1 GiB free on '/data', under the 2 GiB admission.minFreeGiB keeps free for every leg there";
        sweep.Builder.Answer = request => request.Leg == leg ? ReachedVerdict.Of(LegVerdict.Stopped, $"{why}. Then, met beside it: {refusal.Message}") : null;
        sweep.Builder.EndsTheRun = request => request.Leg == leg ? refusal : null;

        var entry = await sweep.RunAsync([DepthType]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal((HarnessExit.Refused, untold.Place), (entry.EndsTheRun?.ExitCode, entry.EndsTheRun?.Untold?.Place));
        Assert.Single(entry.Arms);
        sweep.AssertEverySiteAsTheTreeHoldsIt();
    }

    /// <summary>
    /// An arm's end that began as a failure or as a not-admitted, kept beside a place the walk could not see past met on the
    /// way out of it - its build's, or its machine's answer's - is the arm's line, read by that end alone
    /// (Verdicts.ForFailure), the place said after its words; and the place then ends the sweep refused, naming it, once the
    /// line is kept (KnownCauses.RefusalAfterTheLine) - decided by the end the arm began as, as a leg's executor decides a
    /// leg's (KnownCauses.RefusalBegun), never by the type the two were raised together as, which beside a place is a
    /// refusal; a build not let start, beside a place too, is no observation of the arm, and its record holds what it held.
    /// Red where the sweep reads the whole as a refusal of the run and stops the arm, drops the place with the arm's line, or
    /// keeps a not-admitted beside a place as an observation.
    /// </summary>
    /// <param name="met">Where the arm's end was raised: its build, or its machine's answer to its ask.</param>
    /// <param name="began">The end it began as: a failure, or a build not let start.</param>
    [Theory]
    [InlineData("build", "failed")]
    [InlineData("build", "not-admitted")]
    [InlineData("admission", "failed")]
    public async Task AnArmsEndBesideAPlace_IsTheArmsLine_ThePlaceEndingTheSweepAfterIt(string met, string began)
    {
        const string Unrecorded = "what it wrote could not be recorded.";
        var untold = new UntoldPathException("/tree/.m/w1/locked/x", "/tree/.m/w1/locked", "is a directory this process may not look in");
        var refusal = KnownCauses.Refusal(untold);
        Exception end = began == "failed"
            ? new HarnessException(HarnessExit.CommandFailed, Unrecorded)
            : new ProcessSlotRefusedException("native/arms/depth-type", "build", "not admitted after 1 minute(s)");
        Exception raised = KnownCauses.BesideFailure(end, untold);
        var kept = new Kept();
        using var sweep = new Sweep
        {
            Workers = 1,
            Sink = kept,
            Admit = met == "admission" ? unit => unit.Unit == "depth-type" ? throw raised : (Admission?)null : _ => null,
        };
        sweep.Builder.Throws = request => met == "build" && request.Leg == "native/arms/depth-type" ? raised : null;

        var entry = await sweep.RunAsync([DepthType]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal((HarnessExit.Refused, refusal.Message, untold.Place), (entry.EndsTheRun?.ExitCode, entry.EndsTheRun?.Message, entry.EndsTheRun?.Untold?.Place));
        Assert.Equal(
            [(began == "failed" ? LegVerdict.Failed : LegVerdict.NotAdmitted, KnownCauses.Then(end.Message, refusal.Message))],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));

        // A build not let start is no observation of the arm, whatever was met beside it: its record holds what it held.
        (string, string)[] recorded = began == "failed" ? [("depth-type", "failed")] : [];

        Assert.Equal(recorded, kept.Judgements.Select(judged => (judged.Arm, judged.Verdict.Verdict)));
        sweep.AssertEverySiteAsTheTreeHoldsIt();
    }

    /// <summary>
    /// What ends a worker's making, a control's build and run, or the sweep from outside every worker's handling - its
    /// claim - where it began as a failure kept beside a place the walk could not see past, is that unit's line on the
    /// leg's, read by the failure alone (Verdicts.ForFailure), the place said after its words; and the place then ends the
    /// sweep refused, naming it, once the leg's line is kept (KnownCauses.RefusalAfterTheLine) - decided by the end it began
    /// as (KnownCauses.RefusalBegun), never by the type the two were raised together as. Red where the sweep reads the whole
    /// as a refusal of the run, the unit's line lost, or drops the place with the line.
    /// </summary>
    /// <param name="unit">What met it: a worker's making, a control's build and run, or the sweep's claim.</param>
    [Theory]
    [InlineData("worker")]
    [InlineData("control")]
    [InlineData("claim")]
    public async Task AUnitsFailureBesideAPlace_IsItsLineOnTheLegs_ThePlaceEndingTheSweepAfterIt(string unit)
    {
        const string Unrecorded = "what it wrote could not be recorded.";
        var untold = new UntoldPathException("/tree/.m/w1/locked/x", "/tree/.m/w1/locked", "is a directory this process may not look in");
        var refusal = KnownCauses.Refusal(untold);
        Exception raised = KnownCauses.BesideFailure(new HarnessException(HarnessExit.CommandFailed, Unrecorded), untold);
        using var sweep = new Sweep { Workers = 1 };
        sweep.Builder.Throws = request => unit == "worker" && request.Leg == "native/workers/1" ? raised : null;
        sweep.Tests.Before = (request, _) => unit == "control" && request.Bound is null ? throw raised : Task.CompletedTask;
        sweep.Copies.ClaimThrows = _ => unit == "claim" ? raised : null;
        var said = KnownCauses.Then(Unrecorded, refusal.Message).TrimEnd('.');

        var entry = await sweep.RunAsync([ChargeBound]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal((HarnessExit.Refused, refusal.Message, untold.Place), (entry.EndsTheRun?.ExitCode, entry.EndsTheRun?.Message, entry.EndsTheRun?.Untold?.Place));
        Assert.Equal(
            (
                LegVerdict.Failed,
                unit switch
                {
                    "worker" => $"worker 1: {said}; 1 arm(s): 1 stopped",
                    "control" => $"the unmutated fixture_tests could not be built and run: {said}; 1 arm(s): 1 stopped",
                    _ => $"{said}; 1 arm(s): 1 stopped",
                }),
            (entry.Verdict, entry.Detail));
    }

    /// <summary>
    /// A path whose destination could not be told, met as a worker is made, is no failure of that worker's to retire it
    /// for: it ends the sweep as a refusal of the run, naming the place the walk could not see past - no worker's line, nor
    /// the sweep's own failure, said for it.
    /// </summary>
    [Fact]
    public async Task AnUntoldPathAsAWorkerIsMade_EndsTheSweepRefused_NeverRetiresTheWorkerAlone()
    {
        using var sweep = new Sweep { Workers = 1 };
        var untold = new UntoldPathException("/tree/.m/w1/locked/x", "/tree/.m/w1/locked", "is a directory this process may not look in");
        sweep.Builder.Throws = request => request.Leg == "native/workers/1" ? untold : null;

        var entry = await sweep.RunAsync([DepthType]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal((HarnessExit.Refused, KnownCauses.Refusal(untold).Message), (entry.EndsTheRun?.ExitCode, entry.EndsTheRun?.Message));
        Assert.Same(untold, entry.EndsTheRun?.InnerException);

        // No worker's line, nor a failure of the sweep's own: the place alone ends it, read by the end it began as.
        Assert.Equal((LegVerdict.Stopped, "1 arm(s): 1 stopped"), (entry.Verdict, entry.Detail));
    }

    /// <summary>
    /// A sweep stopped part way puts back each site it had mutated, gives its workers up, and still says the leg: each arm
    /// judged by then with its verdict, the arm it was driving stopped with its record, and each arm no worker reached
    /// stopped too.
    /// </summary>
    [Fact]
    public async Task ASweepStoppedPartWay_PutsEverySiteBack_AndSaysWhatItJudgedAndWhatItStopped()
    {
        using var sweep = new Sweep { Workers = 1 };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        sweep.Tests.Before = async (request, token) =>
        {
            if (request.Bound is not null)
            {
                await stop.CancelAsync();
                token.ThrowIfCancellationRequested();
            }
        };

        var entry = await sweep.RunAsync([DepthType, ChargeBound, ChargeFloor], cancellationToken: stop.Token);

        Assert.Equal((LegVerdict.Stopped, "3 arm(s): 2 stopped, 1 passed"), (entry.Verdict, entry.Detail));
        Assert.Equal(
            [
                ("charge-bound", LegVerdict.Stopped, StoppedWhileDriven),
                ("depth-type", LegVerdict.Passed, $"the mutation stops the build at {SiteObject}, and its paired control builds"),
                ("charge-floor", LegVerdict.Stopped, StoppedUndriven),
            ],
            entry.Arms.Select(arm => (arm.Arm, arm.Verdict, arm.Detail)));
        Assert.Equal([1, 1, null], entry.Arms.Select(arm => arm.Worker));
        Assert.True(File.Exists(Path.Combine(sweep.Records("charge-bound"), MutationRecords.ArmRecordFileName)));
        sweep.AssertEverySiteAsTheTreeHoldsIt();
        Assert.Equal([sweep.Worker(1)], sweep.Copies.Released);
    }

    /// <summary>
    /// A sweep of two workers stopped while each drives an arm puts both sites back and gives both workers up before it
    /// says the leg: each arm it was driving stopped, and so the arm neither reached.
    /// </summary>
    [Fact]
    public async Task ASweepOfTwoWorkersStoppedPartWay_PutsBothSitesBack_AndGivesBothWorkersUp()
    {
        using var sweep = new Sweep();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var building = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        sweep.Tests.Before = async (request, token) =>
        {
            if (request.Bound is not null)
            {
                running.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
        };
        sweep.Builder.Before = async (request, token) =>
        {
            if (request.Leg == "native/arms/depth-type")
            {
                building.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
        };

        var swept = sweep.RunAsync([ChargeBound, DepthType, ChargeFloor], cancellationToken: stop.Token);

        await Task.WhenAll(running.Task, building.Task).WaitAsync(Patience, TestContext.Current.CancellationToken);

        // Each worker holds a mutated site as the sweep is stopped.
        Assert.Single(new[] { 1, 2 }, number => File.ReadAllText(Path.Combine(sweep.Worker(number), "src", "fixture.cpp")).Contains("c < b", StringComparison.Ordinal));
        Assert.Single(new[] { 1, 2 }, number => File.ReadAllText(Path.Combine(sweep.Worker(number), "src", "budget.hpp")).Contains("three", StringComparison.Ordinal));

        await stop.CancelAsync();

        var entry = await swept.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Stopped, "3 arm(s): 3 stopped"), (entry.Verdict, entry.Detail));
        Assert.Equal([StoppedWhileDriven, StoppedWhileDriven, StoppedUndriven], entry.Arms.Select(arm => arm.Detail));
        sweep.AssertEverySiteAsTheTreeHoldsIt();
        Assert.Equal([sweep.Worker(1), sweep.Worker(2)], sweep.Copies.Released.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// An arm a worker had taken and not yet driven when the sweep was stopped - still waiting for its machine to take
    /// it - is stopped with the arms no worker reached: nothing of it was built or written.
    /// </summary>
    [Fact]
    public async Task AnArmStoppedWhileItWaitedForItsMachine_IsStoppedWithTheArmsNoWorkerDrove()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var sweep = new Sweep
        {
            Workers = 1,
            AdmitAsync = async (unit, token) =>
            {
                if (unit.Unit == "charge-bound")
                {
                    await stop.CancelAsync();
                    token.ThrowIfCancellationRequested();
                }

                return null;
            },
        };

        var entry = await sweep.RunAsync([ChargeBound, ChargeFloor], cancellationToken: stop.Token);

        Assert.Equal((LegVerdict.Stopped, "2 arm(s): 2 stopped"), (entry.Verdict, entry.Detail));
        Assert.All(entry.Arms, arm => Assert.Equal((LegVerdict.Stopped, StoppedUndriven, null), (arm.Verdict, arm.Detail, arm.Worker)));
        Assert.DoesNotContain(sweep.Builder.Builds, build => build.Leg.Contains("/arms/", StringComparison.Ordinal));
        Assert.Equal([sweep.Worker(1)], sweep.Copies.Released);
    }

    /// <summary>
    /// A site that cannot be put back as a sweep is stopped still poisons its arm, naming it: stopping a sweep never
    /// hides a copy it left mutated.
    /// </summary>
    [Fact]
    public async Task ASiteThatCannotBePutBack_AsASweepIsStopped_StillPoisonsItsArm()
    {
        using var sweep = new Sweep { Workers = 1 };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        sweep.Sites = site => new FailingRestore(site, "fixture.cpp", TreeFiles["src/fixture.cpp"]);
        sweep.Tests.Before = async (request, token) =>
        {
            if (request.Bound is not null)
            {
                await stop.CancelAsync();
                token.ThrowIfCancellationRequested();
            }
        };

        var entry = await sweep.RunAsync([ChargeBound], cancellationToken: stop.Token);

        Assert.Equal(
            (LegVerdict.Poisoned, "a site could not be put back as it was, so its worker drives no other arm: writing 'src/fixture.cpp' back failed: the disk went away; 'src/fixture.cpp' does not hold what the tree held when the sweep read it"),
            (entry.Arms[0].Verdict, entry.Arms[0].Detail));
        Assert.Equal(LegVerdict.Poisoned, entry.Verdict);
    }

    /// <summary>
    /// A failure inside an arm that refuses nothing of the run is that arm's verdict - a tool its build cannot find, a
    /// program that will not start - and its worker, the site put back, drives the next arm.
    /// </summary>
    [Fact]
    public async Task AFailureInsideAnArmThatRefusesNothing_IsItsVerdict_AndItsWorkerDrivesTheNext()
    {
        using var sweep = new Sweep { Workers = 1 };
        sweep.Builder.Throws = request => request.Leg == "native/arms/depth-type" ? new HarnessException(HarnessExit.ToolMissing, "ninja was not found") : null;
        sweep.Tests.Before = (request, _) => request.Leg == "native/arms/charge-bound"
            ? throw new ProgramStartException("fixture_tests", "'fixture_tests' could not be started: it is built for another processor")
            : Task.CompletedTask;

        var entry = await sweep.RunAsync([DepthType, ChargeBound, ChargeFloor]);

        Assert.Equal(
            [
                ("charge-bound", LegVerdict.Failed, "'fixture_tests' could not be started: it is built for another processor"),
                ("depth-type", LegVerdict.SkippedToolMissing, "ninja was not found"),
                ("charge-floor", LegVerdict.Passed, "ran 3 case(s), 1 red as declared, and said its diagnostic"),
            ],
            entry.Arms.Select(arm => (arm.Arm, arm.Verdict, arm.Detail)));
        Assert.All(entry.Arms, arm => Assert.Equal(1, arm.Worker));
        sweep.AssertEverySiteAsTheTreeHoldsIt();
    }

    /// <summary>
    /// An arm whose run wrote a report that could not be read from its file - held by another process each time it
    /// was tried - is unmeasured, saying why: nothing says which cases its run reddened, which is no finding about the
    /// binary. Its site is put back, and its worker, whose copy nothing touched, drives the next arm.
    /// </summary>
    [Fact]
    public async Task AnArmWhoseReportCouldNotBeRead_IsUnmeasured_AndItsWorkerDrivesTheNext()
    {
        using var sweep = new Sweep { Workers = 1 };
        sweep.Tests.Answer = request => request.Leg == "native/arms/charge-bound"
            ? ArmRun.Exited(1, RunReport.NotRead("'report.xml' is held by another process"))
            : Tests.Judged(request);

        var entry = await sweep.RunAsync([ChargeBound, ChargeFloor]);

        Assert.Equal(
            [
                (
                    "charge-bound",
                    LegVerdict.Unmeasured,
                    "its report was written and could not be read, after it exited 1, so nothing says which cases failed: 'report.xml' is held by another process"),
                ("charge-floor", LegVerdict.Passed, "ran 3 case(s), 1 red as declared, and said its diagnostic"),
            ],
            entry.Arms.Select(arm => (arm.Arm, arm.Verdict, arm.Detail)));
        Assert.All(entry.Arms, arm => Assert.Equal(1, arm.Worker));
        Assert.Equal((null, null), (entry.Arms[0].Cases, entry.Arms[0].Reds));
        Assert.Equal(LegVerdict.Unmeasured, entry.Verdict);
        sweep.AssertEverySiteAsTheTreeHoldsIt();
    }

    /// <summary>
    /// An arm whose build or run needed what a phase printed, and could not read it back from its log, is unmeasured,
    /// saying which log and why - never poisoned, which is a defect of this tool's and retires a worker: its site is put
    /// back, and its worker drives the next arm.
    /// </summary>
    [Theory]
    [InlineData("build")]
    [InlineData("run")]
    public async Task AnArmWhoseOutputCouldNotBeReadBack_IsUnmeasured_AndItsWorkerDrivesTheNext(string phase)
    {
        using var sweep = new Sweep { Workers = 1 };
        MutationArm unread;

        if (phase == "build")
        {
            // Its mutation stops the build, and which step failed is read from what the build printed.
            unread = DepthType;
            sweep.Builder.Output = request => request.Leg == "native/arms/depth-type" ? new PhaseOutputTests.Unread() : null;
        }
        else
        {
            unread = ChargeBound;
            sweep.Tests.Before = (request, _) => request.Leg == "native/arms/charge-bound"
                ? throw new PhaseOutputUnreadException("build.log", "it was written again since")
                : Task.CompletedTask;
        }

        var entry = await sweep.RunAsync([unread, ChargeFloor]);

        Assert.Equal(
            [
                (unread.Id, LegVerdict.Unmeasured, PhaseOutputTests.Unread.Said),
                ("charge-floor", LegVerdict.Passed, "ran 3 case(s), 1 red as declared, and said its diagnostic"),
            ],
            entry.Arms.Select(arm => (arm.Arm, arm.Verdict, arm.Detail)));
        Assert.All(entry.Arms, arm => Assert.Equal(1, arm.Worker));
        sweep.AssertEverySiteAsTheTreeHoldsIt();
    }

    /// <summary>
    /// A failure nobody named around an arm - in its machine's answer, outside its own build and run - poisons that arm
    /// alone and retires its worker, whose copy nothing then vouches for; the other worker drives the rest, and every
    /// arm judged keeps its verdict.
    /// </summary>
    [Fact]
    public async Task AFailureNobodyNamedAroundAnArm_PoisonsIt_AndTheOtherWorkerDrivesTheRest()
    {
        using var sweep = new Sweep
        {
            Admit = unit => unit.Unit == "depth-type" ? throw new InvalidOperationException("the record of the machine's slots vanished") : (Admission?)null,
        };

        var entry = await sweep.RunAsync([ChargeBound, DepthType, ChargeFloor]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Poisoned, "3 arm(s): 1 poisoned, 2 passed"), (entry.Verdict, entry.Detail));
        Assert.Equal(
            "the sweep could not drive this arm, InvalidOperationException: the record of the machine's slots vanished",
            entry.Arms.Single(arm => arm.Arm == "depth-type").Detail);
        Assert.True(File.Exists(Path.Combine(sweep.Records("depth-type"), MutationRecords.ArmRecordFileName)));
        Assert.Equal([sweep.Worker(1), sweep.Worker(2)], sweep.Copies.Released.Order(StringComparer.Ordinal));

        using var alone = new Sweep
        {
            Workers = 1,
            Admit = unit => unit.Unit == "depth-type" ? throw new InvalidOperationException("the record of the machine's slots vanished") : (Admission?)null,
        };

        var retired = await alone.RunAsync([DepthType, ChargeFloor]);

        Assert.Equal(
            (LegVerdict.Stopped, "no worker was left to drive it: worker 1 was retired, arm 'depth-type' ended in a defect: the sweep could not drive this arm, InvalidOperationException: the record of the machine's slots vanished"),
            (retired.Arms[1].Verdict, retired.Arms[1].Detail));
    }

    /// <summary>
    /// A cancellation nobody asked of the sweep - a wait inside a build giving up - is the system's abort of a call, a
    /// failure of a file as a full disk is (KnownCauses.FileFailure), never a stop: the arm is file-failed in its own words,
    /// the verdict what it means (16) gives, never poisoned, nor failed as the wrapped command's failing is.
    /// </summary>
    [Fact]
    public async Task ACancellationNobodyAskedOfTheSweep_IsAFailure_NeverAStop()
    {
        using var sweep = new Sweep { Workers = 1 };
        sweep.Builder.Throws = request => request.Leg == "native/arms/depth-type" ? new OperationCanceledException("a wait inside the build gave up") : null;

        var entry = await sweep.RunAsync([DepthType]);

        Assert.Equal(
            (LegVerdict.FileFailed, "a wait inside the build gave up"),
            (entry.Arms[0].Verdict, entry.Arms[0].Detail));
        sweep.AssertEverySiteAsTheTreeHoldsIt();
    }

    /// <summary>
    /// A defect an arm's work ended in, kept beside a failure met on the way out of it, poisons the arm as a leg's line says
    /// it: the defect by its own type and words, what was met said after them in its own words (KnownCauses.Words) - a full
    /// disk no defect's "Unexpected" - never the type the two were raised together as (MutationLegRunner's failure reading,
    /// Verdicts.Unnamed).
    /// </summary>
    [Fact]
    public async Task AnArmsDefectKeptBesideAFailureMet_IsPoisonedByItsOwnType_WhatWasMetAfterIt()
    {
        using var sweep = new Sweep { Workers = 1 };
        sweep.Builder.Throws = request => request.Leg == "native/arms/depth-type"
            ? KnownCauses.BesideFailure(new InvalidOperationException("the report vanished"), new IOException("the temporary could not be removed"))
            : null;

        var entry = await sweep.RunAsync([DepthType]);

        Assert.Equal(
            (LegVerdict.Poisoned, "the sweep could not judge this arm, InvalidOperationException: the report vanished. Then, met beside it: the temporary could not be removed"),
            (entry.Arms[0].Verdict, entry.Arms[0].Detail));
        sweep.AssertEverySiteAsTheTreeHoldsIt();
    }

    /// <summary>
    /// A failure raised as the sweep is stopped is still its arm's own: only a cancellation the stop caused is the arm
    /// being stopped.
    /// </summary>
    [Fact]
    public async Task AFailureAsTheSweepIsStopped_IsStillItsArmsOwn()
    {
        using var sweep = new Sweep { Workers = 1 };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        sweep.Tests.Before = async (request, _) =>
        {
            if (request.Bound is not null)
            {
                await stop.CancelAsync();
                throw new IOException("The pipe is being closed.");
            }
        };

        var entry = await sweep.RunAsync([ChargeBound], cancellationToken: stop.Token);

        Assert.Equal(
            (LegVerdict.FileFailed, "The pipe is being closed."),
            (entry.Arms[0].Verdict, entry.Arms[0].Detail));
        sweep.AssertEverySiteAsTheTreeHoldsIt();
    }

    /// <summary>
    /// A failure outside every worker's own handling of its copy and its arms - in claiming a worker - ends the sweep
    /// and is the leg's own, as a leg whose work ends so is judged: poisoned where nobody named it, and the verdict a
    /// refusal names where one did. Every arm still has its line. A refusal of the run raised there ends the run.
    /// </summary>
    [Fact]
    public async Task AFailureOutsideEveryWorkersOwnHandling_IsTheLegsOwn_AndEveryArmHasItsLine()
    {
        using var defect = new Sweep { Workers = 1 };
        defect.Copies.ClaimThrows = _ => new InvalidOperationException("the claim's lock was abandoned.");

        var poisoned = await defect.RunAsync([ChargeBound, DepthType]);

        Assert.Equal(
            (LegVerdict.Poisoned, "the sweep ended in a failure nobody named, InvalidOperationException: the claim's lock was abandoned; 2 arm(s): 2 stopped", null),
            (poisoned.Verdict, poisoned.Detail, poisoned.EndsTheRun));
        Assert.All(poisoned.Arms, arm => Assert.Equal((LegVerdict.Stopped, StoppedUndriven), (arm.Verdict, arm.Detail)));

        using var named = new Sweep { Workers = 1 };
        named.Copies.ClaimThrows = _ => new HarnessException(HarnessExit.CommandFailed, "the claim could not be recorded");

        var failed = await named.RunAsync([ChargeBound, DepthType]);

        Assert.Equal(
            (LegVerdict.Failed, "the claim could not be recorded; 2 arm(s): 2 stopped", null),
            (failed.Verdict, failed.Detail, failed.EndsTheRun));

        using var refusing = new Sweep { Workers = 1 };
        refusing.Copies.ClaimThrows = _ => new HarnessException(HarnessExit.Refused, "the claim file cannot be written");

        var refused = await refusing.RunAsync([ChargeBound, DepthType]);

        Assert.Equal(
            (LegVerdict.Stopped, "2 arm(s): 2 stopped", HarnessExit.Refused),
            (refused.Verdict, refused.Detail, refused.EndsTheRun?.ExitCode));
    }

    /// <summary>
    /// A sweep stopped while a worker is being made stops its arms, and blames no worker: a worker stopped is not one
    /// that could not be made.
    /// </summary>
    [Fact]
    public async Task ASweepStoppedWhileAWorkerIsMade_StopsItsArms_AndBlamesNoWorker()
    {
        using var sweep = new Sweep { Workers = 1 };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        sweep.Builder.Before = async (request, token) =>
        {
            if (request.Leg == "native/workers/1")
            {
                await stop.CancelAsync();
                token.ThrowIfCancellationRequested();
            }
        };

        var entry = await sweep.RunAsync([ChargeBound, DepthType], cancellationToken: stop.Token);

        Assert.Equal((LegVerdict.Stopped, "2 arm(s): 2 stopped"), (entry.Verdict, entry.Detail));
        Assert.All(entry.Arms, arm => Assert.Equal((LegVerdict.Stopped, StoppedUndriven), (arm.Verdict, arm.Detail)));
        Assert.Equal([sweep.Worker(1)], sweep.Copies.Released);
    }

    /// <summary>
    /// A sweep stopped while a binary is controlled stops that binary's arms as arms no worker drove, and blames no
    /// control: a control stopped is not one that did not pass.
    /// </summary>
    [Fact]
    public async Task ASweepStoppedWhileABinaryIsControlled_StopsItsArms_AndBlamesNoControl()
    {
        using var sweep = new Sweep { Workers = 1 };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        sweep.Tests.Before = async (request, token) =>
        {
            if (request.Bound is null)
            {
                await stop.CancelAsync();
                token.ThrowIfCancellationRequested();
            }
        };

        var entry = await sweep.RunAsync([ChargeBound, ChargeFloor], cancellationToken: stop.Token);

        Assert.Equal((LegVerdict.Stopped, "2 arm(s): 2 stopped"), (entry.Verdict, entry.Detail));
        Assert.All(entry.Arms, arm => Assert.Equal((LegVerdict.Stopped, StoppedUndriven), (arm.Verdict, arm.Detail)));
    }

    /// <summary>
    /// A refusal of the run raised while a binary is controlled ends the sweep, as one raised inside an arm does: the
    /// arms judged before it are kept, and the arm that needed the control is stopped undriven.
    /// </summary>
    [Fact]
    public async Task ARefusalAsABinaryIsControlled_EndsTheSweep_AndTheLegsLineIsKept()
    {
        using var sweep = new Sweep { Workers = 1 };
        sweep.Builder.Throws = request => request.Leg.EndsWith("/controls/fixture_tests", StringComparison.Ordinal)
            ? new HarnessException(HarnessExit.ConfigInvalid, "a setting is wrong")
            : null;

        var entry = await sweep.RunAsync([DepthType, ChargeBound]);

        Assert.Equal(HarnessExit.ConfigInvalid, entry.EndsTheRun?.ExitCode);
        Assert.Equal(
            [
                (LegVerdict.Stopped, StoppedUndriven),
                (LegVerdict.Passed, $"the mutation stops the build at {SiteObject}, and its paired control builds"),
            ],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
    }

    /// <summary>
    /// A site that cannot be put back as a refusal ends the sweep still poisons its arm, and the refusal still ends the
    /// run: neither hides the other.
    /// </summary>
    [Fact]
    public async Task ASiteThatCannotBePutBack_AsARefusalEndsTheSweep_StillPoisonsItsArm_AndTheRefusalStillEndsTheRun()
    {
        using var sweep = new Sweep { Workers = 1 };
        sweep.Sites = site => new FailingRestore(site, "budget.hpp", TreeFiles["src/budget.hpp"]);
        sweep.Builder.Throws = request => request.Leg == "native/arms/depth-type" ? new HarnessException(HarnessExit.ConfigInvalid, "a setting is wrong") : null;

        var entry = await sweep.RunAsync([DepthType]);

        Assert.Equal(HarnessExit.ConfigInvalid, entry.EndsTheRun?.ExitCode);
        Assert.Equal(
            (LegVerdict.Poisoned, "a site could not be put back as it was, so its worker drives no other arm: writing 'src/budget.hpp' back failed: the disk went away; 'src/budget.hpp' does not hold what the tree held when the sweep read it"),
            (entry.Arms[0].Verdict, entry.Arms[0].Detail));
    }

    /// <summary>
    /// A worker its machine does not admit ends that worker alone: its unit claims room, which no arm does, so the
    /// worker beside it still asks for each arm, and drives it.
    /// </summary>
    [Fact]
    public async Task AWorkerItsMachineDoesNotAdmit_EndsThatWorkerAlone_AndTheOtherDrivesEveryArm()
    {
        using var sweep = new Sweep
        {
            Admit = unit => unit.Unit == "worker-2" ? Admission.Refused(new AdmissionFact(false, 3600), "not admitted after 1h0m: its build would not fit") : null,
        };

        var entry = await sweep.RunAsync([ChargeBound, DepthType]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(
            (LegVerdict.Passed, "2 arm(s): 2 passed; worker 2: not admitted after 1h0m: its build would not fit, so it drove no arm"),
            (entry.Verdict, entry.Detail));
        Assert.All(entry.Arms, arm => Assert.Equal((LegVerdict.Passed, 1), (arm.Verdict, arm.Worker)));
    }

    /// <summary>
    /// A worker whose making ends in a failure - the disk full as its copy is written, or as its build records what it
    /// built, file-failed in the disk's words - is retired alone, saying what failed: the other worker drives every arm, and the leg says
    /// it ran with fewer. Where no worker could be made, their failures are the leg's own, and each arm is stopped. A tree
    /// edited between the sweep's reading and a worker's copy is that worker's alone too, said as the sync says it.
    /// </summary>
    [Fact]
    public async Task AWorkerThatCannotBeMade_IsRetired_AndTheOthersSweep()
    {
        using var one = new Sweep();
        one.Builder.Throws = request => request.Leg == "native/workers/2" ? new IOException("There is not enough space on the disk.") : null;

        var fewer = await one.RunAsync([ChargeBound, DepthType]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(
            (LegVerdict.Passed, "2 arm(s): 2 passed; worker 2: There is not enough space on the disk, so it drove no arm"),
            (fewer.Verdict, fewer.Detail));
        Assert.All(fewer.Arms, arm => Assert.Equal((LegVerdict.Passed, 1), (arm.Verdict, arm.Worker)));
        Assert.Equal([one.Worker(1), one.Worker(2)], one.Copies.Released.Order(StringComparer.Ordinal));

        // A worker whose build's records could not be read whole judges nothing: it is no worker, and says why.
        const string Unread = "ninja's manifest in 'build' could not be read whole, so what the build there builds is not known: 'build.ninja' could not be read: it is held.";

        using var unread = new Sweep();
        unread.Builder.GraphThrows = request => request.Leg == "native/workers/2" ? new HarnessException(HarnessExit.CommandFailed, Unread) : null;

        var read = await unread.RunAsync([ChargeBound, DepthType]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, $"2 arm(s): 2 passed; worker 2: {Unread.TrimEnd('.')}, so it drove no arm"), (read.Verdict, read.Detail));
        Assert.All(read.Arms, arm => Assert.Equal((LegVerdict.Passed, 1), (arm.Verdict, arm.Worker)));

        using var none = new Sweep();
        none.Copies.SyncFails = worker => worker == none.Worker(1) ? new UnauthorizedAccessException("Access to the path is denied.") : null;
        none.Builder.Throws = request => request.Leg == "native/workers/2" ? new IOException("There is not enough space on the disk.") : null;

        var neither = await none.RunAsync([ChargeBound, DepthType]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(
            (LegVerdict.FileFailed, "worker 1: Access to the path is denied; worker 2: There is not enough space on the disk; 2 arm(s): 2 stopped"),
            (neither.Verdict, neither.Detail));

        const string Moved = "local: 'src/fixture.cpp' changed after the tree was read for this command, so that copy cannot be made the tree that was read. Let the tree settle, then run again.";

        using var edited = new Sweep();
        edited.Copies.SyncFails = worker => worker == edited.Worker(2) ? new HarnessException(LegExit.InputsMoved, Moved) : null;

        var moved = await edited.RunAsync([ChargeBound, DepthType]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, $"2 arm(s): 2 passed; worker 2: {Moved.TrimEnd('.')}, so it drove no arm"), (moved.Verdict, moved.Detail));
        Assert.All(moved.Arms, arm => Assert.Equal((LegVerdict.Passed, 1), (arm.Verdict, arm.Worker)));

        using var alone = new Sweep { Workers = 1 };
        alone.Copies.SyncFails = _ => new HarnessException(LegExit.InputsMoved, Moved);

        var unmade = await alone.RunAsync([ChargeBound]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal((Verdicts.ForRefusal(LegExit.InputsMoved), $"worker 1: {Moved.TrimEnd('.')}; 1 arm(s): 1 stopped"), (unmade.Verdict, unmade.Detail));
    }

    /// <summary>
    /// A site that cannot be read back once it was put back - the disk gone, the file held - cannot be said to hold what
    /// the tree held: its arm is poisoned, naming the site and why, and its worker retired, while the other worker
    /// drives every other arm to its verdict.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASiteThatCannotBeReadBack_PoisonsItsArm_AndTheOtherWorkersGoOn(bool denied)
    {
        using var sweep = new Sweep();
        sweep.Sites = site => new UnreadableOncePutBack(site, "budget.hpp", TreeFiles["src/budget.hpp"], denied);

        var entry = await sweep.RunAsync([ChargeBound, DepthType, ChargeFloor]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Poisoned, "3 arm(s): 1 poisoned, 2 passed"), (entry.Verdict, entry.Detail));
        Assert.Equal(
            "a site could not be put back as it was, so its worker drives no other arm: 'src/budget.hpp' could not be read back: the disk went away",
            entry.Arms.Single(arm => arm.Arm == "depth-type").Detail);
        Assert.All(entry.Arms.Where(arm => arm.Arm != "depth-type"), arm => Assert.Equal(LegVerdict.Passed, arm.Verdict));
        Assert.Equal([sweep.Worker(1), sweep.Worker(2)], sweep.Copies.Released.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A site or a text an arm's pre-flight cannot read - held by another process, this user not let read it - is a file
    /// failure the harness met: that arm alone is file-failed (16), saying why, never poisoned as a defect; nothing of it was
    /// built or written, so its worker is not retired, and drives the next arm - as architecture says. Red where the failure
    /// is made poisoned by hand, or architecture says otherwise.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileAPreflightCannotRead_IsItsArmFileFailed_AndItsWorkerDrivesTheNext(bool denied)
    {
        using var sweep = new Sweep { Workers = 1 };
        RecordingWrites writes = null!;
        sweep.Sites = site => writes = new RecordingWrites(new Unreadable(site, denied, "budget.hpp", "floor.after"));

        var entry = await sweep.RunAsync([DepthType, ChargeFloor, ChargeBound]);

        Assert.Equal(
            [
                ("charge-bound", LegVerdict.Passed, "ran 3 case(s), 1 red as declared, and said its diagnostic"),
                ("depth-type", LegVerdict.FileFailed, "a file its pre-flight reads could not be read, so nothing of the arm was built or written: 'budget.hpp' is held by another process"),
                ("charge-floor", LegVerdict.FileFailed, "a file its pre-flight reads could not be read, so nothing of the arm was built or written: 'floor.after' is held by another process"),
            ],
            entry.Arms.Select(arm => (arm.Arm, arm.Verdict, arm.Detail)));
        Assert.All(entry.Arms, arm => Assert.Equal(1, arm.Worker));
        Assert.Equal(["native/arms/charge-bound"], sweep.Builder.Builds.Select(build => build.Leg).Where(leg => leg.Contains("/arms/", StringComparison.Ordinal)));

        // Written twice, both for the arm that was driven: mutated, and put back.
        Assert.Equal(2, writes.Written.Count);
        Assert.Contains(
            Prose.Words(
                "A file its pre-flight could not read, before anything was written, is such a failure of a file too (`file-failed`, "
                + "never made `poisoned` by hand), so its worker, as it was, drives the next arm."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A site of an arm reached through a link in its worker's copy, met by its pre-flight's read, is the leg's own work, as
    /// a link in any leg's place is (the worker's sites said through <c>KnownCauses.InALegsPlace</c>): that arm alone failed
    /// (20), in the link's words, never file-failed (16) nor poisoned; nothing of it was written, so its worker is not
    /// retired, and drives the next arm. Red where a read of the worker's copy is said in the code of a file failure the
    /// harness met.
    /// </summary>
    [Fact]
    public async Task ASiteReachedThroughALinkInItsWorker_IsItsArmFailed_AndItsWorkerDrivesTheNext()
    {
        using var sweep = new Sweep { Workers = 1 };
        var linked = new LinkedSite(sweep.Harness.FileSystem, "budget.hpp", written: false);
        sweep.SiteFiles = linked;

        var entry = await sweep.RunAsync([DepthType, ChargeBound]);
        var link = linked.Met!.Message;

        Assert.Equal(
            [
                ("charge-bound", LegVerdict.Passed, "ran 3 case(s), 1 red as declared, and said its diagnostic"),
                ("depth-type", LegVerdict.Failed, $"a file its pre-flight reads could not be read, so nothing of the arm was built or written: {link}"),
            ],
            entry.Arms.Select(arm => (arm.Arm, arm.Verdict, arm.Detail)).OrderBy(arm => arm.Arm, StringComparer.Ordinal));
        Assert.All(entry.Arms, arm => Assert.Equal(1, arm.Worker));
        sweep.AssertEverySiteAsTheTreeHoldsIt();
        Assert.Contains(
            "every read and write of an arm's sites and texts there is said by the one owner of a failure in a leg's place "
                + "(`WorkerSite`, through `KnownCauses.InALegsPlace`), so a link met on its way - the worker's own builds put it there - "
                + "fails the arm (`failed`, `20`) at its pre-flight's read, any other failure there is `file-failed` "
                + "(`16`), and its worker drives the next arm",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A link the worker's own builds put on the way to a site, met by the write of its mutation, stays there: putting the
    /// site back meets it again, and so does reading it back, so the site is not put back as it was, and the arm is
    /// poisoned - the link's words in its line, for the writing back and the reading back both - its worker retired, since
    /// nothing vouches for its copy; never failed (20) with its worker driving the next. Red where a site whose writing back
    /// failed is not weighed as a site not put back, or a problem of the two is left unsaid.
    /// </summary>
    [Fact]
    public async Task ASiteWrittenThroughALinkThatStays_PoisonsItsArm_AndRetiresItsWorker()
    {
        using var sweep = new Sweep { Workers = 1 };
        var linked = new LinkedSite(sweep.Harness.FileSystem, "budget.hpp", written: true, stays: true);
        sweep.SiteFiles = linked;

        var entry = await sweep.RunAsync([DepthType]);

        Assert.Equal(
            (LegVerdict.Poisoned, "a site could not be put back as it was, so its worker drives no other arm: "
                + $"writing 'src/budget.hpp' back failed: {linked.MetWriting!.Message.TrimEnd('.')}; "
                + $"'src/budget.hpp' could not be read back: {linked.MetReading!.Message.TrimEnd('.')}"),
            (entry.Arms.Single().Verdict, entry.Arms.Single().Detail));
        sweep.AssertEverySiteAsTheTreeHoldsIt();
        Assert.Contains(
            "a link met writing a site stays on its way, so putting the site back meets it again, and the arm is `poisoned`, its "
                + "worker retired, the link's words in its line.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A site put back that cannot then be read back - a link met on its way, said by the worker's sites as the leg failing
    /// - is a site not put back as it was, which poisons its arm and retires its worker whatever met it: nothing vouches
    /// for the copy, so the read is said among what is wrong, never raised past the putting back. Red where the read back
    /// takes only a failure of a file's own type, letting what the worker's sites raise escape.
    /// </summary>
    [Fact]
    public async Task ASiteReadBackThroughALink_PoisonsItsArm_AsAnySiteNotPutBackDoes()
    {
        using var sweep = new Sweep { Workers = 1 };
        var linked = new LinkedSite(sweep.Harness.FileSystem, "budget.hpp", written: false, at: 2);
        sweep.SiteFiles = linked;

        var entry = await sweep.RunAsync([DepthType]);

        Assert.Equal(
            (LegVerdict.Poisoned, $"a site could not be put back as it was, so its worker drives no other arm: 'src/budget.hpp' could not be read back: {linked.Met!.Message}"),
            (entry.Arms.Single().Verdict, entry.Arms.Single().Detail));
        sweep.AssertEverySiteAsTheTreeHoldsIt();
    }

    /// <summary>
    /// A control that ends in a failure - a directory the disk would not make, file-failed in its own words - is the leg's own,
    /// as a leg's work ending so is: only its binary's arms are stopped, saying why, and every other arm is still driven.
    /// </summary>
    [Fact]
    public async Task AControlEndingInAFailureNobodyNamed_IsTheLegsOwn_AndStopsOnlyItsBinarysArms()
    {
        using var sweep = new Sweep { Workers = 1 };
        sweep.Tests.Before = (request, _) => request.Bound is null ? throw new IOException("The report's directory could not be made.") : Task.CompletedTask;

        var entry = await sweep.RunAsync([ChargeBound, DepthType, ChargeFloor]);

        Assert.Equal(
            (LegVerdict.FileFailed, "the unmutated fixture_tests could not be built and run: The report's directory could not be made; 3 arm(s): 2 stopped, 1 passed"),
            (entry.Verdict, entry.Detail));
        Assert.Equal(
            [
                (LegVerdict.Stopped, "the unmutated fixture_tests could not be built and run, so nothing could tell what a mutation of it changed"),
                (LegVerdict.Passed, $"the mutation stops the build at {SiteObject}, and its paired control builds"),
                (LegVerdict.Stopped, "the unmutated fixture_tests could not be built and run, so nothing could tell what a mutation of it changed"),
            ],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
        Assert.Single(sweep.Tests.Runs);
    }

    /// <summary>
    /// A worker that cannot be made is retired, saying why: the leg says it ran with fewer where another worker drove the
    /// arms, and where none was made its workers' reasons are the leg's own and each arm is stopped, naming them.
    /// </summary>
    [Fact]
    public async Task AWorkerThatCannotBeMade_IsRetired_AndOnlyWhereNoneIsMadeIsItTheLegsOwn()
    {
        using var one = new Sweep();
        one.Builder.Answer = request => request.Leg == "native/workers/2" ? ReachedVerdict.Of(LegVerdict.Failed, "exited 2") : null;

        var fewer = await one.RunAsync([ChargeBound, DepthType]);

        Assert.Equal(
            (LegVerdict.Passed, "2 arm(s): 2 passed; worker 2: its build of the unmutated tree: exited 2, so it drove no arm"),
            (fewer.Verdict, fewer.Detail));
        Assert.All(fewer.Arms, arm => Assert.Equal(1, arm.Worker));

        using var both = new Sweep();
        both.Builder.Answer = request => request.Leg.StartsWith("native/workers/", StringComparison.Ordinal) ? ReachedVerdict.Of(LegVerdict.Failed, "exited 2") : null;

        var none = await both.RunAsync([ChargeBound, DepthType]);

        Assert.Equal(LegVerdict.Failed, none.Verdict);
        Assert.Equal(
            "worker 1: its build of the unmutated tree: exited 2; worker 2: its build of the unmutated tree: exited 2; 2 arm(s): 2 stopped",
            none.Detail);
        Assert.All(none.Arms, arm => Assert.Equal(
            "no worker was left to drive it: worker 1 was retired, its build of the unmutated tree: exited 2; worker 2 was retired, its build of the unmutated tree: exited 2",
            arm.Detail));
    }

    /// <summary>
    /// A worker another sweep holds is refused-locked and never given up by this one; one the machine does not admit is
    /// not-admitted; one whose copy cannot be made is the verdict the copying reached - each saying which worker, and why.
    /// </summary>
    [Fact]
    public async Task AWorkerHeldNotAdmittedOrUncopied_IsRetiredWithItsOwnVerdict()
    {
        using var held = new Sweep { Workers = 1 };
        held.Copies.Taken.Add(held.Worker(1));

        var locked = await held.RunAsync([DepthType]);

        Assert.Equal(
            (LegVerdict.RefusedLocked, $"worker 1: '{held.Worker(1)}' is held by another sweep: {Copies.Holder}; 1 arm(s): 1 stopped"),
            (locked.Verdict, locked.Detail));
        Assert.Empty(held.Copies.Released);

        using var refused = new Sweep { Workers = 1, Admit = unit => unit.Unit == "worker-1" ? Admission.Refused(new AdmissionFact(false, 0), "memory 97% in use") : null };

        var unadmitted = await refused.RunAsync([DepthType]);

        Assert.Equal((LegVerdict.NotAdmitted, "worker 1: memory 97% in use; 1 arm(s): 1 stopped"), (unadmitted.Verdict, unadmitted.Detail));
        Assert.Empty(refused.Copies.Synced);
        Assert.Equal([refused.Worker(1)], refused.Copies.Released);

        using var uncopied = new Sweep { Workers = 1 };
        uncopied.Copies.SyncFails = _ => new HarnessException(HarnessExit.CommandFailed, "the copy could not be written");

        var failed = await uncopied.RunAsync([DepthType]);

        Assert.Equal((LegVerdict.Failed, "worker 1: the copy could not be written; 1 arm(s): 1 stopped"), (failed.Verdict, failed.Detail));
    }

    /// <summary>
    /// A copy the sync refuses to make - somebody's directory where a worker would be - refuses the run, as a host's copy
    /// does: the leg's line names the refusal as what ends the run, each arm stopped undriven.
    /// </summary>
    [Fact]
    public async Task ACopyTheSyncRefusesToMake_RefusesTheRun()
    {
        using var sweep = new Sweep { Workers = 1 };
        sweep.Copies.SyncFails = worker => new HarnessException(HarnessExit.Refused, $"'{worker}' is no copy this tool made");

        var entry = await sweep.RunAsync([DepthType]);

        Assert.Equal((HarnessExit.Refused, $"'{sweep.Worker(1)}' is no copy this tool made"), (entry.EndsTheRun?.ExitCode, entry.EndsTheRun?.Message));
        Assert.Equal((LegVerdict.Stopped, StoppedUndriven), (entry.Arms[0].Verdict, entry.Arms[0].Detail));
        Assert.Equal([sweep.Worker(1)], sweep.Copies.Released);
    }

    /// <summary>A worker another live sweep holds is taken where the sweep was told to force, as --force-lock takes a lock.</summary>
    [Fact]
    public async Task AHeldWorker_IsTaken_WhereTheSweepForces()
    {
        using var sweep = new Sweep { Workers = 1, Force = LockForce.Given };
        sweep.Copies.Taken.Add(sweep.Worker(1));

        var entry = await sweep.RunAsync([DepthType]);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.Equal([(sweep.Worker(1), LockForce.Given)], sweep.Copies.Claimed);
    }

    /// <summary>
    /// An arm its machine does not admit is not-admitted, saying why, and so at once is every arm after it, its machine
    /// asked nothing more: each would wait as long as the one refused did, and a sweep of a hundred arms would wait days
    /// to say what its first refusal said. An arm judged before it keeps its verdict, and each arm not admitted has its
    /// record.
    /// </summary>
    [Fact]
    public async Task AnArmRefusedAdmission_EndsTheRestNotAdmitted_WithoutAskingAgain()
    {
        const string Refusal = "not admitted after 1h0m: it held a heavy-leg slot, and the memory 97% in use never fell below 76%";

        using var sweep = new Sweep
        {
            Workers = 1,
            Admit = unit => unit.Unit == "charge-bound" ? Admission.Refused(new AdmissionFact(false, 3600), Refusal) : null,
        };

        var entry = await sweep.RunAsync([DepthType, ChargeBound, ChargeFloor]);

        Assert.Equal((LegVerdict.NotAdmitted, "3 arm(s): 2 not-admitted, 1 passed"), (entry.Verdict, entry.Detail));
        Assert.Equal(
            [
                ("charge-bound", LegVerdict.NotAdmitted, Refusal),
                ("depth-type", LegVerdict.Passed, $"the mutation stops the build at {SiteObject}, and its paired control builds"),
                ("charge-floor", LegVerdict.NotAdmitted, $"the sweep stopped asking its machine once arm 'charge-bound' was not admitted: {Refusal}"),
            ],
            entry.Arms.Select(arm => (arm.Arm, arm.Verdict, arm.Detail)));
        Assert.Equal(["worker-1", "depth-type", "charge-bound"], sweep.Admissions.Select(unit => unit.Unit));
        Assert.All(
            new[] { "charge-bound", "charge-floor" },
            arm => Assert.True(File.Exists(Path.Combine(sweep.Records(arm), MutationRecords.ArmRecordFileName))));
        Assert.DoesNotContain(sweep.Builder.Builds, build => build.Leg.StartsWith("native/arms/charge-", StringComparison.Ordinal));
        Assert.Empty(sweep.Tests.Runs);
    }

    /// <summary>
    /// An arm still waiting for its machine when another arm of the sweep is refused stops waiting at once, and is
    /// not-admitted as every arm after the refusal is.
    /// </summary>
    [Fact]
    public async Task AnArmWaitingForItsMachine_WhenAnotherIsRefused_StopsWaiting()
    {
        const string Refusal = "not admitted after 1h0m: it held a heavy-leg slot, and the memory 97% in use never fell below 76%";

        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var sweep = new Sweep
        {
            AdmitAsync = async (unit, token) =>
            {
                switch (unit.Unit)
                {
                    case "charge-bound":
                        await waiting.Task.WaitAsync(token);
                        return Admission.Refused(new AdmissionFact(false, 3600), Refusal);

                    case "charge-floor":
                        waiting.TrySetResult();
                        await Task.Delay(Timeout.InfiniteTimeSpan, token);
                        return null;

                    default:
                        return null;
                }
            },
        };

        var entry = await sweep.RunAsync([ChargeBound, ChargeFloor]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                (LegVerdict.NotAdmitted, Refusal),
                (LegVerdict.NotAdmitted, $"the sweep stopped asking its machine once arm 'charge-bound' was not admitted: {Refusal}"),
            ],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
        Assert.Equal([sweep.Worker(1), sweep.Worker(2)], sweep.Copies.Released.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Two arms refused while a third still waits: each refused arm says its own refusal, and the one waiting is told the
    /// first, whichever landed later.
    /// </summary>
    [Fact]
    public async Task TwoArmsRefused_TellAnArmStillWaitingTheFirstRefusal()
    {
        const string First = "not admitted after 1h0m: it held a heavy-leg slot, and the memory 97% in use never fell below 76%";
        const string Second = "not admitted after 1h0m: the 5 heavy leg(s) this machine admits at once were all held";

        var arrived = 0;
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Sweep? made = null;

        using var sweep = made = new Sweep
        {
            Workers = 3,
            AdmitAsync = async (unit, token) =>
            {
                switch (unit.Unit)
                {
                    case "charge-bound":
                        await waiting.Task.WaitAsync(token);
                        return Admission.Refused(new AdmissionFact(false, 3600), First);

                    case "charge-floor":
                        Arrived();

                        // Refused once the first refusal has ended its wait, and so after it.
                        try
                        {
                            await Task.Delay(Timeout.InfiniteTimeSpan, token);
                        }
                        catch (OperationCanceledException)
                        {
                        }

                        return Admission.Refused(new AdmissionFact(false, 3600), Second);

                    case "depth-type":
                        Arrived();

                        try
                        {
                            await Task.Delay(Timeout.InfiniteTimeSpan, token);
                        }
                        catch (OperationCanceledException)
                        {
                            // Told only once the second refusal has landed too: its arm's record is written after it.
                            var second = Path.Combine(made!.Records("charge-floor"), MutationRecords.ArmRecordFileName);

                            await TestWaits.UntilAsync(() => File.Exists(second), TestContext.Current.CancellationToken);

                            throw;
                        }

                        return null;

                    default:
                        return null;
                }
            },
        };

        var entry = await sweep.RunAsync([ChargeBound, DepthType, ChargeFloor]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                ("charge-bound", LegVerdict.NotAdmitted, First),
                ("depth-type", LegVerdict.NotAdmitted, $"the sweep stopped asking its machine once arm 'charge-bound' was not admitted: {First}"),
                ("charge-floor", LegVerdict.NotAdmitted, Second),
            ],
            entry.Arms.Select(arm => (arm.Arm, arm.Verdict, arm.Detail)));

        void Arrived()
        {
            if (Interlocked.Increment(ref arrived) == 2)
            {
                waiting.TrySetResult();
            }
        }
    }

    /// <summary>
    /// What an arm's build says decides it as the judge reads it: an object depending on a site ninja's log shows was not
    /// rebuilt is unwitnessed, and a log that cannot be read is unmeasured - neither ever passed.
    /// </summary>
    [Fact]
    public async Task ABuildThatDidNotWitnessItsRebuild_IsUnwitnessed_OrUnmeasuredWithoutALog()
    {
        using var stale = new Sweep { Workers = 1 };
        stale.Builder.Rebuilds = false;

        var unwitnessed = await stale.RunAsync([ChargeBound]);

        Assert.Equal(
            (LegVerdict.Unwitnessed, $"{SiteObject} depends on the site, and the mutated build did not rebuild it"),
            (unwitnessed.Arms[0].Verdict, unwitnessed.Arms[0].Detail));

        using var unlogged = new Sweep { Workers = 1 };
        unlogged.Builder.Logs = false;

        var unmeasured = await unlogged.RunAsync([ChargeBound]);

        Assert.Equal(
            (LegVerdict.Unmeasured, $"the mutated build: ninja's log in '{unlogged.WorkerBuild(1)}', the worker's build of {Variant.DirectoryName}, could not be read before the build, so nothing witnessed that each object depending on the site was rebuilt"),
            (unmeasured.Arms[0].Verdict, unmeasured.Arms[0].Detail));
    }

    /// <summary>
    /// A text an arm cites that the worker's copy does not hold, or a before-text holding nothing, is violated before
    /// anything of the arm is built, and its site is never written.
    /// </summary>
    [Fact]
    public async Task ATextTheCopyCannotGive_IsViolated_BeforeAnythingIsBuilt()
    {
        using var sweep = new Sweep { Workers = 1 };
        var missing = DepthType with { Id = "depth-missing", Own = DepthType.Own with { After = "texts/missing.after" } };
        var empty = DepthType with { Id = "depth-empty", Line = 9, Own = DepthType.Own with { Before = "texts/empty.before" } };

        var entry = await sweep.RunAsync([missing, empty]);

        Assert.Equal(
            [
                (LegVerdict.Violated, "text 'texts/missing.after' is not a file in the worker's copy of the tree"),
                (LegVerdict.Violated, "the text in 'texts/empty.before' holds nothing, and a text holding nothing occurs everywhere"),
            ],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
        Assert.DoesNotContain(sweep.Builder.Builds, build => build.Leg.Contains("/arms/", StringComparison.Ordinal));
        Assert.Equal(TreeFiles["src/budget.hpp"], File.ReadAllText(Path.Combine(sweep.Worker(1), "src", "budget.hpp")));
    }

    /// <summary>
    /// An arm's run starts where the leg's tests start, read for the worker's copy, in the environment they start in: the
    /// leg's host's, and the test invocation's over it. It and its binary's control both find the programs the leg's
    /// host found - a compiler's own libraries among them - and are watched as every phase is, for a stall and for a
    /// clock that stepped.
    /// </summary>
    [Fact]
    public async Task AnArmsRun_StartsWhereTheLegsTestsStart_InTheWorker_WithTheirEnvironment()
    {
        using var sweep = new Sweep
        {
            Workers = 1,
            Test = new TestConfig { All = new TestInvocation { Runner = "ctest", WorkingDirectory = "{buildDir}/tests", Env = new() { ["FIXTURE_MODE"] = "strict" } } },
            ProgramDirectories = ["/opt/mingw/bin"],
            Defaults = new HarnessDefaults { StallSeconds = 77, ClockStepToleranceMilliseconds = 1234 },
        };
        sweep.HostEnv["HOST_SETTING"] = "1";
        sweep.HostEnv["FIXTURE_MODE"] = "loose";

        await sweep.RunAsync([ChargeBound]);

        var run = sweep.Tests.Runs.Single(request => request.Bound is not null);

        Assert.Equal(Path.GetFullPath(Path.Combine(sweep.WorkerBuild(1), "tests")), Path.GetFullPath(run.WorkingDirectory));
        Assert.Equal("strict", run.Environment["FIXTURE_MODE"]);
        Assert.Equal("1", run.Environment["HOST_SETTING"]);

        Assert.Equal(["native/arms/charge-bound", "native/controls/fixture_tests"], sweep.Tests.Runs.Select(request => request.Leg).Order(StringComparer.Ordinal));
        Assert.All(sweep.Tests.Runs, request =>
        {
            Assert.Equal(["/opt/mingw/bin"], request.ProgramDirectories.Appended);
            Assert.Equal(77, request.StallSeconds);
            Assert.Equal(1234, request.ClockStepToleranceMilliseconds);
        });
    }

    /// <summary>
    /// What a sweep timed that its clock makes suspect is said on the leg's line, as a build's or a test's is, and
    /// changes no verdict: each run - an arm's, and the unmutated one that bounds it - that spanned a clock step or a
    /// host sleep, and what each of its builds says of its own - one that failed, as a BUILD-RED arm's own does, as one
    /// that passed - a worker's rebuilt from clean among them. Said in one order, whichever worker met it first.
    /// </summary>
    [Fact]
    public async Task WhatASweepTimedAcrossAClockStep_IsSaidOnTheLegsLine_AndChangesNoVerdict()
    {
        using var sweep = new Sweep { Workers = 1 };
        var stepped = $"{CMakeAdapter.BuildPhase} spanned a clock step, so its duration and every mtime it wrote are suspect";

        sweep.Tests.SteppedBy = request => request.Bound is null
            ? TimeSpan.FromSeconds(90)
            : request.Leg.EndsWith("/charge-bound", StringComparison.Ordinal) ? TimeSpan.FromSeconds(5) : null;
        sweep.Builder.RebuiltFromClean = request => request.Leg == "native/workers/1" ? "its record names another compiler" : null;
        sweep.Builder.Stepped = request => request.Leg is "native/arms/charge-floor" or "native/arms/depth-type" or "native/arms/depth-type/control" or "native/controls/fixture_tests";

        var entry = await sweep.RunAsync([ChargeBound, DepthType, ChargeFloor]);

        Assert.Equal((LegVerdict.Passed, "3 arm(s): 3 passed"), (entry.Verdict, entry.Detail));
        Assert.Equal(
            [
                $"the build of arm 'charge-floor': {stepped}",
                $"the build of arm 'depth-type': {stepped}",
                $"the build of the paired control of arm 'depth-type': {stepped}",
                $"the build of the unmutated fixture_tests: {stepped}",
                "the run of arm 'charge-bound' spanned a clock step or a host sleep (wall and monotonic time disagreed by 00:00:05), so its "
                + "duration, which its bound is held against, is suspect",
                "the run of the unmutated fixture_tests spanned a clock step or a host sleep (wall and monotonic time disagreed by 00:01:30), "
                + "so its duration, which bounds the run of each of its arms, is suspect",
                "worker 1's build of the unmutated tree: rebuilt from clean: its record names another compiler",
            ],
            entry.TimingNotes);
    }

    /// <summary>
    /// Where the leg's tests start in a directory naming one of the leg's compilers, an arm's run and its binary's
    /// control start where the worker's own build identified it: the worker is what they run, and CMake's record of the
    /// compiler is in the worker's build directory - the leg's own, which a sweep never reads, holds none here.
    /// </summary>
    [Fact]
    public async Task AnArmsRun_NamingTheLegsCompiler_IsFilledInWithWhatItsWorkersBuildIdentified()
    {
        using var sweep = new Sweep
        {
            Workers = 1,
            Test = new TestConfig { All = new TestInvocation { Runner = "ctest", WorkingDirectory = "{compiler_CXX}.d" } },
        };

        var gxx = Path.Combine(sweep.Tree, "toolchain", "bin", "g++");

        // As a configure leaves it: an answer naming the CMake that gave it, and that CMake's record of the compiler.
        sweep.Builder.Before = (request, _) =>
        {
            var build = request.BuildDirectory;
            var record = Path.Combine(build, "CMakeFiles", "4.3.2", "CMakeCXXCompiler.cmake");

            Directory.CreateDirectory(Path.Combine(build, ".cmake", "api", "v1", "reply"));
            Directory.CreateDirectory(Path.GetDirectoryName(record)!);
            File.WriteAllText(
                Path.Combine(build, ".cmake", "api", "v1", "reply", "index-2026-09-22T12-00-00-0000.json"),
                """{ "cmake": { "version": { "string": "4.3.2" } }, "reply": {} }""");
            File.WriteAllText(
                record,
                $"set(CMAKE_CXX_COMPILER \"{gxx.Replace('\\', '/')}\")\nset(CMAKE_CXX_COMPILER_ID \"GNU\")\nset(CMAKE_CXX_COMPILER_VERSION \"13.3.0\")\n");

            return Task.CompletedTask;
        };

        var leg = await sweep.RunAsync([ChargeBound]);

        Assert.True(leg.Verdict == LegVerdict.Passed, leg.Detail);
        Assert.Equal(2, sweep.Tests.Runs.Count);
        Assert.All(sweep.Tests.Runs, request => Assert.Equal(gxx + ".d", request.WorkingDirectory));
        Assert.False(Directory.Exists(Path.Combine(Variant.DirectoryUnder(sweep.Tree), "CMakeFiles")), "The leg's own build directory holds no record, so the worker's was read.");
    }

    /// <summary>
    /// A leg asked about no arm it drives touches nothing - no reading, no worker - and says each arm it left out, and
    /// why, beneath it; an arm left out beside driven ones is listed among them in the registry's order.
    /// </summary>
    [Fact]
    public async Task ALegDrivingNoArm_TouchesNothing_AndEveryArmLeftOutIsListedWithWhy()
    {
        using var idle = new Sweep();

        var nothing = await idle.RunAsync([], [new UnselectedArm(ChargeBound, "its S row, line 2, names other legs")]);

        Assert.Equal(
            (LegVerdict.SkippedNotSelected, "the sweep drives no arm on this leg; 1 arm(s): 1 skipped-not-selected"),
            (nothing.Verdict, nothing.Detail));
        Assert.Equal((LegVerdict.SkippedNotSelected, "its S row, line 2, names other legs"), (nothing.Arms[0].Verdict, nothing.Arms[0].Detail));
        Assert.Equal(0, idle.Reader!.Reads);
        Assert.Empty(idle.Copies.Claimed);

        using var some = new Sweep { Workers = 1 };

        var mixed = await some.RunAsync([DepthType], [new UnselectedArm(ChargeBound, "--arms does not name it")]);

        Assert.Equal((LegVerdict.Passed, "2 arm(s): 1 passed, 1 skipped-not-selected"), (mixed.Verdict, mixed.Detail));
        Assert.Equal(["charge-bound", "depth-type"], mixed.Arms.Select(arm => arm.Arm));
    }

    /// <summary>
    /// A worker yet to be made needs, with its copy of the tree's files, what git keeps there of the tree's history - the
    /// commit, and every commit behind it where they are asked for, which is the size of the repository. It is asked
    /// once for the sweep, since it is packed to be counted, and not at all where every worker's copy is there already.
    /// </summary>
    [Fact]
    public async Task AWorkerYetToBeMade_NeedsWhatGitKeepsOfTheTreesHistory_AskedOnceAndOnlyWhereOneIsToBeMade()
    {
        var copy = TreeFiles.Values.Sum(text => (long)text.Length);

        using var full = new Sweep { ExpectedBuildBytes = 1L << 30 };
        full.Copies.History = 3L << 30;
        full.Files = new ScriptedRoom(full.Harness.FileSystem, 10);

        var turned = await full.RunAsync([DepthType]);

        Assert.StartsWith(
            $"its first worker needs ~{DiskSpace.Size(copy + (3L << 30) + (1L << 30))}, each worker's build as declared; ",
            turned.Detail,
            StringComparison.Ordinal);
        Assert.Equal(1, full.Copies.HistoryAsked);

        using var one = new Sweep();
        Directory.CreateDirectory(one.Worker(1));

        await one.RunAsync([ChargeBound, DepthType]);

        Assert.Equal(1, one.Copies.HistoryAsked);

        using var none = new Sweep();
        Directory.CreateDirectory(none.Worker(1));
        Directory.CreateDirectory(none.Worker(2));

        var swept = await none.RunAsync([ChargeBound, DepthType]);

        Assert.Equal(LegVerdict.Passed, swept.Verdict);
        Assert.Equal(0, none.Copies.HistoryAsked);

        // And the sweep's reading is let go with the sweep, with whatever was packed of it.
        Assert.True(none.Reading!.Disposed);
    }

    /// <summary>
    /// No room for even one worker turns the leg away, as a leg whose build does not fit is turned away, each arm with it,
    /// and nothing is copied; room for fewer than it wanted runs fewer, saying so.
    /// </summary>
    [Fact]
    public async Task NoRoomForOneWorker_TurnsTheLegAway_AndRoomForFewerRunsFewer()
    {
        var copy = TreeFiles.Values.Sum(text => (long)text.Length);

        using var full = new Sweep { ExpectedBuildBytes = 1L << 30 };
        full.Files = new ScriptedRoom(full.Harness.FileSystem, 10);

        var turned = await full.RunAsync([DepthType]);

        var why = $"its first worker needs ~{DiskSpace.Size(copy + (1L << 30))}, each worker's build as declared; {DiskSpace.Size(10)} free on '/data'";

        Assert.Equal((LegVerdict.SkippedUnavailable, $"{why}; 1 arm(s): 1 skipped-unavailable"), (turned.Verdict, turned.Detail));
        Assert.Equal((LegVerdict.SkippedUnavailable, why), (turned.Arms[0].Verdict, turned.Arms[0].Detail));
        Assert.Empty(full.Copies.Synced);

        using var tight = new Sweep { ExpectedBuildBytes = 1L << 30 };
        tight.Files = new ScriptedRoom(tight.Harness.FileSystem, (1L << 30) + copy + 100);

        var fewer = await tight.RunAsync([ChargeBound, DepthType]);

        Assert.StartsWith("2 arm(s): 2 passed; 1 of 2 workers: ", fewer.Detail, StringComparison.Ordinal);
        Assert.Equal([tight.Worker(1)], tight.Copies.Synced.Select(sync => sync.Worker));
    }

    /// <summary>
    /// A worker whose build would pass this machine's path limit is never made, as a worktree's is never made: where the
    /// first would, the leg is turned away saying how to fix it; where a later one would, the sweep runs those before it.
    /// </summary>
    [Fact]
    public async Task AWorkerPastThePathLimit_IsNeverMade()
    {
        using var deep = new Sweep { Worktrees = new WorktreeSettings { PathLimit = 40 } };
        deep.Budget = new PathBudget(deep.Harness.Platform);

        var turned = await deep.RunAsync([DepthType]);

        Assert.Equal((LegVerdict.SkippedUnavailable, true), (turned.Verdict, turned.PathTooLong));
        Assert.StartsWith(
            $"worker 1 would be kept at '{deep.Worker(1)}', in the tree's .m, and build {Variant.DirectoryName} in '{deep.WorkerBuild(1)}', "
            + "where its build needs paths of ",
            turned.Detail,
            StringComparison.Ordinal);
        Assert.Contains(
            " characters, as worktrees.pathBudgetReserve and pathBudgetMargin reckon them, and every path must stay under 40: keep the tree at a "
            + "shorter path, or set worktrees.pathLimit where every tool its build runs takes longer ones; 1 arm(s): 1 skipped-unavailable",
            turned.Detail,
            StringComparison.Ordinal);
        Assert.Empty(deep.Copies.Synced);

        using var second = new Sweep();
        second.Budget.Check(Arg.Is<string>(path => path.EndsWith("-2", StringComparison.Ordinal)), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int?>())
            .Returns(PathBudgetResult.Exceeded(300, 260, -5));

        var fewer = await second.RunAsync([ChargeBound, DepthType]);

        Assert.Equal(
            $"2 arm(s): 2 passed; 1 of 2 workers: worker 2 would be kept at '{second.Worker(2)}', "
            + $"in the tree's .m, and build {Variant.DirectoryName} in '{second.WorkerBuild(2)}', where its build needs paths of 300 characters, "
            + "as worktrees.pathBudgetReserve and pathBudgetMargin reckon them, and every path must stay under 260: keep the tree at a shorter "
            + "path, or set worktrees.pathLimit where every tool its build runs takes longer ones",
            fewer.Detail);
        Assert.Equal([second.Worker(1)], second.Copies.Synced.Select(sync => sync.Worker));
    }

    /// <summary>
    /// A sweep kept from some workers by the path limit and from others by the room says how many it runs of those it
    /// wanted - never of those the path limit left - with what keeps each of the rest out.
    /// </summary>
    [Fact]
    public async Task WorkersKeptOutByTheRoomAndByThePathLimit_AreCountedAgainstThoseWanted()
    {
        var copy = TreeFiles.Values.Sum(text => (long)text.Length);

        using var tight = new Sweep { Workers = 3, ExpectedBuildBytes = 1L << 30 };
        tight.Files = new ScriptedRoom(tight.Harness.FileSystem, (1L << 30) + copy + 100);
        tight.Budget.Check(Arg.Is<string>(path => path.EndsWith("-3", StringComparison.Ordinal)), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int?>())
            .Returns(PathBudgetResult.Exceeded(300, 260, -5));

        var fewer = await tight.RunAsync([ChargeBound, DepthType, ChargeFloor]);

        Assert.Equal(
            $"3 arm(s): 3 passed; 1 of 3 workers: running 2 needs ~{DiskSpace.Size(2 * ((1L << 30) + copy))}, each worker's build as declared; "
            + $"{DiskSpace.Size((1L << 30) + copy + 100)} free on '/data'; and worker 3 would be kept at '{tight.Worker(3)}', "
            + $"in the tree's .m, and build {Variant.DirectoryName} in '{tight.WorkerBuild(3)}', where its "
            + "build needs paths of 300 characters, as worktrees.pathBudgetReserve and pathBudgetMargin reckon them, and every path must stay under "
            + "260: keep the tree at a shorter path, or set worktrees.pathLimit where every tool its build runs takes longer ones",
            fewer.Detail);
        Assert.Equal([tight.Worker(1)], tight.Copies.Synced.Select(sync => sync.Worker));
    }

    /// <summary>
    /// The path limit is reckoned for a worker as a worktree's is: the worker, its build directory below it, and below that
    /// the longest path a build makes, with the margin to spare.
    /// </summary>
    [Fact]
    public async Task APathLimit_IsReckonedForAWorker_AsAWorktreesIs()
    {
        using var sweep = new Sweep { Worktrees = new WorktreeSettings { PathBudgetReserve = 100, PathBudgetMargin = 7, PathLimit = 400 } };

        await sweep.RunAsync([DepthType]);

        var below = sweep.WorkerBuild(1).Length - sweep.Worker(1).Length;

        sweep.Budget.Received().Check(sweep.Worker(1), below + 100, 7, 400);
    }

    /// <summary>
    /// The dependency sources a worker is given are within its path limit too: where the longest path among them, below
    /// the worker, is longer than its build's, the worker is reckoned by it, and one past the limit says which it was.
    /// </summary>
    [Fact]
    public async Task APathLimit_IsReckonedByTheDependencySourcesAWorkerIsGiven_WhereTheyAreTheLonger()
    {
        var settings = new WorktreeSettings { PathBudgetReserve = 100, PathBudgetMargin = 7, PathLimit = 4000 };
        var deep = "include/" + new string('d', 300) + ".hpp";

        using var shallow = new Sweep { Worktrees = settings };
        shallow.Fetched = new FetchedSet([new FetchedSource("GOOGLETEST", Path.Combine(shallow.Tree, "..", "googletest"))], Every: true);

        await shallow.RunAsync([DepthType]);

        // Shorter than its build's longest: reckoned as it always was.
        shallow.Budget.Received().Check(shallow.Worker(1), shallow.WorkerBuild(1).Length - shallow.Worker(1).Length + 100, 7, 4000);

        using var sweep = new Sweep { Worktrees = settings };
        sweep.Fetched = shallow.Fetched;
        sweep.Copies.FetchedPath = deep;

        await sweep.RunAsync([DepthType]);

        var below = FetchedSources.KeptIn(sweep.Worker(1), "GOOGLETEST").Length - sweep.Worker(1).Length + 1 + deep.Length;

        sweep.Budget.Received().Check(sweep.Worker(1), below, 7, 4000);

        using var past = new Sweep { Worktrees = new WorktreeSettings { PathBudgetReserve = 100, PathBudgetMargin = 7, PathLimit = 200 } };
        past.Budget = new PathBudget(past.Harness.Platform);
        past.Fetched = shallow.Fetched;
        past.Copies.FetchedPath = deep;

        var turned = await past.RunAsync([DepthType]);

        Assert.Equal(LegVerdict.SkippedUnavailable, turned.Verdict);
        Assert.Contains(
            " characters, as the longest path among the dependency sources it is given and worktrees.pathBudgetMargin reckon them, and every "
            + "path must stay under 200: ",
            turned.Detail,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A subject that says how long a path its own build makes - the self-test's fixture - has each worker's paths reckoned
    /// by it in place of <c>worktrees.pathBudgetReserve</c>, the leg's own project's, and a worker past the limit says so.
    /// </summary>
    [Fact]
    public async Task ASubjectsOwnLongestPath_ReckonsItsWorkers_InPlaceOfTheConfiguredReserve()
    {
        using var sweep = new Sweep { PathReserve = 30, Worktrees = new WorktreeSettings { PathBudgetReserve = 100, PathBudgetMargin = 7, PathLimit = 400 } };

        await sweep.RunAsync([DepthType]);

        var below = sweep.WorkerBuild(1).Length - sweep.Worker(1).Length;

        sweep.Budget.Received().Check(sweep.Worker(1), below + 30, 7, 400);

        using var deep = new Sweep { PathReserve = 30, Worktrees = new WorktreeSettings { PathLimit = 40 } };
        deep.Budget = new PathBudget(deep.Harness.Platform);

        var turned = await deep.RunAsync([DepthType]);

        Assert.Contains(
            " characters, as the 30 its project's build makes below its build directory and worktrees.pathBudgetMargin reckon them, and every "
            + "path must stay under 40: ",
            turned.Detail,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A self-test holds each verdict the judge reached to the arm's design, its record written as held - a refusal of its
    /// pre-flight included - and leaves a verdict the sweep ended an arm with, as a control that stops it, as it is.
    /// </summary>
    [Fact]
    public async Task ASelfTest_HoldsEachVerdictTheJudgeReached_AndNoOther()
    {
        var misplaced = ChargeBound with { Id = "misplaced", Line = 9, Own = new MutationSite("src/nowhere.cpp", "texts/charge.before", "texts/charge.after", 9) };
        using var held = new Sweep { Workers = 1, Hold = (arm, reached) => ReachedVerdict.Of(LegVerdict.Passed, $"{arm} held, {Verdicts.Display(reached.Verdict)}: {reached.Detail}") };

        var entry = await held.RunAsync([ChargeBound, DepthType, misplaced]);

        Assert.Equal(
            [
                (LegVerdict.Passed, "charge-bound held, passed: ran 3 case(s), 1 red as declared, and said its diagnostic"),
                (LegVerdict.Passed, $"depth-type held, passed: the mutation stops the build at {SiteObject}, and its paired control builds"),
                (LegVerdict.Passed, "misplaced held, violated: site 'src/nowhere.cpp' is not a file in the worker's copy of the tree"),
            ],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));

        using (var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(held.Records("charge-bound"), MutationRecords.ArmRecordFileName))))
        {
            Assert.Equal(entry.Arms[0].Detail, record.RootElement.GetProperty("detail").GetString());
        }

        using var stopped = new Sweep { Workers = 1, Hold = (_, _) => throw new InvalidOperationException("a verdict the judge never reached was held") };
        stopped.Tests.Answer = request => request.Bound is null ? Tests.Ran(["Fixture.Depth"]) : Tests.Judged(request);

        var unheld = await stopped.RunAsync([ChargeBound]);

        Assert.Equal(
            (LegVerdict.Stopped, $"the unmutated fixture_tests has 1 red, so no mutation of it proves anything; its run's log: '{stopped.ControlLog("fixture_tests")}'"),
            (Assert.Single(unheld.Arms).Verdict, unheld.Arms[0].Detail));
    }

    /// <summary>
    /// Every arm's line carries the key of what it was judged on, and its record does too: read once, from the build of
    /// the first worker made, before that worker drives an arm - one table to each target the arms build, whichever
    /// arms build it - so arms of other rows have other keys, and an arm whose control stopped it has one as well.
    /// </summary>
    [Fact]
    public async Task EveryArmsLine_CarriesTheKeyOfWhatItWasJudgedOn_ReadOnceFromTheFirstWorkerMadeBeforeItDroveAnArm()
    {
        using var sweep = new Sweep();
        var armsBuiltBefore = new ConcurrentQueue<int>();

        sweep.Builder.Graph.Reads = (worker, _) =>
        {
            armsBuiltBefore.Enqueue(sweep.Builder.Builds.Count(build => build.TreeRoot == worker && build.Leg.Contains($"/{MutationRecords.ArmsDirectory}/", StringComparison.Ordinal)));
            return null;
        };

        var entry = await sweep.RunAsync([ChargeBound, DepthType, ChargeFloor]);
        var keys = entry.Arms.ToDictionary(arm => arm.Arm, arm => arm.Key);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.Single(sweep.Builder.Graph.AskedOfReads.Select(read => read.Worker).Distinct(StringComparer.Ordinal));
        Assert.Equal(["fixture", "fixture_tests"], sweep.Builder.Graph.AskedOfReads.Select(read => read.Target).Order(StringComparer.Ordinal));
        Assert.All(armsBuiltBefore, built => Assert.Equal(0, built));
        Assert.All(keys.Values, key => Assert.Matches("^[0-9a-f]{64}$", key));
        Assert.Equal(3, keys.Values.Distinct(StringComparer.Ordinal).Count());

        foreach (var arm in entry.Arms)
        {
            using var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(sweep.Records(arm.Arm), MutationRecords.ArmRecordFileName)));

            Assert.Equal(arm.Key, record.RootElement.GetProperty("key").GetString());
        }

        using var stopped = new Sweep { Workers = 1 };
        stopped.Tests.Answer = request => request.Bound is null ? Tests.Ran(["Fixture.Depth"]) : Tests.Judged(request);

        var control = Assert.Single((await stopped.RunAsync([ChargeBound])).Arms);

        Assert.Equal((LegVerdict.Stopped, keys["charge-bound"]), (control.Verdict, control.Key));
    }

    /// <summary>
    /// An arm whose key cannot be read - a file its target's build reads is gone - has none on its line, and is judged as
    /// it always was: a key is what an arm was judged on, and never a part of how it is judged.
    /// </summary>
    [Fact]
    public async Task AnArmWhoseKeyCannotBeRead_HasNone_AndIsJudgedAsEver()
    {
        using var sweep = new Sweep { Workers = 1 };
        var gone = Path.Combine(Path.GetTempPath(), $"gone-{Guid.NewGuid():N}", "budget.hpp");

        sweep.Builder.Graph.Reads = (_, target) => new BuiltFromSource(target, [], [new BuiltFromPath(gone, false)]);

        var entry = await sweep.RunAsync([ChargeBound, DepthType]);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.All(entry.Arms, arm => Assert.Null(arm.Key));
    }

    /// <summary>
    /// A sweep that compares its workers' keys, as a self-test does, has every worker made read what each arm is judged
    /// on from its own build - each before it drives an arm - and compares them arm by arm: where they agree, the leg
    /// reaches what its arms reach, and its line says nothing of them.
    /// </summary>
    [Fact]
    public async Task ASelfTest_ComparesEachArmsKeyAcrossItsWorkers()
    {
        using var sweep = new Sweep { ComparesKeys = true };

        var entry = await sweep.RunAsync([ChargeBound, DepthType, ChargeFloor]);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.Equal([sweep.Worker(1), sweep.Worker(2)], sweep.Builder.Graph.AskedOfReads.Select(read => read.Worker).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        Assert.Equal(4, sweep.Builder.Graph.AskedOfReads.Count);
        Assert.DoesNotContain("keys", entry.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A self-test whose workers read what an arm is judged on otherwise fails, as one whose arm missed its design does:
    /// its line names the first arm that differs, the two workers, and the part, in the words that name any difference
    /// of what an arm was judged on - and how many other arms differ too.
    /// </summary>
    [Fact]
    public async Task ASelfTestWhoseWorkersDisagreeOnAKey_Fails_NamingTheArmTheWorkersAndThePart()
    {
        using var sweep = new Sweep { ComparesKeys = true };

        sweep.Builder.Graph.Reads = (worker, target) => worker == sweep.Worker(2) && target == "fixture"
            ? new BuiltFromSource(target, [new NinjaEdge("CXX_COMPILER__fixture_", [SiteObject], ["src/fixture.cpp"], "src/fixture.cpp", "gcc", "g++ -O2 -c src/fixture.cpp")], [])
            : null;

        var entry = await sweep.RunAsync([ChargeBound, DepthType, ChargeFloor]);

        Assert.Equal(LegVerdict.Violated, entry.Verdict);
        Assert.Contains(
            "the self-test's keys differ between workers: arm 'charge-bound' on worker 2 against worker 1 - how 'fixture' is built changed; "
            + "so do those of 2 other arm(s)",
            entry.Detail,
            StringComparison.Ordinal);
        Assert.All(entry.Arms, arm => Assert.Equal(LegVerdict.Passed, arm.Verdict));
    }

    /// <summary>
    /// A compiler each worker's build identified in its own copy of the tree is one compiler to a self-test's comparison -
    /// the worker's path told in it, as in a build line - and another program is a compiler that changed, named by the
    /// least that tells the two apart.
    /// </summary>
    [Fact]
    public async Task ASelfTest_TellsEachWorkersPathInTheCompilersItIdentified_AndNamesAnotherProgram()
    {
        async Task<LegEntry> SweptAsync(Func<Sweep, string, string> program)
        {
            using var sweep = new Sweep { ComparesKeys = true };

            // As a configure leaves it: an answer naming the CMake that gave it, and that CMake's record of the compiler.
            sweep.Builder.Before = (request, _) =>
            {
                var build = request.BuildDirectory;
                var record = Path.Combine(build, "CMakeFiles", "4.3.2", "CMakeCXXCompiler.cmake");

                Directory.CreateDirectory(Path.Combine(build, ".cmake", "api", "v1", "reply"));
                Directory.CreateDirectory(Path.GetDirectoryName(record)!);
                File.WriteAllText(
                    Path.Combine(build, ".cmake", "api", "v1", "reply", "index-2026-09-22T12-00-00-0000.json"),
                    """{ "cmake": { "version": { "string": "4.3.2" } }, "reply": {} }""");
                File.WriteAllText(
                    record,
                    $"set(CMAKE_CXX_COMPILER \"{program(sweep, request.TreeRoot).Replace('\\', '/')}\")\nset(CMAKE_CXX_COMPILER_ID \"GNU\")\n"
                    + "set(CMAKE_CXX_COMPILER_VERSION \"13.3.0\")\n");

                return Task.CompletedTask;
            };

            return await sweep.RunAsync([ChargeBound, DepthType, ChargeFloor]);
        }

        var agree = await SweptAsync((_, worker) => Path.Combine(worker, "toolchain", "bin", "g++"));
        var differ = await SweptAsync((sweep, worker) => Path.Combine(worker, "toolchain", "bin", worker == sweep.Worker(2) ? "g++-13" : "g++"));

        Assert.True(agree.Verdict == LegVerdict.Passed, agree.Detail);
        Assert.Equal(LegVerdict.Violated, differ.Verdict);
        Assert.Contains(
            "the self-test's keys differ between workers: arm 'charge-bound' on worker 2 against worker 1 - its compiler changed: "
            + "CXX GNU 13.3.0 '{tree}/toolchain/bin/g++', now GNU 13.3.0 '{tree}/toolchain/bin/g++-13'; so do those of 2 other arm(s)",
            differ.Detail,
            StringComparison.Ordinal);
    }

    /// <summary>A self-test of one worker had no other worker's keys to compare with, and its line says so.</summary>
    [Fact]
    public async Task ASelfTestWithOneWorker_SaysItHadNothingToCompare()
    {
        using var sweep = new Sweep { ComparesKeys = true, Workers = 1 };

        var entry = await sweep.RunAsync([ChargeBound, DepthType]);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.Contains("one worker here, so its keys were compared with no other's", entry.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each arm's verdict is kept as the arm ends, before the next arm is built: what it reached, by which run, when, in
    /// which tree, its key and every part of it, the tables its key names, and the causes of the leg's build lines - each
    /// file of the tree the manifest is generated from, and none outside it.
    /// </summary>
    [Fact]
    public async Task AVerdict_IsRecordedAsItsArmEnds_WithWhatItWasJudgedOn()
    {
        var kept = new Kept();
        var keptBefore = new ConcurrentQueue<int>();

        using var sweep = new Sweep { Workers = 1, Sink = kept, SweptIn = "worktree o1/xa" };
        kept.Clock = () => sweep.Now;
        sweep.Builder.Before = (request, _) =>
        {
            if (request.Leg.Contains($"/{MutationRecords.ArmsDirectory}/", StringComparison.Ordinal))
            {
                keptBefore.Enqueue(kept.Judgements.Count);
            }

            return Task.CompletedTask;
        };

        var entry = await sweep.RunAsync([ChargeBound, ChargeFloor]);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.Equal([0, 1], keptBefore);
        Assert.Equal(entry.Arms.Select(arm => arm.Arm).Order(StringComparer.Ordinal), kept.Judgements.Select(judged => judged.Arm).Order(StringComparer.Ordinal));

        foreach (var arm in entry.Arms)
        {
            var (_, verdict, tables) = kept.Judgements.Single(judged => judged.Arm == arm.Arm);
            var now = kept.HandedAt[arm.Arm];

            Assert.Equal(
                ("passed", arm.Detail, sweep.Run!.Value, "worktree o1/xa", arm.Key, (string?)null),
                (verdict.Verdict, verdict.Detail, verdict.Run, verdict.SweptIn, verdict.Key, verdict.KeyUnread));
            Assert.Equal(new DateTimeOffset(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero), verdict.At);
            Assert.Equal(arm.Key, verdict.JudgedOn!.Key());
            Assert.Equal(verdict.JudgedOn.Built.Values.Order(StringComparer.Ordinal), tables.Select(table => table.Digest()).Order(StringComparer.Ordinal));
            Assert.Equal(
                [("CMakeLists.txt", FileContentHash.Of(System.Text.Encoding.UTF8.GetBytes(TreeFiles["CMakeLists.txt"])))],
                verdict.Causes!.GeneratedFrom.Select(pair => (pair.Key, pair.Value)));
            Assert.Matches("^[0-9a-f]{64}$", verdict.Causes.Generation);
            Assert.Null(verdict.Verified);
        }
    }

    /// <summary>
    /// What a test binary reads at run time, as <c>mutations.runReads</c> names it for the arm's runner, is part of the
    /// arm's key: each file of the tree's reading a pattern covers, with what it holds - so editing one moves the key of
    /// an arm that runner runs, and not a BUILD-RED arm's, which runs nothing. A file no pattern covers moves no key, and
    /// a file that leaves what the patterns cover moves it: what the runner reads at run time changed.
    /// </summary>
    [Fact]
    public async Task WhatARunnerReadsAtRunTime_AsRunReadsNamesIt_IsInTheKeyOfEachArmItRuns()
    {
        static async Task<Dictionary<string, RecordedVerdict>> SweptAsync(string golden, string unnamed, string under = "data/golden")
        {
            var kept = new Kept();

            // A BUILD-RED arm runs nothing, so holds nothing of this - even where an entry names the token its row has for a runner.
            using var sweep = new Sweep { Workers = 1, Sink = kept, RunReads = new() { ["fixture_tests"] = ["data/golden"], [MutationRegistryParser.NoRunner] = ["data"] } };

            sweep.More[$"{under}/expected.txt"] = golden;
            sweep.More["data/other.txt"] = unnamed;
            await sweep.RunAsync([ChargeBound, DepthType]);

            return kept.Judgements.ToDictionary(judged => judged.Arm, judged => judged.Verdict, StringComparer.Ordinal);
        }

        var then = await SweptAsync("3 passed", "anything");

        Assert.Equal(
            [("data/golden/expected.txt", FileContentHash.Of(System.Text.Encoding.UTF8.GetBytes("3 passed")))],
            then["charge-bound"].JudgedOn!.RunReads.Select(pair => (pair.Key, pair.Value)));
        Assert.Empty(then["depth-type"].JudgedOn!.RunReads);

        var unnamed = await SweptAsync("3 passed", "something else");

        Assert.Equal(then["charge-bound"].Key, unnamed["charge-bound"].Key);

        var edited = await SweptAsync("2 passed", "anything");

        Assert.NotEqual(then["charge-bound"].Key, edited["charge-bound"].Key);
        Assert.Equal(then["depth-type"].Key, edited["depth-type"].Key);

        var leftTheSet = await SweptAsync("3 passed", "anything", under: "data/moved");

        Assert.NotEqual(then["charge-bound"].Key, leftTheSet["charge-bound"].Key);
        Assert.Equal(then["depth-type"].Key, leftTheSet["depth-type"].Key);
    }

    /// <summary>
    /// What a runner reads at run time is found as the tree's own file system compares names: an entry of runReads spelled
    /// in another case than the reading spells the files it covers covers them still, where that file system folds case,
    /// and what they hold is in the key. An entry that covers no file of the reading leaves the arm with no key, naming
    /// the entry - as a text the arm cites that the reading lacks does.
    /// </summary>
    [Fact]
    public async Task WhatARunnerReadsAtRunTime_IsFoundAsTheTreesFileSystemComparesNames_AndAnEntryCoveringNothingLeavesNoKey()
    {
        var kept = new Kept();

        using (var sweep = new Sweep { Workers = 1, Sink = kept, RunReads = new() { ["fixture_tests"] = ["Data/Golden"] } })
        {
            sweep.More["data/golden/expected.txt"] = "3 passed";
            sweep.Files = new CaseOf(sweep.Harness.FileSystem, sweep.Tree, folds: true);

            Assert.Equal(LegVerdict.Passed, (await sweep.RunAsync([ChargeBound])).Verdict);

            var (_, verdict, _) = Assert.Single(kept.Judgements);

            Assert.NotNull(verdict.Key);
            Assert.Equal(
                [("data/golden/expected.txt", FileContentHash.Of(System.Text.Encoding.UTF8.GetBytes("3 passed")))],
                verdict.JudgedOn!.RunReads.Select(pair => (pair.Key, pair.Value)));
        }

        var lacking = new Kept();

        using (var sweep = new Sweep { Workers = 1, Sink = lacking, RunReads = new() { ["fixture_tests"] = ["data/nowhere"] } })
        {
            sweep.More["data/golden/expected.txt"] = "3 passed";

            await sweep.RunAsync([ChargeBound]);

            var (_, verdict, _) = Assert.Single(lacking.Judgements);

            Assert.Null(verdict.Key);
            Assert.Equal("runReads names data/nowhere, which covers no file of the tree", verdict.KeyUnread);
        }
    }

    /// <summary>
    /// An arm's key, as a sweep builds it, moves with each part read where the sweep runs - a text it cites edited in the
    /// tree, the environment its host declares, the developer environment its leg's toolchain names, a value of the
    /// environment its test settings give its runs, and the host its leg is named on - each to a key of its own; and stays
    /// where nothing moved, in another tree of the same content.
    /// </summary>
    [Fact]
    public async Task AnArmsKey_MovesWithAText_TheHostsEnvironment_ItsDeveloperEnvironment_ATestEnvironmentValue_AndTheHost()
    {
        static TestConfig Tested(string mode) => new() { All = new TestInvocation { Runner = "ctest", Env = new() { ["FIXTURE_MODE"] = mode } } };

        static async Task<string> KeyAsync(Action<Sweep>? change = null, string mode = "strict", HostId? named = null)
        {
            var kept = new Kept();

            using var sweep = new Sweep { Workers = 1, Sink = kept, Test = Tested(mode), Named = named };

            change?.Invoke(sweep);
            await sweep.RunAsync([ChargeBound]);

            return Assert.Single(kept.Judgements).Verdict.Key ?? throw new InvalidOperationException("the arm has no key");
        }

        var key = await KeyAsync();

        Assert.Equal(key, await KeyAsync());

        string[] moved =
        [
            await KeyAsync(sweep => File.WriteAllText(Path.Combine(sweep.Tree, "texts", "charge.diag"), "the charge was exceeded")),
            await KeyAsync(sweep => sweep.HostEnv["HOST_SETTING"] = "1"),
            await KeyAsync(sweep => sweep.DeveloperEnvironment = new DeveloperEnvironmentFact("vs", "C:/vs", "17.14", "14.44", "x64")),
            await KeyAsync(mode: "loose"),
            await KeyAsync(named: HostId.Ssh("example-pi")),
        ];

        Assert.DoesNotContain(key, moved);
        Assert.Equal(moved.Length, moved.Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>
    /// What an arm is judged on finds each text it cites as the tree's own file system compares names: a text the tree's
    /// reading spells in another case is, where that file system folds case, the file the reading holds, and what it holds
    /// is in the key - so editing it moves the key. A text the reading does not hold at all leaves the arm with no key,
    /// saying which: what the arm was judged on was not read whole.
    /// </summary>
    [Fact]
    public async Task ATextAnArmCites_IsFoundAsTheTreesFileSystemComparesNames_AndOneTheReadingLacksLeavesNoKey()
    {
        var kept = new Kept();

        using (var sweep = new Sweep { Workers = 1, Sink = kept, ReadingSpells = path => path.StartsWith("texts/", StringComparison.Ordinal) ? path.ToUpperInvariant() : path })
        {
            sweep.Files = new CaseOf(sweep.Harness.FileSystem, sweep.Tree, folds: true);

            Assert.Equal(LegVerdict.Passed, (await sweep.RunAsync([ChargeBound])).Verdict);

            var (_, verdict, _) = Assert.Single(kept.Judgements);

            Assert.NotNull(verdict.Key);
            Assert.Equal(
                JudgedOn.TextsOf(ChargeBound).Select(path => (path, (string?)FileContentHash.Of(System.Text.Encoding.UTF8.GetBytes(TreeFiles[path])))),
                verdict.JudgedOn!.Texts.Select(pair => (pair.Key, pair.Value)));
        }

        var lacking = new Kept();

        using (var sweep = new Sweep { Workers = 1, Sink = lacking, ReadingSpells = path => path == "texts/charge.diag" ? null : path })
        {
            await sweep.RunAsync([ChargeBound]);

            var (_, verdict, _) = Assert.Single(lacking.Judgements);

            Assert.Null(verdict.Key);
            Assert.Equal("the tree's reading holds no 'texts/charge.diag', which it cites", verdict.KeyUnread);
        }
    }

    /// <summary>
    /// What was not observed is not kept, and the record holds what it held of it: an arm its machine did not admit, and
    /// each after it the sweep asked nothing; an arm the sweep's stop ended while it was driven, and one no worker reached;
    /// and an arm a refusal of the run ended. The arms judged beside them are kept.
    /// </summary>
    [Fact]
    public async Task AnArmNotAdmitted_OrEndedByTheSweepsStop_LeavesTheRecordAsItWas()
    {
        var refused = new Kept();

        using (var sweep = new Sweep
        {
            Workers = 1,
            Sink = refused,
            Admit = unit => unit.Unit == "charge-bound" ? Admission.Refused(new AdmissionFact(false, 3600), "not admitted after 1h0m") : null,
        })
        {
            var entry = await sweep.RunAsync([DepthType, ChargeBound, ChargeFloor]);

            Assert.Equal(LegVerdict.NotAdmitted, entry.Verdict);
        }

        var stopped = new Kept();

        using (var sweep = new Sweep { Workers = 1, Sink = stopped })
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            sweep.Tests.Before = async (request, token) =>
            {
                if (request.Bound is not null)
                {
                    await stop.CancelAsync();
                    token.ThrowIfCancellationRequested();
                }
            };

            var entry = await sweep.RunAsync([DepthType, ChargeBound, ChargeFloor], cancellationToken: stop.Token);

            Assert.Equal(LegVerdict.Stopped, entry.Verdict);
        }

        var ended = new Kept();

        using (var sweep = new Sweep { Workers = 1, Sink = ended })
        {
            sweep.Builder.Throws = request => request.Leg == "native/arms/charge-bound"
                ? new HarnessException(HarnessExit.ConfigInvalid, "a setting is wrong.")
                : null;

            var entry = await sweep.RunAsync([DepthType, ChargeBound, ChargeFloor]);

            Assert.NotNull(entry.EndsTheRun);
        }

        Assert.All(
            new[] { refused, stopped, ended },
            sink => Assert.Equal([("depth-type", "passed")], sink.Judgements.Select(judged => (judged.Arm, judged.Verdict.Verdict))));
    }

    /// <summary>
    /// An arm stopped because its runner's unmutated control did not pass is kept, with its key: the newest evidence on
    /// what it is judged on is that its binary is not green unmutated.
    /// </summary>
    [Fact]
    public async Task AnArmStoppedForItsRunnersControl_IsRecorded()
    {
        var kept = new Kept();

        using var sweep = new Sweep { Workers = 1, Sink = kept };
        sweep.Tests.Answer = request => request.Bound is null ? Tests.Ran(["Fixture.Depth"]) : Tests.Judged(request);

        var entry = await sweep.RunAsync([ChargeBound, ChargeFloor]);

        Assert.Equal(
            entry.Arms.Select(arm => (arm.Arm, "stopped", arm.Detail, arm.Key)).Order(),
            kept.Judgements.Select(judged => (judged.Arm, judged.Verdict.Verdict, judged.Verdict.Detail, judged.Verdict.Key)).Order());
        Assert.All(entry.Arms, arm => Assert.NotNull(arm.Key));
    }

    /// <summary>
    /// Where the sweep's verdicts were not all kept - the leg's record cannot be read, or could not be written - its line
    /// says so, once, beside its counts.
    /// </summary>
    [Fact]
    public async Task ALegWhoseVerdictsWereNotAllRecorded_SaysSoOnItsLine()
    {
        const string Unrecorded = "none of its verdicts was recorded: 'native.json' cannot be read";

        using var sweep = new Sweep { Workers = 1, Sink = new Kept { Unrecorded = Unrecorded } };

        var entry = await sweep.RunAsync([ChargeBound]);

        Assert.Equal($"1 arm(s): 1 passed; {Unrecorded}", entry.Detail);
    }

    /// <summary>
    /// What a self-test's arms were judged on is never put on their lines nor in their records: it is the fixture's, read
    /// to be compared between workers, and nothing keeps it.
    /// </summary>
    [Fact]
    public async Task ASelfTestsKeys_AreNeverRecorded()
    {
        using var sweep = new Sweep { ComparesKeys = true, Hold = (arm, reached) => ReachedVerdict.Of(LegVerdict.Passed, $"{arm} held: {reached.Detail}") };

        var entry = await sweep.RunAsync([ChargeBound, DepthType]);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.All(entry.Arms, arm =>
        {
            Assert.Null(arm.Key);

            using var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(sweep.Records(arm.Arm), MutationRecords.ArmRecordFileName)));

            Assert.False(record.RootElement.TryGetProperty("key", out _));
        });
    }

    /// <summary>
    /// Under <c>--pending</c> the first worker is made alone - claimed, synced, built whole - and what every arm is judged
    /// on is read from its build before any arm is mutated and before any other worker is made; each arm the record holds
    /// nothing of is pending, said so on its line and in its progress, and swept as it would be without it.
    /// </summary>
    [Fact]
    public async Task UnderPending_TheFirstWorkerIsMadeAlone_AndEveryKeyComputedBeforeAnyArmIsMutated()
    {
        using var sweep = new Sweep { Recorded = new RecordedArms() };
        var readWhenTheSecondWasMade = -1;
        var armsBuiltBefore = new ConcurrentQueue<int>();

        sweep.Copies.AfterSync = worker =>
        {
            if (worker == sweep.Worker(2))
            {
                readWhenTheSecondWasMade = sweep.Builder.Graph.AskedOfReads.Count;
            }
        };
        sweep.Builder.Graph.Reads = (worker, _) =>
        {
            armsBuiltBefore.Enqueue(sweep.Builder.Builds.Count(build => build.Leg.Contains($"/{MutationRecords.ArmsDirectory}/", StringComparison.Ordinal)));
            return null;
        };

        var entry = await sweep.RunAsync([ChargeBound, DepthType, ChargeFloor]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.True(entry.Verdict == LegVerdict.Passed, entry.Detail);
        Assert.Equal([sweep.Worker(1), sweep.Worker(2)], sweep.Copies.Synced.Select(sync => sync.Worker));
        Assert.Equal(["worker-1", "worker-2"], sweep.Admissions.Select(unit => unit.Unit).Where(unit => unit.StartsWith("worker-", StringComparison.Ordinal)));
        Assert.Equal(2, readWhenTheSecondWasMade);
        Assert.All(sweep.Builder.Graph.AskedOfReads, read => Assert.Equal(sweep.Worker(1), read.Worker));
        Assert.All(armsBuiltBefore, built => Assert.Equal(0, built));
        Assert.All(entry.Arms, arm =>
        {
            Assert.Equal((LegVerdict.Passed, "never-swept", "never swept on this leg"), (arm.Verdict, arm.Pending?.Code, arm.Pending?.Said));
            Assert.Null(arm.Held);
            Assert.NotNull(arm.Key);
        });
        Assert.Equal(new PendingSweep(0, 3), entry.PendingSweep);
        Assert.Equal("3 arm(s) swept: 3 passed; 0 hold a passed", entry.Detail);
        Assert.Contains("verifying 0 arm(s) with a recorded passed against the tree as read and worker 1's build", sweep.Said);
        Assert.Contains("3 arm(s) pending: 3 never swept; 0 hold a passed", sweep.Said);
        Assert.Contains(sweep.Said, said => said.StartsWith("arm charge-bound, on worker ", StringComparison.Ordinal) && said.EndsWith(": pending, never swept on this leg", StringComparison.Ordinal));

        using var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(sweep.Records("charge-bound"), MutationRecords.ArmRecordFileName)));

        Assert.Equal("never-swept", record.RootElement.GetProperty("pending").GetProperty("code").GetString());
    }

    /// <summary>
    /// An arm whose key, read again from the first worker's build, is a recorded passed's is held: never driven, its line
    /// skipped-not-selected saying which run's passed holds and when, with its key and that passed beneath it - and the
    /// record told, once for every arm held, that this run verified each. With nothing pending no other worker is made,
    /// the worker made is given back, and the leg passes on its own verdict, saying nothing is pending.
    /// </summary>
    [Fact]
    public async Task AnArmWhoseKeyIsARecordedPassedsKey_IsHeld_AndNotDriven()
    {
        using var sweep = new Sweep();

        sweep.Sink = sweep.Recording();

        var swept = await sweep.RunAsync([ChargeBound, DepthType]).WaitAsync(Patience, TestContext.Current.CancellationToken);
        var first = sweep.Run!.Value;
        var built = sweep.Builder.Builds.Count;
        var synced = sweep.Copies.Synced.Count;

        Assert.Equal(LegVerdict.Passed, swept.Verdict);

        var kept = new Kept();

        sweep.Sink = kept;
        sweep.Recorded = sweep.RecordedOf(ChargeBound, DepthType);

        var recorded = sweep.Record.Read(LegName);
        var entry = await sweep.RunAsync([ChargeBound, DepthType], [new UnselectedArm(ChargeFloor, "--arms does not name it")])
            .WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.Equal("nothing is pending: 2 arm(s) hold a passed, each verified here; 1 not selected", entry.Detail);
        Assert.Equal(new PendingSweep(2, 0), entry.PendingSweep);
        Assert.Equal([sweep.Worker(1)], sweep.Copies.Synced.Skip(synced).Select(sync => sync.Worker));
        Assert.DoesNotContain(sweep.Builder.Builds.Skip(built), build => build.Leg.Contains($"/{MutationRecords.ArmsDirectory}/", StringComparison.Ordinal));
        Assert.Contains(sweep.Worker(1), sweep.Copies.Released);
        Assert.Empty(kept.Judgements);
        Assert.Contains("nothing is pending: 2 arm(s) hold a passed, each verified here", sweep.Said);

        foreach (var arm in entry.Arms.Where(arm => arm.Arm != "charge-floor"))
        {
            var passed = Assert.Single(recorded.Arms[arm.Arm]);

            Assert.Equal(LegVerdict.SkippedNotSelected, arm.Verdict);
            Assert.Equal($"--pending left it out: its passed of run {first} ({passed.When}) holds", arm.Detail);
            Assert.Equal((passed.Key, new ArmHeld(first, passed.At)), (arm.Key, arm.Held));
            Assert.Null(arm.Pending);
            Assert.Null(arm.Records);
        }

        var (keys, by) = Assert.Single(kept.Verifications);

        Assert.Equal(entry.Arms.Where(arm => arm.Held is not null).Select(arm => (arm.Arm, arm.Key!)).Order(), keys.Select(pair => (pair.Key, pair.Value)).Order());
        Assert.Equal(sweep.Run!.Value, by.Run);
    }

    /// <summary>
    /// An arm whose last verdict on the key read now is no passed is pending for that verdict, and swept: a passed of
    /// another key never holds it, and the record holds no passed of this one.
    /// </summary>
    [Fact]
    public async Task AnArmWhoseLastVerdictOnItsKeyIsNoPassed_IsSwept_SayingSo()
    {
        using var sweep = new Sweep { Workers = 1 };

        sweep.Sink = sweep.Recording();
        sweep.Tests.Answer = _ => Tests.Ran([]);
        Assert.Equal(LegVerdict.Survived, (await sweep.RunAsync([ChargeBound])).Verdict);

        sweep.Recorded = sweep.RecordedOf(ChargeBound);

        var entry = await sweep.RunAsync([ChargeBound]);
        var arm = Assert.Single(entry.Arms);

        Assert.Equal(("last-not-passed", "its last verdict is survived, not passed"), (arm.Pending?.Code, arm.Pending?.Said));
        Assert.Equal(LegVerdict.Survived, arm.Verdict);
        Assert.Contains("arm charge-bound, on worker 1: pending, its last verdict is survived, not passed", sweep.Said);
    }

    /// <summary>
    /// A host sweeping one leg of a run under <c>--pending</c>, given a record the machine that dispatched it cannot read -
    /// one that cannot be, or one a newer build wrote - reads what it was given as it was: every arm of its leg is pending
    /// for that, saying so, and swept, and the leg reaches its own verdict.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecordTheDispatcherCannotRead_LeavesEveryArmPendingOnTheHost_SayingWhy(bool newer)
    {
        var unread = newer ? RecordUnread.Newer(2) : RecordUnread.Because("it is not JSON");
        using var sweep = new Sweep { Workers = 1, Recorded = RecordedArms.OfCarried(RecordedArms.Unreadable(unread).Carried()) };

        var entry = await sweep.RunAsync([ChargeBound, DepthType]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.True(entry.Verdict == LegVerdict.Passed, entry.Detail);
        Assert.Equal(new PendingSweep(0, 2), entry.PendingSweep);
        Assert.All(entry.Arms, arm => Assert.Equal(
            newer
                ? ("record-newer", $"the record of this leg was written by a newer {ToolPackage.Id}")
                : ("record-unreadable", "the record of this leg cannot be read: it is not JSON"),
            (arm.Pending?.Code, arm.Pending?.Said)));
    }

    /// <summary>
    /// A file its runner reads at run time renamed by case alone, in a tree whose file system folds case, is spelt
    /// otherwise by the tree's reading, and so by the key: a sweep under <c>--pending</c> finds the arm pending for what
    /// its runner reads at run time, naming both spellings, and sweeps it - never ending the leg over a key that moved
    /// with nothing said for it.
    /// </summary>
    [Fact]
    public async Task ARunTimeReadRenamedByCaseAlone_IsPendingForWhatItsRunnerReads_UnderPending()
    {
        var spelt = "data/golden/expected.txt";

        using var sweep = new Sweep
        {
            Workers = 1,
            RunReads = new() { ["fixture_tests"] = ["data/golden"] },
            ReadingSpells = path => path == "data/golden/expected.txt" ? spelt : path,
        };

        sweep.More["data/golden/expected.txt"] = "3 passed";
        sweep.Files = new CaseOf(sweep.Harness.FileSystem, sweep.Tree, folds: true);
        sweep.Sink = sweep.Recording();
        Assert.Equal(LegVerdict.Passed, (await sweep.RunAsync([ChargeBound])).Verdict);

        spelt = "data/golden/Expected.txt";
        sweep.Recorded = sweep.RecordedOf(ChargeBound);

        var entry = await sweep.RunAsync([ChargeBound]).WaitAsync(Patience, TestContext.Current.CancellationToken);
        var arm = Assert.Single(entry.Arms);

        Assert.True(entry.Verdict == LegVerdict.Passed, entry.Detail);
        Assert.Equal(
            ("run-reads-moved", "what its runner reads at run time moved: data/golden/Expected.txt, data/golden/expected.txt"),
            (arm.Pending?.Code, arm.Pending?.Said));
        Assert.Equal(LegVerdict.Passed, arm.Verdict);
    }

    /// <summary>
    /// The workers a sweep under <c>--pending</c> makes beyond its first are as many as the arms it found pending need -
    /// never as many as it would drive without it - and its line counts the arms it swept apart from those that held.
    /// </summary>
    [Fact]
    public async Task TheWorkersMadeBeyondTheFirst_AreAsManyAsThePendingArmsNeed()
    {
        using var sweep = new Sweep { Workers = 3 };

        sweep.Sink = sweep.Recording();
        await sweep.RunAsync([ChargeBound]);

        var synced = sweep.Copies.Synced.Count;

        sweep.Recorded = sweep.RecordedOf(ChargeBound, DepthType, ChargeFloor);

        var entry = await sweep.RunAsync([ChargeBound, DepthType, ChargeFloor]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.True(entry.Verdict == LegVerdict.Passed, entry.Detail);
        Assert.Equal([sweep.Worker(1), sweep.Worker(2)], sweep.Copies.Synced.Skip(synced).Select(sync => sync.Worker).Order(StringComparer.Ordinal));
        Assert.Equal("2 arm(s) swept: 2 passed; 1 hold a passed", entry.Detail);
        Assert.Equal(new PendingSweep(1, 2), entry.PendingSweep);
        Assert.Equal(
            [("charge-bound", LegVerdict.SkippedNotSelected, null), ("depth-type", LegVerdict.Passed, "never-swept"), ("charge-floor", LegVerdict.Passed, "never-swept")],
            entry.Arms.Select(arm => (arm.Arm, arm.Verdict, arm.Pending?.Code)));
        Assert.Contains("2 arm(s) pending: 2 never swept; 1 hold a passed", sweep.Said);
    }

    /// <summary>
    /// A first worker that cannot be made under <c>--pending</c> is the leg's failure as any worker's is where none is
    /// made, every arm is said not driven, and the leg's line says nothing of it was verified.
    /// </summary>
    [Fact]
    public async Task UnderPending_AFirstWorkerThatCannotBeMade_VerifiesNothing_AndSaysSo()
    {
        using var sweep = new Sweep { Recorded = new RecordedArms() };

        sweep.Copies.SyncFails = _ => new IOException("the disk is full");

        var entry = await sweep.RunAsync([ChargeBound, DepthType]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.NotEqual(LegVerdict.Passed, entry.Verdict);
        Assert.StartsWith("worker 1: the disk is full; ", entry.Detail, StringComparison.Ordinal);
        Assert.Contains("nothing of it was verified, since its first worker was not made", entry.Detail, StringComparison.Ordinal);
        Assert.Equal([sweep.Worker(1)], sweep.Copies.Claimed.Select(claim => claim.Worker));
        Assert.Null(entry.PendingSweep);
        Assert.All(entry.Arms, arm =>
        {
            Assert.Equal(LegVerdict.Stopped, arm.Verdict);
            Assert.StartsWith("no worker was left to drive it: worker 1 was retired, ", arm.Detail, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// An arm nothing a listing reads moved for is swept all the same where a sweep reads that something else moved -
    /// what only the leg's machine and a worker's build read - its line and its progress saying what, in the words that
    /// name every difference of a key: one case to each reason only a sweep gives.
    /// </summary>
    [Theory]
    [InlineData("compiler-changed", "its compiler changed: CXX GNU 13.3.0, now GNU 14.1.0")]
    [InlineData("lines-changed", "how 'fixture_tests' is built changed")]
    [InlineData("set-changed", "a file joined or left what 'fixture_tests' is built from")]
    [InlineData("made-moved", "a file its build makes moved, in {build}/generated")]
    [InlineData("fetched-moved", "the sources of 'PLUMB' its build fetched moved")]
    [InlineData("outside-moved", "a file outside the tree its build reads moved, in ")]
    [InlineData("environment-changed", "its developer environment changed")]
    [InlineData("key-unreadable", "what it would be judged on cannot be read now: ")]
    public async Task AnArmUnmovedHere_WhoseCompilerChanged_IsSwept_SayingWhy(string code, string said)
    {
        using var outside = new TempDirectory();
        using var sweep = new Sweep { Workers = 1 };
        var generation = 1;

        outside.WriteFile("sys.h", "1");
        sweep.Fetched = new FetchedSet([new FetchedSource("PLUMB", outside.Combine("plumb"))], Every: true);
        sweep.Copies.FetchedFiles = _ => [("CMakeLists.txt", code == "fetched-moved" ? generation : 1)];
        sweep.DeveloperEnvironment = new DeveloperEnvironmentFact("vs", "C:/vs", "17.14", "14.44", "x64");
        sweep.Builder.Before = (request, _) =>
        {
            var build = request.BuildDirectory;
            var compiler = Path.Combine(build, "CMakeFiles", "4.3.2", "CMakeCXXCompiler.cmake");

            Directory.CreateDirectory(Path.Combine(build, ".cmake", "api", "v1", "reply"));
            Directory.CreateDirectory(Path.GetDirectoryName(compiler)!);
            Directory.CreateDirectory(Path.Combine(build, "generated"));
            File.WriteAllText(Path.Combine(build, ".cmake", "api", "v1", "reply", "index-2026-09-22T12-00-00-0000.json"), """{ "cmake": { "version": { "string": "4.3.2" } }, "reply": {} }""");
            File.WriteAllText(
                compiler,
                $"set(CMAKE_CXX_COMPILER \"/usr/bin/g++\")\nset(CMAKE_CXX_COMPILER_ID \"GNU\")\n"
                + $"set(CMAKE_CXX_COMPILER_VERSION \"{(code == "compiler-changed" && generation == 2 ? "14.1.0" : "13.3.0")}\")\n");
            File.WriteAllText(Path.Combine(build, "generated", "config.h"), code == "made-moved" ? $"#define GENERATION {generation}" : "#define GENERATION 1");

            return Task.CompletedTask;
        };
        sweep.Builder.Graph.Reads = (worker, target) =>
        {
            var fixture = sweep.Builder.Graph.Fixture(worker, target);
            var build = MutationWorkers.BuildDirectoryOf(worker);

            if (target != "fixture_tests")
            {
                return fixture;
            }

            IReadOnlyList<BuiltFromPath> read =
            [
                .. fixture.Read.Where(path => !(code == "set-changed" && generation == 2 && path.Path.EndsWith("budget.hpp", StringComparison.Ordinal))),
                new BuiltFromPath(Path.Combine(build, "generated", "config.h"), false),
                new BuiltFromPath(Path.Combine(FetchedSources.KeptIn(worker, "PLUMB"), "CMakeLists.txt"), false),
                new BuiltFromPath(outside.Combine("sys.h"), false),
                .. code == "key-unreadable" && generation == 2 ? [new BuiltFromPath(outside.Combine("gone.h"), false)] : Array.Empty<BuiltFromPath>(),
            ];

            return fixture with
            {
                Lines = code == "lines-changed" && generation == 2
                    ? [.. fixture.Lines.Select(line => line with { Command = line.Command + " -O2" })]
                    : fixture.Lines,
                Read = read,
            };
        };

        sweep.Sink = sweep.Recording();
        Assert.Equal(LegVerdict.Passed, (await sweep.RunAsync([ChargeBound])).Verdict);

        generation = 2;

        if (code == "outside-moved")
        {
            outside.WriteFile("sys.h", "2");
        }

        if (code == "environment-changed")
        {
            sweep.DeveloperEnvironment = sweep.DeveloperEnvironment! with { ToolsVersion = "14.50" };
        }

        sweep.Recorded = sweep.RecordedOf(ChargeBound);

        var arm = Assert.Single((await sweep.RunAsync([ChargeBound]).WaitAsync(Patience, TestContext.Current.CancellationToken)).Arms);

        Assert.Equal(LegVerdict.Passed, arm.Verdict);
        Assert.Equal(code, arm.Pending?.Code);
        Assert.StartsWith(said, arm.Pending!.Said, StringComparison.Ordinal);
        Assert.Contains($"arm charge-bound, on worker 1: pending, {arm.Pending.Said}", sweep.Said);
    }

    /// <summary>
    /// The dependency sources the leg's own build fetched are read once, for every worker, and each worker is given its
    /// own copy before it builds, and configured with it: so no build of a worker reads the leg's own build directory,
    /// which a clean of the leg removes and a build of it may fetch again while the sweep runs. Sources the tree's own
    /// reading carries are the worker's already, in its copy of the tree, and are read no second time; and what the
    /// project points at itself is the project's to say. A worker's room is its copy of both.
    /// </summary>
    [Fact]
    public async Task EachWorker_IsGivenItsOwnCopyOfWhatTheLegsBuildFetched_AndIsConfiguredWithIt()
    {
        using var sweep = new Sweep();
        var legsBuild = Variant.DirectoryUnder(sweep.Tree);
        var googletest = Path.Combine(legsBuild, "_deps", "googletest-src");

        sweep.CacheVars["FETCHCONTENT_SOURCE_DIR_OWN"] = "/opt/own";
        sweep.Fetched = new FetchedSet(
            [
                new FetchedSource("GOOGLETEST", googletest),
                new FetchedSource("OWN", "/opt/own"),
                new FetchedSource("VENDORED", Path.Combine(sweep.Tree, "src")),
            ],
            Every: true);
        sweep.Builder.Throws = request => sweep.Copies.FetchedGiven.Any(given => given.Worker == request.TreeRoot)
            ? null
            : new InvalidOperationException("built before it was given its dependency sources");

        var entry = await sweep.RunAsync([ChargeBound, ChargeFloor]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, "2 arm(s): 2 passed"), (entry.Verdict, entry.Detail));
        Assert.Equal([googletest], sweep.Copies.FetchedRead);
        Assert.Equal([sweep.Worker(1), sweep.Worker(2)], sweep.Copies.FetchedGiven.Select(given => given.Worker).Order(StringComparer.Ordinal));
        Assert.All(
            sweep.Copies.FetchedGiven,
            given => Assert.Equal([("GOOGLETEST", googletest, (long)Copies.FetchedBytes)], given.Fetched.Select(read => (read.Source.Name, read.Files.Root, read.Bytes))));

        Assert.NotEmpty(sweep.Builder.Builds);
        Assert.All(sweep.Builder.Builds, build =>
        {
            var worker = build.TreeRoot;

            Assert.Equal(
                [
                    ("FETCHCONTENT_FULLY_DISCONNECTED", "ON"),
                    ("FETCHCONTENT_SOURCE_DIR_GOOGLETEST", FetchedSources.KeptIn(worker, "GOOGLETEST").Replace('\\', '/')),
                    ("FETCHCONTENT_SOURCE_DIR_OWN", "/opt/own"),
                    ("FETCHCONTENT_SOURCE_DIR_VENDORED", Path.Combine(worker, "src").Replace('\\', '/')),
                ],
                build.Project.CacheVars.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => (pair.Key, pair.Value)));
            Assert.DoesNotContain(build.Project.CacheVars.Values, value => value.StartsWith(legsBuild.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase));
        });

        var room = sweep.Admissions.Single(unit => unit.Unit == "worker-1").Room!;

        Assert.Equal(TreeFiles.Values.Sum(text => (long)text.Length) + Copies.FetchedBytes, room.Bytes);
        Assert.Equal("its copy of the tree, and of the dependency sources the leg's build fetched", room.Source);

        // Said as it is done: the one reading, which a large dependency makes a wait, and each worker's being given it.
        Assert.Single(sweep.Said, said => said == $"reading the sources of 'GOOGLETEST' the leg's build fetched, '{googletest}', once for every worker");
        Assert.Contains("worker 1: giving it the dependency sources the leg's build fetched", sweep.Said);
        Assert.Contains("worker 2: giving it the dependency sources the leg's build fetched", sweep.Said);
    }

    /// <summary>
    /// A dependency the project's cacheVars name in another case than FetchContent reads is still the project's to say,
    /// as every name of the configuration compares, so no worker is given it; but the name the project spelt points no
    /// dependency anywhere, in a worker as in the leg, so fetching stays on and the worker fetches it as the leg's
    /// build did - turned off, its configure would find no sources at all.
    /// </summary>
    [Fact]
    public async Task ADependencyTheProjectNamesInAnotherCase_IsLeftToIt_AndFetchingStaysOn()
    {
        using var sweep = new Sweep { Workers = 1 };
        var legsBuild = Variant.DirectoryUnder(sweep.Tree);
        var googletest = Path.Combine(legsBuild, "_deps", "googletest-src");
        var json = Path.Combine(legsBuild, "_deps", "json-src");

        sweep.CacheVars["fetchcontent_source_dir_json"] = "/opt/nothing-reads-this";
        sweep.Fetched = new FetchedSet([new FetchedSource("GOOGLETEST", googletest), new FetchedSource("JSON", json)], Every: true);

        var entry = await sweep.RunAsync([ChargeBound]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.Equal([googletest], sweep.Copies.FetchedRead);
        Assert.NotEmpty(sweep.Builder.Builds);
        Assert.All(sweep.Builder.Builds, build => Assert.Equal(
            [
                ("FETCHCONTENT_SOURCE_DIR_GOOGLETEST", FetchedSources.KeptIn(build.TreeRoot, "GOOGLETEST").Replace('\\', '/')),
                ("fetchcontent_source_dir_json", "/opt/nothing-reads-this"),
            ],
            build.Project.CacheVars.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => (pair.Key, pair.Value))));
    }

    /// <summary>
    /// A worker of a leg whose build fetched nothing is still made what the sweep read: whatever it kept of dependency
    /// sources from an earlier sweep is removed, and it is configured with none.
    /// </summary>
    [Fact]
    public async Task AWorkerOfALegThatFetchedNothing_KeepsNoDependencySources_AndIsConfiguredWithNone()
    {
        using var sweep = new Sweep { Workers = 1 };

        var entry = await sweep.RunAsync([ChargeBound]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.Empty(sweep.Copies.FetchedRead);
        Assert.Equal([(sweep.Worker(1), 0)], sweep.Copies.FetchedGiven.Select(given => (given.Worker, given.Fetched.Count)));
        Assert.All(sweep.Builder.Builds, build => Assert.Empty(build.Project.CacheVars));
        Assert.Equal("its copy of the tree", sweep.Admissions.Single(unit => unit.Unit == "worker-1").Room!.Source);
        Assert.DoesNotContain(sweep.Said, said => said.Contains("dependency sources", StringComparison.Ordinal));

        // Whatever an earlier sweep's configure gave the worker's build directory is removed from its cache by every
        // configure, before it is given this sweep's: given nothing now, it holds nothing a sweep gave.
        Assert.All(sweep.Builder.Builds, build => Assert.Equal(["FETCHCONTENT_SOURCE_DIR_*", "FETCHCONTENT_FULLY_DISCONNECTED"], build.UnsetFirst));
    }

    /// <summary>
    /// A worker that cannot be given the dependency sources as they were read - they moved since - is retired alone,
    /// saying so, and the other drives every arm; sources that cannot be read at all end the sweep before any worker is
    /// made, as a tree that cannot be read does; and links among them, which no copy carries, are said on the leg's line.
    /// </summary>
    [Fact]
    public async Task DependencySourcesThatMoved_RetireTheWorkerNotGivenThem_AndOnesThatCannotBeReadEndTheSweep()
    {
        using var sweep = new Sweep();
        var googletest = Path.Combine(Variant.DirectoryUnder(sweep.Tree), "_deps", "googletest-src");

        sweep.Fetched = new FetchedSet([new FetchedSource("GOOGLETEST", googletest)], Every: false);
        sweep.Copies.FetchedLinks = ["docs/latest", "docs/stable"];
        sweep.Copies.FetchedFails = worker => worker == sweep.Worker(2) ? new HarnessException(LegExit.InputsMoved, "its sources moved") : null;

        var fewer = await sweep.RunAsync([ChargeBound, ChargeFloor]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(
            (LegVerdict.Passed,
                "2 arm(s): 2 passed; the sources of 'GOOGLETEST' the leg's build fetched hold 2 link(s), which no worker is given: docs/latest, docs/stable; "
                + "worker 2: its sources moved, so it drove no arm"),
            (fewer.Verdict, fewer.Detail));
        Assert.All(fewer.Arms, arm => Assert.Equal(1, arm.Worker));
        Assert.All(sweep.Builder.Builds, build => Assert.DoesNotContain("FETCHCONTENT_FULLY_DISCONNECTED", build.Project.CacheVars.Keys));
        Assert.Contains("hold 2 link(s), which no worker is given", sweep.Harness.StandardError.ToString(), StringComparison.Ordinal);

        using var unread = new Sweep();

        unread.Fetched = sweep.Fetched;
        unread.Copies.FetchedReadFails = _ => new HarnessException(LegExit.InputsMoved, "they changed while they were read");

        var moved = await Assert.ThrowsAsync<HarnessException>(() => unread.RunAsync([ChargeBound]).WaitAsync(Patience, TestContext.Current.CancellationToken));

        Assert.Equal(LegExit.InputsMoved, moved.ExitCode);
        Assert.Empty(unread.Copies.Synced);
    }

    /// <summary>
    /// A sweep keeps its workers in the family it is given, wherever the tree it reads is: a self-test's are listed,
    /// claimed, made and built beside the leg's own tree, in the self-test's family, never beside the fixture it reads.
    /// </summary>
    [Fact]
    public async Task ASweep_KeepsItsWorkersInTheFamilyItIsGiven_NeverBesideTheTreeItReads()
    {
        using var sweep = new Sweep { Workers = 2 };
        var family = MutationWorkers.Of(Path.Combine(Path.GetDirectoryName(sweep.Tree)!, "legs-tree"), Variant, selfTest: true);

        sweep.Family = family;

        var entry = await sweep.RunAsync([ChargeBound, ChargeFloor]);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.Equal([family], sweep.Copies.Families);
        Assert.Equal([family.PathOf(1), family.PathOf(2)], sweep.Copies.Synced.Select(sync => sync.Worker).Order(StringComparer.Ordinal));
        Assert.Equal([family.PathOf(1), family.PathOf(2)], sweep.Copies.Claimed.Select(claim => claim.Worker).Order(StringComparer.Ordinal));
        Assert.All(sweep.Builder.Builds, build => Assert.StartsWith(family.Root + "-", build.TreeRoot, StringComparison.Ordinal));
        Assert.Equal([sweep.Tree], sweep.Reader!.Trees);
    }

    /// <summary>
    /// A worker beyond <c>mutations.workers</c> whose removal fails is said and left, read by the end the removal began as
    /// (KnownCauses.RefusalBegun), as every unit of the sweep is: a failure of a file alone is said and the sweep goes on; one
    /// kept beside a place the walk could not see past is said, and the place then ends the sweep refused naming it, never
    /// lost in the warning; and a place held made once that was removed - a refusal of the run - ends it refused in its own
    /// words, never said as a worker left, as a failure met at what every run decides by (KnownCauses.InAFileEveryRunDecidesBy)
    /// ends it in its own code; and a stop the removal began as, a failure of a file met beside it - which the two come to,
    /// 130, by the one reader of an end - passes by as it was raised, never said as a worker left. Red where the removal is
    /// read by the type it was raised together as, where the place beside the failure is dropped with it, or where a stop
    /// the removal began as is taken for a worker left.
    /// </summary>
    /// <param name="raised">What the removal raised: a failure alone, one beside a place, a place removed, a stop with a failure beside it, or a failure met at what every run decides by.</param>
    [Theory]
    [InlineData("failure")]
    [InlineData("beside")]
    [InlineData("removed")]
    [InlineData("stopped")]
    [InlineData("every run")]
    public async Task AWorkerBeyondTheCapThatCannotBeRemoved_IsSaid_ARefusalOfTheRunAmongItEndingTheSweep(string raised)
    {
        var full = new IOException("There is not enough space on the disk.");
        var untold = new UntoldPathException("/tree/.m/w3/locked/x", "/tree/.m/w3/locked", "is a directory this process may not look in");
        var removed = new PlaceRemovedException("/runs/r1", "/runs/r1/workers");
        Exception thrown = raised switch
        {
            "failure" => full,
            "beside" => KnownCauses.BesideFailure(full, untold),
            "stopped" => KnownCauses.Together([new OperationCanceledException("stopped", new CancellationToken(canceled: true)), full]),
            "every run" => KnownCauses.InAFileEveryRunDecidesBy(full, why => $"The workers' record could not be written: {why}"),
            _ => removed,
        };
        using var sweep = new Sweep { Workers = 2 };
        sweep.Copies.Listed.AddRange([sweep.Copy(1, CopyOrigin.Made), sweep.Copy(2, CopyOrigin.Made), sweep.Copy(3, CopyOrigin.Made)]);
        sweep.Copies.RemoveThrows = worker => worker == sweep.Worker(3) ? thrown : null;

        LegEntry? entry = null;
        var escaped = await Record.ExceptionAsync(async () => entry = await sweep.RunAsync([DepthType]).WaitAsync(Patience, TestContext.Current.CancellationToken));
        var said = sweep.Harness.StandardOutput.ToString() + sweep.Harness.StandardError;
        var warned = $"native: worker 3, '{sweep.Worker(3)}', is beyond the 2 worker(s) a sweep runs, and could not be removed: ";

        // What escaped the sweep is read as the leg's executor reads it: the refusal of the run it began as.
        var ending = escaped is null ? null : KnownCauses.RefusalBegun(escaped);

        Assert.Empty(sweep.Copies.Removed);

        if (raised == "stopped")
        {
            // The stop the removal began as is no worker left: never said as one, and it ends the sweep as it was raised,
            // before any worker is planned - so no line of the leg is said.
            Assert.Same(thrown, escaped);
            Assert.Equal(HarnessExit.Cancelled, KnownCauses.MeaningAmong(escaped!).ExitCode);
            Assert.Null(entry);
            Assert.DoesNotContain(warned, said, StringComparison.Ordinal);
            Assert.Contains(
                "never lost in the warning; a stop the removal began as, or a defect among what it raised (`KnownCauses.MeaningAmong`: "
                    + "130, 70), is no worker left, and ends the sweep as it ends any.",
                Prose.Document("docs", "architecture.md"),
                StringComparison.Ordinal);
            return;
        }

        Assert.Equal(
            raised switch
            {
                "failure" => (true, true, (int?)null, (string?)null, (string?)null),
                "beside" => (true, false, HarnessExit.Refused, KnownCauses.Refusal(untold).Message, untold.Place),
                "every run" => (false, false, HarnessExit.FileFailed, thrown.Message, null),
                _ => (false, false, HarnessExit.Refused, removed.Message, null),
            },
            (said.Contains(warned + DssHarness.Core.Output.ReportText.Sentence(thrown.Message), StringComparison.Ordinal), entry is not null, ending?.ExitCode, ending?.Message, ending?.Untold?.Place));
    }

    /// <summary>
    /// A removal beyond <c>mutations.workers</c> that began as a failure of a file, with the sweep's own stop met beside it,
    /// is said as a worker left - the one reader of an end reads it by the failure it began as - and the sweep still ends
    /// at its stop: it looks at the stop once the removal is done, so no other worker beyond the cap is removed and none is
    /// planned, the stop escaping as the stop it is. Red where the sweep goes on past the removal without looking at its
    /// stop, removing the next worker.
    /// </summary>
    [Fact]
    public async Task AStopMetBesideAFailedRemovalBeyondTheCap_IsSaidWithTheWorkerLeft_AndEndsTheSweepAtItsNextLook()
    {
        var full = new IOException("There is not enough space on the disk.");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var sweep = new Sweep { Workers = 2 };
        Exception? thrown = null;
        sweep.Copies.Listed.AddRange([sweep.Copy(1, CopyOrigin.Made), sweep.Copy(2, CopyOrigin.Made), sweep.Copy(3, CopyOrigin.Made), sweep.Copy(4, CopyOrigin.Made)]);
        sweep.Copies.RemoveThrows = worker =>
        {
            if (worker != sweep.Worker(3))
            {
                return null;
            }

            stop.Cancel();
            thrown = KnownCauses.Together([full, new OperationCanceledException("stopped", stop.Token)]);
            return thrown;
        };

        LegEntry? entry = null;
        var escaped = await Record.ExceptionAsync(async () => entry = await sweep.RunAsync([DepthType], cancellationToken: stop.Token).WaitAsync(Patience, TestContext.Current.CancellationToken));
        var said = sweep.Harness.StandardOutput.ToString() + sweep.Harness.StandardError;

        // Read by the failure it began as, the removal is a worker left, said whole.
        Assert.Equal(HarnessExit.FileFailed, KnownCauses.MeaningAmong(thrown!).ExitCode);
        Assert.Contains(
            $"native: worker 3, '{sweep.Worker(3)}', is beyond the 2 worker(s) a sweep runs, and could not be removed: "
                + DssHarness.Core.Output.ReportText.Sentence(thrown!.Message),
            said,
            StringComparison.Ordinal);

        // The stop ends the sweep at its look once the removal is done: worker 4 is not removed, no line is said.
        var stopped = Assert.IsType<OperationCanceledException>(escaped);
        Assert.Equal(stop.Token, stopped.CancellationToken);
        Assert.Null(entry);
        Assert.Empty(sweep.Copies.Removed);
        Assert.DoesNotContain(sweep.Worker(4), said, StringComparison.Ordinal);
        Assert.Contains(
            "A stop met beside a failure the removal began as is said with that failure as a worker left, and ends the sweep as "
                + "the sweep looks at its stop once each removal is done, before another worker is removed or any planned.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A worker an earlier sweep left beyond <c>mutations.workers</c> is removed before the sweep plans, so lowering it frees
    /// the room it held - unless a live sweep holds it, no sync made it, or whether a sweep holds it cannot be told - its
    /// claim does not read (<see cref="WorkerLeft.Untold"/>) - or its files could not be counted, which is said and left, the
    /// sweep going on without it. Red where a claim that does not read ends the sweep, and where a worker that could not be
    /// counted is removed.
    /// </summary>
    [Fact]
    public async Task WorkersBeyondTheCap_AreRemoved_UnlessHeldOrSomebodys()
    {
        using var sweep = new Sweep { Workers = 2 };
        sweep.Copies.Listed.AddRange(
        [
            sweep.Copy(1, CopyOrigin.Made),
            sweep.Copy(2, CopyOrigin.Made),
            sweep.Copy(3, CopyOrigin.Made),
            sweep.Copy(4, CopyOrigin.Unmarked),
            sweep.Copy(5, CopyOrigin.Made),
            sweep.Copy(6, CopyOrigin.Made),
            sweep.Copy(7, CopyOrigin.Made) with { Found = new HostCopyFound("uncounted", sweep.Worker(7), CopyOrigin.Made, Unmeasured: new CopyUnmeasured(HarnessExit.FileFailed, "the disk would not say.")) },
        ]);
        sweep.Copies.Held[sweep.Worker(5)] = Copies.Holder;
        sweep.Copies.Untellable[sweep.Worker(6)] = new HarnessException(HarnessExit.Refused, "Its claim file does not read.");

        await sweep.RunAsync([DepthType]);

        var said = sweep.Harness.StandardOutput.ToString() + sweep.Harness.StandardError;

        Assert.Equal([sweep.Worker(3)], sweep.Copies.Removed);
        Assert.Contains($"native: removed worker 3, '{sweep.Worker(3)}', 2 KiB, beyond the 2 worker(s) a sweep runs", said, StringComparison.Ordinal);
        Assert.Contains(
            $"native: worker 4, '{sweep.Worker(4)}', is beyond the 2 worker(s) a sweep runs, and was left where it is: nothing there says the harness made it, so it is yours to remove",
            said,
            StringComparison.Ordinal);
        Assert.Contains($"native: worker 5, '{sweep.Worker(5)}', is beyond the 2 worker(s) a sweep runs, and was left: {Copies.Holder}", said, StringComparison.Ordinal);
        Assert.Contains($"native: worker 6, '{sweep.Worker(6)}', is beyond the 2 worker(s) a sweep runs, and was left: Its claim file does not read.", said, StringComparison.Ordinal);
        Assert.Contains($"native: worker 7, '{sweep.Worker(7)}', is beyond the 2 worker(s) a sweep runs, and was left: what it holds could not be measured: the disk would not say.", said, StringComparison.Ordinal);

        // A claim a dead sweep left on a worker beyond the cap is released, and said, before the worker is removed or kept.
        Assert.Contains(sweep.Worker(3), sweep.Copies.Abandoned);
        Assert.Contains(sweep.Worker(5), sweep.Copies.Abandoned);
        Assert.DoesNotContain(sweep.Worker(4), sweep.Copies.Abandoned);
    }

    /// <summary>
    /// A worker beyond <c>mutations.workers</c> whose removal stops part way lies aside, where no listing of workers finds it:
    /// the next sweep finishes it, frees its room and says so, with nothing of it left - and asides of another variant's
    /// workers stay for that variant's. Over the real copies. Red where a sweep removes only the workers it lists.
    /// </summary>
    [Fact]
    public async Task AWorkerBeyondTheCapWhoseRemovalStoppedPartWay_IsFinishedByTheNextSweep()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var sweep = new Sweep { Workers = 1 };
        var worker = sweep.Worker(3);
        var aside = RemovalAside.Of(worker);
        var others = RemovalAside.Of(MutationWorkers.Of(sweep.Tree, new VariantKey("x86_64", "gcc", "release", null)).PathOf(3));

        await SyncKit.Transport(sweep.Harness).CreateRootAsync(worker, CopyMark.Complete, cancellationToken);
        Directory.CreateDirectory(Path.Combine(worker, "build"));
        File.WriteAllText(Path.Combine(worker, "build", "held.o"), "held open");
        Directory.CreateDirectory(others);

        sweep.Copies.Kept = Real(sweep, new HostCopiesTests.HoldsOpen(sweep.Harness.FileSystem, "build"));
        await sweep.RunAsync([DepthType]).WaitAsync(Patience, cancellationToken);

        Assert.Equal((false, true), (Directory.Exists(worker), Directory.Exists(aside)));
        Assert.Contains(
            $"native: worker 3, '{worker}', is beyond the 1 worker(s) a sweep runs, and could not be removed: '{worker}' could not be removed whole: ",
            sweep.Harness.StandardError.ToString(),
            StringComparison.Ordinal);

        var bytes = sweep.Harness.FileSystem.DirectorySize(aside);

        sweep.Copies.Kept = Real(sweep);
        await sweep.RunAsync([DepthType]).WaitAsync(Patience, cancellationToken);

        Assert.Equal((false, false, true), (Directory.Exists(worker), Directory.Exists(aside), Directory.Exists(others)));
        Assert.Contains(
            $"native: removed '{aside}', {DiskSpace.Size(bytes)}, which a removal of a worker left aside",
            sweep.Harness.StandardOutput.ToString(),
            StringComparison.Ordinal);
        Assert.Contains(
            "what a removal that stopped part way left aside of any worker of the family - which no listing of workers finds - is "
                + $"removed before them, and said (`{nameof(IWorkerCopies)}.{nameof(IWorkerCopies.FinishRemovalsAsync)}`).",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// What a removal left aside that still cannot be removed is said and left, and the sweep goes on: it drives its arms, and
    /// the aside stays for the next. Red where it ends the sweep, or is passed over unsaid.
    /// </summary>
    [Fact]
    public async Task WhatARemovalOfAWorkerLeftAsideThatCannotBeRemoved_IsSaidAndLeft_TheSweepGoingOn()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var sweep = new Sweep { Workers = 1 };
        var aside = RemovalAside.Of(sweep.Worker(3));

        Directory.CreateDirectory(aside);
        sweep.Copies.Kept = Real(sweep, new HostCopiesTests.HoldsOpen(sweep.Harness.FileSystem, Path.GetFileName(aside)));

        var entry = await sweep.RunAsync([DepthType]).WaitAsync(Patience, cancellationToken);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.True(Directory.Exists(aside));
        Assert.Contains(
            $"native: '{aside}' was left: what a removal left aside could not be removed: The process cannot access '{aside}' because it is being used by another process.",
            sweep.Harness.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A place the walk could not see past, met at the second of what removals of a family's workers left aside, refuses the
    /// sweep naming it once the first, which had gone, is said - before any worker is planned or made. Red where what the
    /// removal answered with is read for what went and what was left alone: the sweep goes on past the place.
    /// </summary>
    [Fact]
    public async Task APlaceMetAtTheSecondOfWhatRemovalsOfWorkersLeftAside_RefusesTheSweep_OnceTheFirstIsSaid()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var sweep = new Sweep { Workers = 1 };
        var (first, second) = (RemovalAside.Of(sweep.Worker(3)), RemovalAside.Of(sweep.Worker(4)));

        foreach (var aside in new[] { first, second })
        {
            Directory.CreateDirectory(aside);
            File.WriteAllText(Path.Combine(aside, "held.o"), "held open");
        }

        var bytes = sweep.Harness.FileSystem.DirectorySize(first);
        var disk = new UntoldOn(sweep.Harness.FileSystem, nameof(IFileSystem.DeleteDirectory), second);

        sweep.Copies.Kept = Real(sweep, disk);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => sweep.RunAsync([DepthType]).WaitAsync(Patience, cancellationToken));

        Assert.Equal((HarnessExit.Refused, KnownCauses.Refusal(Assert.Single(disk.Raised)).Message), (refused.ExitCode, refused.Message));
        Assert.Contains(
            $"native: removed '{first}', {DiskSpace.Size(bytes)}, which a removal of a worker left aside",
            sweep.Harness.StandardOutput.ToString(),
            StringComparison.Ordinal);
        Assert.Equal((false, true), (Directory.Exists(first), Directory.Exists(second)));
        Assert.Empty(sweep.Copies.Synced);
    }

    /// <summary>
    /// Where the disk will not say what removals of a family's workers left aside, the sweep warns of it and goes on: it drives
    /// its arms, and what was left aside stays for the next. Red where that listing's failure ends the sweep.
    /// </summary>
    [Fact]
    public async Task WhatRemovalsOfWorkersLeftAsideThatCannotBeListed_IsWarnedOf_TheSweepGoingOn()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var sweep = new Sweep { Workers = 1 };
        var aside = RemovalAside.Of(sweep.Worker(3));

        Directory.CreateDirectory(aside);

        // Once: the sweep lists its workers in the same directory after it.
        sweep.Copies.Kept = Real(sweep, new CannotList(sweep.Harness.FileSystem, Path.GetDirectoryName(aside)!, denied: true) { Times = 1 });

        var entry = await sweep.RunAsync([DepthType]).WaitAsync(Patience, cancellationToken);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.True(Directory.Exists(aside));
        Assert.Contains(
            "native: what removals of its workers left aside, and could not be removed: the disk would not say.",
            sweep.Harness.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A worker beyond <c>mutations.workers</c> kept by its own run lock - a run works in it, or that lock does not read - is
    /// that worker's own fact, whatever its code: said and left whole, the next worker beyond removed and the sweep going on,
    /// as one a sweep's claim keeps is. Over the real copies. Red where the refusal, 13, ends the sweep and the run.
    /// </summary>
    /// <param name="held">Whether a run holds it; otherwise its lock does not read.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWorkerBeyondTheCapItsOwnRunLockKeeps_IsSaidAndLeft_TheSweepGoingOn(bool held)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var sweep = new Sweep { Workers = 1 };
        var (kept, free) = (sweep.Worker(3), sweep.Worker(4));
        var own = new HarnessLayout(kept, kept);

        await SyncKit.Transport(sweep.Harness).CreateRootAsync(kept, CopyMark.Complete, cancellationToken);
        await SyncKit.Transport(sweep.Harness).CreateRootAsync(free, CopyMark.Complete, cancellationToken);

        await using var run = held
            ? await sweep.Harness.RunLock.AcquireAsync(own, DssHarness.Core.Legs.LegCopies.Whole(kept, "build"), cancellationToken)
            : null;

        if (!held)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(own.LockFile)!);
            File.WriteAllText(own.LockFile, "not json");
        }

        var why = held
            ? DssHarness.Core.Legs.LegCopies.SaidHeld(DssHarness.Core.Legs.LegCopies.HeldInIt(sweep.Harness.RunLock, kept)!)
            : Assert.Throws<HarnessException>(() => DssHarness.Core.Legs.LegCopies.HeldInIt(sweep.Harness.RunLock, kept)).Message;

        sweep.Copies.Kept = Real(sweep);

        var entry = await sweep.RunAsync([DepthType]).WaitAsync(Patience, cancellationToken);

        Assert.Equal((LegVerdict.Passed, true, false), (entry.Verdict, Directory.Exists(kept), Directory.Exists(free)));
        Assert.Contains(
            $"native: worker 3, '{kept}', is beyond the 1 worker(s) a sweep runs, and was left: {DssHarness.Core.Output.ReportText.Sentence(why)}",
            sweep.Harness.StandardError.ToString(),
            StringComparison.Ordinal);
        Assert.Contains($"native: removed worker 4, '{free}', ", sweep.Harness.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>The workers' real copies of <paramref name="sweep"/>'s tree, kept on <paramref name="disk"/>, or on this machine's.</summary>
    private static WorkerCopies Real(Sweep sweep, IFileSystem? disk = null)
        => new(
            SyncKit.Service(sweep.Harness),
            SyncKit.Transport(sweep.Harness, disk),
            disk ?? sweep.Harness.FileSystem,
            sweep.Harness.Output,
            sweep.Harness.Identity,
            MutationService.CommandName);

    /// <summary>
    /// A sweep in a WSL distribution runs as many workers as a sweep anywhere: as many as it has arms and
    /// <c>mutations.workers</c> allows, where its room holds them - its own room measured, never one worker of the code's
    /// own - whether the host is told by the machine that dispatched the leg or seen where the sweep runs, as on an ssh
    /// host or where it was asked for.
    /// </summary>
    [Theory]
    [InlineData("wsl", true, 3)]
    [InlineData("wsl", false, 3)]
    [InlineData("ssh", true, 3)]
    [InlineData("local", true, 3)]
    public async Task ASweepInAWslDistribution_RunsAsManyWorkersAsAnywhere(string dispatchedTo, bool seenWhereItRuns, int workers)
    {
        var named = dispatchedTo switch
        {
            "wsl" => HostId.Wsl("Example-Linux"),
            "ssh" => HostId.Ssh("example-pi"),
            _ => HostId.Local,
        };

        // Where it runs, its host is this one and only its name says where it was sent; to the machine that sent it, the
        // host is the one it was sent to.
        using var sweep = seenWhereItRuns
            ? new Sweep { Workers = 4, Host = HostId.Local, Named = named }
            : new Sweep { Workers = 4, Host = named };

        var entry = await sweep.RunAsync([ChargeBound, DepthType, ChargeFloor]);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.Equal(Enumerable.Range(1, workers).Select(sweep.Worker), sweep.Copies.Synced.Select(sync => sync.Worker).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// An arm with a coupled site mutates both files before its build - either alone would be another mutation - asks
    /// what depends on either, and puts both back as the tree held them, each dated behind no build. A coupled site that
    /// cannot be put back poisons the arm, naming it, while the arm's own site is put back all the same.
    /// </summary>
    [Fact]
    public async Task AnArmWithACoupledSite_MutatesWitnessesAndPutsBackEverySite()
    {
        var coupled = ChargeBound with
        {
            Id = "charge-coupled",
            Line = 9,
            Coupled = [new MutationSite("src/budget.hpp", "texts/depth.control-before", "texts/depth.control-after", 10)],
        };

        using var sweep = new Sweep { Workers = 1 };
        (string Own, string Coupled)? built = null;

        sweep.Builder.Before = (request, _) =>
        {
            if (request.Leg == "native/arms/charge-coupled")
            {
                built = (File.ReadAllText(Path.Combine(request.TreeRoot, "src", "fixture.cpp")), File.ReadAllText(Path.Combine(request.TreeRoot, "src", "budget.hpp")));
            }

            return Task.CompletedTask;
        };

        var entry = await sweep.RunAsync([coupled]);

        Assert.Equal(
            (LegVerdict.Passed, "ran 3 case(s), 1 red as declared, and said its diagnostic"),
            (Assert.Single(entry.Arms).Verdict, entry.Arms[0].Detail));
        Assert.Equal(
            ("bool within(int c, int b) { return c < b; }\nbool positive(int c) { return c > 0; }\n", "constexpr int depth = 4;\n"),
            built);
        Assert.Contains(
            sweep.Builder.Graph.AskedOfSites,
            sites => sites.Select(Path.GetFileName).Order(StringComparer.Ordinal).SequenceEqual(["budget.hpp", "fixture.cpp"]));
        Assert.Empty(sweep.Builder.DatedAhead);
        sweep.AssertEverySiteAsTheTreeHoldsIt();

        using var lost = new Sweep { Workers = 1 };
        lost.Sites = site => new FailingRestore(site, "budget.hpp", TreeFiles["src/budget.hpp"]);

        var poisoned = await lost.RunAsync([coupled]);

        Assert.Equal(
            (LegVerdict.Poisoned,
                "a site could not be put back as it was, so its worker drives no other arm: writing 'src/budget.hpp' back failed: the disk went away; "
                + "'src/budget.hpp' does not hold what the tree held when the sweep read it"),
            (Assert.Single(poisoned.Arms).Verdict, poisoned.Arms[0].Detail));
        Assert.Equal(TreeFiles["src/fixture.cpp"], File.ReadAllText(Path.Combine(lost.Worker(1), "src", "fixture.cpp")));
        Assert.Equal("constexpr int depth = 4;\n", File.ReadAllText(Path.Combine(lost.Worker(1), "src", "budget.hpp")));
    }

    /// <summary>
    /// An arm with a further site in a file it already mutates makes every replacement as one edit of that file before
    /// its build - each text found in the file as the tree holds it, either alone another mutation - writes the file
    /// once, asks what depends on it once, and puts it back whole, as the tree held it.
    /// </summary>
    [Fact]
    public async Task AnArmWithAFurtherSiteInOneFile_MakesEveryReplacementAsOneEdit_AndPutsTheFileBackWhole()
    {
        var twofold = ChargeBound with
        {
            Id = "charge-twofold",
            Line = 9,
            Own = ChargeBound.Own with { Line = 9, Further = [new SiteText("texts/floor.before", "texts/floor.after", 10)] },

            // What the two replacements redden between them: the run reads the source as the build found it.
            Reds = ["Fixture.Charge", "Fixture.Floor"],
        };

        using var sweep = new Sweep { Workers = 1 };
        RecordingWrites writes = null!;
        sweep.Sites = site => writes = new RecordingWrites(site);
        string? built = null;

        sweep.Builder.Before = (request, _) =>
        {
            if (request.Leg == "native/arms/charge-twofold")
            {
                built = File.ReadAllText(Path.Combine(request.TreeRoot, "src", "fixture.cpp"));
            }

            return Task.CompletedTask;
        };

        var entry = await sweep.RunAsync([twofold]);

        Assert.Equal(
            (LegVerdict.Passed, "ran 3 case(s), 2 red as declared, and said its diagnostic"),
            (Assert.Single(entry.Arms).Verdict, entry.Arms[0].Detail));
        Assert.Equal("bool within(int c, int b) { return c < b; }\nbool positive(int c) { return c >= 0; }\n", built);

        // Once mutated and once put back: one file, however many of its texts the arm replaces.
        Assert.Equal(["fixture.cpp", "fixture.cpp"], writes.Written.Select(Path.GetFileName));
        Assert.Contains(sweep.Builder.Graph.AskedOfSites, sites => sites.Select(Path.GetFileName).SequenceEqual(["fixture.cpp"]));
        Assert.Empty(sweep.Builder.DatedAhead);
        sweep.AssertEverySiteAsTheTreeHoldsIt();
    }

    /// <summary>
    /// A further text of a file is held as the arm's first is, before anything of the arm is built or written: one not in
    /// the file exactly once says how often it occurs; one replaced by itself says so; and two that overlap in the
    /// worker's copy - one within the other - say which, since replaced together they share no byte.
    /// </summary>
    [Fact]
    public async Task AFurtherTextOfAFile_IsHeldAsTheFirstIs_AndTwoThatOverlapAreViolated()
    {
        using var sweep = new Sweep { Workers = 1 };
        RecordingWrites writes = null!;
        sweep.Sites = site => writes = new RecordingWrites(site);

        MutationArm With(string id, int line, string before, string after)
            => ChargeBound with { Id = id, Line = line, Own = ChargeBound.Own with { Line = line, Further = [new SiteText(before, after, line + 1)] } };

        var entry = await sweep.RunAsync(
        [
            With("further-twice", 1, "texts/twice.before", "texts/floor.after"),
            With("further-same", 4, "texts/floor.before", "texts/floor.before"),
            With("further-within", 7, "texts/charge.same", "texts/floor.after"),
        ]);

        Assert.Equal(
            [
                (LegVerdict.Violated, "the text in 'texts/twice.before' stands twice in 'src/fixture.cpp', not once"),
                (LegVerdict.Violated, "the text in 'texts/floor.before' is the text in 'texts/floor.before', so replacing one with the other changes nothing in 'src/fixture.cpp'"),
                (LegVerdict.Violated, "the text in 'texts/charge.same' overlaps the text in 'texts/charge.before' in 'src/fixture.cpp', where the texts of one file are replaced together and no two share a byte of it"),
            ],
            entry.Arms.Select(arm => (arm.Verdict, arm.Detail)));
        Assert.DoesNotContain(sweep.Builder.Builds, build => build.Leg.Contains("/arms/", StringComparison.Ordinal));
        Assert.Empty(writes.Written);
    }

    /// <summary>
    /// Each unit the sweep asks its machine to take is given back: a worker's once the worker is made, with the room its
    /// making claimed, so nothing it then drives is counted beside it; and an arm's once its site is back as it was,
    /// never before. With as many slots as workers, a unit kept would leave an arm waiting on its own sweep.
    /// </summary>
    [Fact]
    public async Task EachUnit_IsGivenBack_WorkersOnceMade_ArmsOnceTheirSiteIsBack()
    {
        using var state = new TempDirectory();
        var record = state.Combine("admission.json");
        var admission = AdmissionKit.Admission(new HarnessFactory(), record, new ScriptedGauge(10), new ManualClock());
        var rule = AdmissionKit.Rule(heavyLegs: 2);
        var whileMade = new ConcurrentQueue<(string Build, string[] Held, string[] Claimed)>();
        var whileDriven = new ConcurrentQueue<(string Build, string Worker, string[] Held, string[] Claimed)>();
        var whilePutBack = new ConcurrentQueue<(string Site, string[] Held)>();

        // Read as the sweep's own units write them, so under each record's own step.
        string[] Held() => [.. AdmissionKit.ReadWhileAsked(record).Slots.Select(entry => entry.Leg)];
        string[] Claimed() => [.. AdmissionKit.ReadWhileAsked(record).Claims.Select(claim => claim.Holder.Leg)];

        using var sweep = new Sweep
        {
            Workers = 2,
            AdmitAsync = async (unit, token) => await admission.AdmitAsync(
                new AdmissionRequest(rule, "run-1", MutationService.CommandName, $"{LegName}/{unit.Unit}", "local", "/src/tree", Variant.DirectoryName, _ => { }, unit.Room)
                {
                    Settle = unit.Settle,
                },
                token),
        };
        sweep.Sites = site => new WhenPutBack(
            site,
            site => whilePutBack.Enqueue((site, Held())),
            ("fixture.cpp", TreeFiles["src/fixture.cpp"]),
            ("budget.hpp", TreeFiles["src/budget.hpp"]));
        sweep.Builder.Before = (request, _) =>
        {
            if (request.Leg.StartsWith("native/workers/", StringComparison.Ordinal))
            {
                whileMade.Enqueue((request.Leg, Held(), Claimed()));
            }
            else
            {
                whileDriven.Enqueue((request.Leg, request.TreeRoot, Held(), Claimed()));
            }

            return Task.CompletedTask;
        };

        var entry = await sweep.RunAsync([ChargeBound, DepthType]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, "2 arm(s): 2 passed"), (entry.Verdict, entry.Detail));

        // While a worker is made, its unit is held, with the room its copy claims.
        Assert.Equal(["native/workers/1", "native/workers/2"], whileMade.Select(seen => seen.Build).Order(StringComparer.Ordinal));
        Assert.All(whileMade, seen =>
        {
            var unit = $"native/worker-{seen.Build[^1]}";

            Assert.Contains(unit, seen.Held);
            Assert.Contains(unit, seen.Claimed);
        });

        // Once it is made, whatever is built in it is built with that unit given back, and its room with it; and an
        // arm's own build is built under the arm's unit.
        Assert.Contains(whileDriven, seen => seen.Build == "native/arms/charge-bound");
        Assert.Contains(whileDriven, seen => seen.Build == "native/arms/depth-type/control");
        Assert.All(whileDriven, seen =>
        {
            var unit = $"native/worker-{(seen.Worker == sweep.Worker(1) ? 1 : 2)}";

            Assert.DoesNotContain(unit, seen.Held);
            Assert.DoesNotContain(unit, seen.Claimed);

            if (seen.Build.StartsWith("native/arms/", StringComparison.Ordinal))
            {
                Assert.Contains($"native/{seen.Build["native/arms/".Length..].Split('/')[0]}", seen.Held);
            }
        });

        // An arm's unit is still held as its site is put back, and no unit once the sweep is done.
        Assert.Equal(["budget.hpp", "fixture.cpp"], whilePutBack.Select(seen => seen.Site).Order(StringComparer.Ordinal));
        Assert.All(whilePutBack, seen => Assert.Contains(seen.Site == "fixture.cpp" ? "native/charge-bound" : "native/depth-type", seen.Held));
        Assert.Empty(AdmissionKit.Read(record));
        Assert.Empty(AdmissionKit.ReadClaims(record));
    }

    /// <summary>
    /// Two workers that reach one binary's arms together share its one pristine control: built and run once, in
    /// whichever worker asked first - never once to each, which would write one record directory over the other.
    /// </summary>
    [Fact]
    public async Task TwoWorkers_ShareOneControlOfTheirBinary()
    {
        var together = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = 0;

        using var sweep = new Sweep
        {
            Workers = 2,
            AdmitAsync = async (unit, token) =>
            {
                // Each arm's unit is answered only once both have asked, so both workers reach the control at once.
                if (!unit.Unit.StartsWith("worker-", StringComparison.Ordinal))
                {
                    if (Interlocked.Increment(ref asked) == 2)
                    {
                        together.SetResult();
                    }

                    await together.Task.WaitAsync(token);
                }

                return null;
            },
        };

        // The control's build takes long enough to start that the second worker asks for it while the first still does.
        sweep.Builder.Before = (request, _) =>
        {
            if (request.Leg == "native/controls/fixture_tests")
            {
                Thread.Sleep(TimeSpan.FromMilliseconds(300));
            }

            return Task.CompletedTask;
        };

        var entry = await sweep.RunAsync([ChargeBound, ChargeFloor]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, "2 arm(s): 2 passed"), (entry.Verdict, entry.Detail));
        Assert.Equal([1, 2], entry.Arms.Select(arm => arm.Worker!.Value).Order());
        Assert.Single(sweep.Builder.Builds, build => build.Leg == "native/controls/fixture_tests");
        Assert.Single(sweep.Tests.Runs, run => run.Bound is null);
    }

    /// <summary>
    /// A site put back is dated forward as its mutation was: past the clock as the build of its mutation started, by the
    /// granularity its file system dates files at, so the next build in that worker sees it changed and rebuilds what the mutation built -
    /// never left dated as the write itself dated it, which a clock that stepped back puts before the mutated object.
    /// </summary>
    [Fact]
    public async Task ASitePutBack_IsDatedForward_SoTheNextBuildRebuildsWhatItsMutationBuilt()
    {
        using var sweep = new Sweep { Workers = 1 };
        var dates = new RecordingDates(sweep.Harness.FileSystem);
        var started = new ConcurrentDictionary<string, DateTime>(StringComparer.Ordinal);

        sweep.SiteFiles = dates;
        sweep.Builder.Before = (request, _) =>
        {
            started[request.Leg] = sweep.Now;
            return Task.CompletedTask;
        };

        var entry = await sweep.RunAsync([ChargeBound, ChargeFloor]);

        Assert.Equal((LegVerdict.Passed, "2 arm(s): 2 passed"), (entry.Verdict, entry.Detail));

        var site = Path.Combine(sweep.Worker(1), "src", "fixture.cpp");
        var dated = dates.Dated.Where(write => write.Path == site).ToList();

        // Mutated and put back, once to each arm: each write dated, and each putting back past its mutation's build.
        Assert.Equal([false, true, false, true], dated.Select(write => write.Text == TreeFiles["src/fixture.cpp"]));
        Assert.True(dated[1].Stamp > dated[0].Stamp, $"{dated[1].Stamp:O} is not past {dated[0].Stamp:O}");
        Assert.True(dated[3].Stamp > dated[2].Stamp, $"{dated[3].Stamp:O} is not past {dated[2].Stamp:O}");
        Assert.True(dated[1].Stamp > started["native/arms/charge-bound"], "the first arm's site was put back dated behind its build");
        Assert.True(dated[3].Stamp > started["native/arms/charge-floor"], "the second arm's site was put back dated behind its build");
    }

    /// <summary>
    /// A unit the machine took is given back whatever ends what it was taken for: a worker whose copy or whose build
    /// fails, an arm stopped for its binary's control, and an arm whose driving ends in a failure nobody named - none
    /// keeps its slot, or the room it claimed, once the sweep is done.
    /// </summary>
    [Theory]
    [InlineData("copy")]
    [InlineData("build")]
    [InlineData("control")]
    [InlineData("arm")]
    public async Task AUnit_IsGivenBack_WhateverEndsWhatItWasTakenFor(string ended)
    {
        using var state = new TempDirectory();
        var record = state.Combine("admission.json");
        var admission = AdmissionKit.Admission(new HarnessFactory(), record, new ScriptedGauge(10), new ManualClock());
        var rule = AdmissionKit.Rule(heavyLegs: 2);
        var taken = new ConcurrentQueue<string>();

        using var sweep = new Sweep
        {
            Workers = 2,
            Hold = ended == "arm"
                ? (arm, reached) => arm == "charge-bound" ? throw new InvalidOperationException("its verdict could not be held") : reached
                : null,
            AdmitAsync = async (unit, token) =>
            {
                var admitted = await admission.AdmitAsync(
                    new AdmissionRequest(rule, "run-1", MutationService.CommandName, $"{LegName}/{unit.Unit}", "local", "/src/tree", Variant.DirectoryName, _ => { }, unit.Room)
                    {
                        Settle = unit.Settle,
                    },
                    token);

                taken.Enqueue(unit.Unit);

                return admitted;
            },
        };

        switch (ended)
        {
            case "copy":
                sweep.Copies.SyncFails = worker => worker == sweep.Worker(2) ? new IOException("There is not enough space on the disk.") : null;
                break;
            case "build":
                sweep.Builder.Answer = request => request.Leg == "native/workers/2" ? ReachedVerdict.Of(LegVerdict.Failed, "exited 2") : null;
                break;
            case "control":
                sweep.Tests.Answer = request => request.Bound is null ? Tests.Ran(["Fixture.Depth"]) : Tests.Judged(request);
                break;
        }

        var entry = await sweep.RunAsync([ChargeBound, ChargeFloor]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(
            ended switch
            {
                "control" => new[] { LegVerdict.Stopped, LegVerdict.Stopped },
                "arm" => new[] { LegVerdict.Poisoned, LegVerdict.Passed },
                _ => new[] { LegVerdict.Passed, LegVerdict.Passed },
            },
            entry.Arms.Select(arm => arm.Verdict));

        // Each was taken - a worker's with the room its copy claims - and none is held once the sweep is done.
        Assert.Contains("worker-2", taken);
        Assert.Contains("charge-bound", taken);
        Assert.Empty(AdmissionKit.Read(record));
        Assert.Empty(AdmissionKit.ReadClaims(record));
    }

    /// <summary>
    /// A worker whose own unit of admission cannot even be asked for - the record of the machine's slots gone - is
    /// retired alone, saying what was raised, as one whose copy fails is: the other worker drives every arm.
    /// </summary>
    [Fact]
    public async Task AWorkerWhoseOwnAdmissionFails_IsRetiredAlone_AndTheOtherDrivesEveryArm()
    {
        using var sweep = new Sweep
        {
            Admit = unit => unit.Unit == "worker-2" ? throw new InvalidOperationException("the record of the machine's slots vanished") : (Admission?)null,
        };

        var entry = await sweep.RunAsync([ChargeBound, DepthType]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(
            (LegVerdict.Passed, "2 arm(s): 2 passed; worker 2: it could not be made, InvalidOperationException: the record of the machine's slots vanished, so it drove no arm"),
            (entry.Verdict, entry.Detail));
        Assert.All(entry.Arms, arm => Assert.Equal((LegVerdict.Passed, 1), (arm.Verdict, arm.Worker)));
        Assert.Equal([sweep.Worker(1)], sweep.Copies.Synced.Select(sync => sync.Worker));
        Assert.Equal([sweep.Worker(1), sweep.Worker(2)], sweep.Copies.Released.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Where two workers each end the sweep, the first is the sweep's: a worker refusing the run only once another's
    /// refusal has stopped it is not said in the first one's place.
    /// </summary>
    [Fact]
    public async Task OfTwoWorkersEndingTheSweep_TheFirstIsTheSweeps()
    {
        using var sweep = new Sweep();

        // Worker 1 refuses the run as it claims its copy. Worker 2 refuses it too, as it is built - but only once the
        // sweep has been stopped, which the first refusal does.
        sweep.Copies.ClaimThrows = worker => worker == sweep.Worker(1) ? new HarnessException(HarnessExit.Refused, "worker 1's claim file cannot be written") : null;
        sweep.Builder.Before = async (request, token) =>
        {
            if (request.Leg != "native/workers/2")
            {
                return;
            }

            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            catch (OperationCanceledException)
            {
                // Stopped by the first: now the second ends it too.
            }

            throw new HarnessException(HarnessExit.ConfigInvalid, "a setting is wrong");
        };

        var entry = await sweep.RunAsync([ChargeBound, DepthType]).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal((HarnessExit.Refused, "worker 1's claim file cannot be written"), (entry.EndsTheRun?.ExitCode, entry.EndsTheRun?.Message));
        Assert.All(entry.Arms, arm => Assert.Equal((LegVerdict.Stopped, StoppedUndriven), (arm.Verdict, arm.Detail)));
    }

    /// <summary>
    /// A mutation that cannot be written - the disk full under it - leaves a site holding part of it: so the site counts
    /// as written from before the write, and is put back and checked as one that was. The arm ends in the failure,
    /// file-failed in the disk's words, and its worker's copy is as the tree holds it.
    /// </summary>
    [Fact]
    public async Task AMutationThatCannotBeWritten_IsPutBackAsOneThatWas()
    {
        using var sweep = new Sweep { Workers = 1 };
        RecordingWrites writes = null!;
        sweep.Sites = site => writes = new RecordingWrites(new FailingMutation(site, "fixture.cpp", TreeFiles["src/fixture.cpp"]));

        var entry = await sweep.RunAsync([ChargeBound]);

        Assert.Equal(
            (LegVerdict.FileFailed, "the disk is full."),
            (entry.Arms[0].Verdict, entry.Arms[0].Detail));

        // The write that failed, and the one that put the site back.
        Assert.Equal(2, writes.Written.Count(path => Path.GetFileName(path) == "fixture.cpp"));
        sweep.AssertEverySiteAsTheTreeHoldsIt();
    }

    /// <summary>
    /// A worker's copy is the tree and every dependency's sources it is given, counted together, and its paths are
    /// reckoned by the longest among them all - one of them holding no file adds nothing and reckons none.
    /// </summary>
    [Fact]
    public async Task AWorkerGivenSeveralDependencies_CountsThemAll_AndIsReckonedByTheLongest()
    {
        using var sweep = new Sweep { Workers = 1, Worktrees = new WorktreeSettings { PathBudgetReserve = 100, PathBudgetMargin = 7, PathLimit = 4000 } };
        var json = Path.Combine(sweep.Tree, "..", "json");
        var fmt = Path.Combine(sweep.Tree, "..", "fmt");
        var empty = Path.Combine(sweep.Tree, "..", "empty");
        var deep = "include/" + new string('d', 300) + ".hpp";

        // Each read as its own: a long path in the first, a short one in the second, and nothing at all in the third.
        sweep.Fetched = new FetchedSet([new FetchedSource("JSON", json), new FetchedSource("FMT", fmt), new FetchedSource("EMPTY", empty)], Every: true);
        sweep.Copies.FetchedFiles = directory =>
            directory == json ? [(deep, 700L)]
            : directory == fmt ? [("fmt.cc", 300L)]
            : [];

        var entry = await sweep.RunAsync([DepthType]);

        Assert.Equal((LegVerdict.Passed, "1 arm(s): 1 passed"), (entry.Verdict, entry.Detail));
        Assert.Equal([json, fmt, empty], sweep.Copies.FetchedRead);

        // The room its making claims: the tree, and 700 + 300 of dependency sources, none left out or counted twice.
        Assert.Equal(TreeFiles.Values.Sum(text => (long)text.Length) + 1000, sweep.Admissions.Single(unit => unit.Unit == "worker-1").Room!.Bytes);

        // Reckoned by the longest path among every dependency's, below the worker: the first one's.
        var below = FetchedSources.KeptIn(sweep.Worker(1), "JSON").Length - sweep.Worker(1).Length + 1 + deep.Length;

        sweep.Budget.Received().Check(sweep.Worker(1), below, 7, 4000);
    }

    /// <summary>
    /// A sweep stopped while it reads a dependency's sources stops there, before any worker is claimed; and one stopped
    /// while a worker is given them stops that worker before it builds. Both are asked with the token a stop cancels.
    /// </summary>
    [Fact]
    public async Task ASweepStoppedOverDependencySources_StopsThere()
    {
        using var reading = new Sweep { Workers = 1 };
        using var stopReading = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        reading.Fetched = new FetchedSet([new FetchedSource("JSON", Path.Combine(reading.Tree, "..", "json"))], Every: true);
        reading.Copies.WhileFetchedRead = async (_, token) =>
        {
            await stopReading.CancelAsync();
            token.ThrowIfCancellationRequested();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading.RunAsync([DepthType], cancellationToken: stopReading.Token));
        Assert.Empty(reading.Copies.Claimed);

        using var giving = new Sweep { Workers = 1 };
        using var stopGiving = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        giving.Fetched = new FetchedSet([new FetchedSource("JSON", Path.Combine(giving.Tree, "..", "json"))], Every: true);
        giving.Copies.WhileFetchedGiven = async (_, token) =>
        {
            await stopGiving.CancelAsync();
            token.ThrowIfCancellationRequested();
        };

        var entry = await giving.RunAsync([DepthType], cancellationToken: stopGiving.Token);

        Assert.Equal((LegVerdict.Stopped, "1 arm(s): 1 stopped"), (entry.Verdict, entry.Detail));
        Assert.Empty(giving.Builder.Builds);
    }

    /// <summary>
    /// Everything a sweep is given: its tree, the doubles of what touches a build, and how the leg is placed - each double
    /// recording what it was asked.
    /// </summary>
    private sealed class Sweep : IDisposable
    {
        private readonly TempDirectory _temp = new();
        private readonly JumpingClock _clock = new();

        /// <summary>Where the tree holds each file its reading names, by the reading's spelling of it (<see cref="ReadingSpells"/>).</summary>
        private readonly Dictionary<string, string> _held = new(StringComparer.Ordinal);

        public Sweep()
        {
            foreach (var (path, text) in TreeFiles)
            {
                _temp.WriteFile(Path.Combine("tree", path), text);
            }

            Copies = new Copies(Tree, spelt => _held[spelt]);
            Builder = new Builder(() => _clock.GetUtcNow().UtcDateTime);
            Budget.Check(default!, default, default, default).ReturnsForAnyArgs(PathBudgetResult.Unbounded());
        }

        public HarnessFactory Harness { get; } = new();

        public string Tree => _temp.Combine("tree");

        public string RunDirectory => _temp.Combine("runs", "r1");

        public Copies Copies { get; }

        public Builder Builder { get; }

        public Tests Tests { get; } = new();

        /// <summary>What each red control's asking of ctest is answered with; nothing, unless a test says.</summary>
        public Ctests Ctests { get; } = new();

        public IPathBudget Budget { get; set; } = Substitute.For<IPathBudget>();

        /// <summary>What the sites are read and written through, where not the real file system.</summary>
        public IFileSystem? SiteFiles { get; set; }

        /// <summary>
        /// What the runner reads, dates, writes and waits the worker's sites through, where not the real ones: given the
        /// real <see cref="WorkerSite"/>, answering every question as it does save what the double stands for.
        /// </summary>
        public Func<WorkerSite, IWorkerSite>? Sites { get; set; }

        /// <summary>What the runner measures room and writes records through, where not the real file system.</summary>
        public IFileSystem? Files { get; set; }

        public int Workers { get; init; } = 2;

        /// <summary>The variant the leg builds: the native debug build, unless a test says another.</summary>
        public VariantKey LegVariant { get; init; } = Variant;

        public long? ExpectedBuildBytes { get; init; }

        public LockForce Force { get; init; }

        public HostId Host { get; init; } = HostId.Local;

        /// <summary>The host as the machine that dispatched the leg names it, where that is not the host it runs on.</summary>
        public HostId? Named { get; init; }

        /// <summary>The room the leg's builds leave free, where its machine keeps any.</summary>
        public RoomFloor? Floor { get; init; }

        /// <summary>The directories the leg's host found its programs in.</summary>
        public IReadOnlyList<string> ProgramDirectories { get; init; } = [];

        /// <summary>What the configuration gives every phase unless it says otherwise.</summary>
        public HarnessDefaults Defaults { get; init; } = new();

        /// <summary>What the sweep's clock says now.</summary>
        public DateTime Now => _clock.GetUtcNow().UtcDateTime;

        public WorktreeSettings Worktrees { get; init; } = new();

        public TestConfig? Test { get; init; }

        public int? PathReserve { get; init; }

        public Func<string, ReachedVerdict, ReachedVerdict>? Hold { get; init; }

        /// <summary>Whether every worker reads what each arm is judged on and the sweep compares them, as a self-test's does.</summary>
        public bool ComparesKeys { get; init; }

        /// <summary>Where each arm's verdict is kept as it ends, where a test gives one.</summary>
        public IArmRecordSink? Sink { get; set; }

        /// <summary>What the record holds of the arms the sweep weighs, where it sweeps only what is pending.</summary>
        public RecordedArms? Recorded { get; set; }

        /// <summary>The developer environment the leg's toolchain names, as it was set up, where a test gives one.</summary>
        public DeveloperEnvironmentFact? DeveloperEnvironment { get; set; }

        /// <summary>The record of verdicts kept in the tree's harness directory, as a sweep typed there keeps it.</summary>
        public ArmVerdictRecord Record => new(Harness.FileSystem, new HarnessLayout(Tree, Tree));

        /// <summary>A sink that keeps each verdict in <see cref="Record"/>, as a sweep on this machine does.</summary>
        public RecordSink Recording() => new(Record, LegName, Harness.Output, MutationService.CommandName);

        /// <summary>What <see cref="Record"/> holds of <paramref name="arms"/>, as a sweep under <c>--pending</c> is given it.</summary>
        public RecordedArms RecordedOf(params MutationArm[] arms) => Record.ArmsOf(LegName, arms.Select(arm => arm.Id));

        /// <summary>What a line calls the tree swept.</summary>
        public string SweptIn { get; init; } = RepositoryTree.MainCheckout;

        /// <summary>The run the sweep was last run under.</summary>
        public RunId? Run { get; private set; }

        public EnvironmentVariables HostEnv { get; } = new();

        public Func<UnitAdmission, Admission?> Admit { get; init; } = _ => null;

        /// <summary>How the machine answers each unit asking to be taken, where it answers only after a while; otherwise <see cref="Admit"/> answers.</summary>
        public Func<UnitAdmission, CancellationToken, Task<Admission?>>? AdmitAsync { get; init; }

        public ConcurrentQueue<UnitAdmission> Admissions { get; } = new();

        /// <summary>Each line of progress the sweep said of its leg, in the order said.</summary>
        public ConcurrentQueue<string> Said { get; } = new();

        /// <summary>Files of the tree beyond those every sweep's tree holds, by path, with what each holds; none unless a test says.</summary>
        public Dictionary<string, string> More { get; } = new(StringComparer.Ordinal);

        /// <summary>What each runner's runs read at run time, as <c>mutations.runReads</c> names it; nothing unless a test says.</summary>
        public Dictionary<string, List<string>>? RunReads { get; init; }

        /// <summary>
        /// How the tree's one reading spells each file of the tree, given as written - <see langword="null"/> leaving it
        /// out of the reading - where a test says; otherwise as written.
        /// </summary>
        public Func<string, string?> ReadingSpells { get; init; } = path => path;

        /// <summary>The dependency sources the leg's own build fetched; none unless a test says.</summary>
        public FetchedSet Fetched { get; set; } = FetchedSet.None;

        /// <summary>The cache variables the leg's project sets itself.</summary>
        public Dictionary<string, string> CacheVars { get; } = new(StringComparer.Ordinal);

        public Source? Reader { get; private set; }

        public SyncSource? Reading => Reader?.Reading;

        /// <summary>The family the sweep keeps its workers in: the variant's own beside the tree, unless a test says another.</summary>
        public WorkerFamily Family { get => field ?? MutationWorkers.Of(Tree, LegVariant); set; }

        public string Worker(int number) => Family.PathOf(number);

        /// <summary>The directory worker <paramref name="number"/> builds in.</summary>
        public string WorkerBuild(int number) => Family.BuildDirectoryOf(number);

        public string Records(string arm) => Path.Combine(RunDirectory, LegName, MutationRecords.ArmsDirectory, arm);

        /// <summary>Where the run keeps the control of <paramref name="runner"/>'s records.</summary>
        public string Controls(string runner) => Path.Combine(RunDirectory, LegName, MutationRecords.ControlsDirectory, runner);

        /// <summary>The log of the control of <paramref name="runner"/>'s run, as each arm it stops names it.</summary>
        public string ControlLog(string runner) => PhaseLogs.In(Controls(runner), ArmTestRunner.PhaseName);

        /// <summary>Worker <paramref name="number"/> as a listing finds it, holding 2 KiB, its marker saying <paramref name="origin"/>.</summary>
        public WorkerCopy Copy(int number, CopyOrigin origin)
            => new(Family, number, new HostCopyFound($"{Family.Name}-{number}", Worker(number), origin, 2048));

        public async Task<LegEntry> RunAsync(IReadOnlyList<MutationArm> driven, IReadOnlyList<UnselectedArm>? unselected = null, CancellationToken? cancellationToken = null)
        {
            var os = Harness.Platform.PlatformKey;
            var settings = new MutationSettings { Workers = Workers, ReportArgs = ["--gtest_output=xml:{report}"], RunTimeFactor = 10, RunReads = RunReads };
            var config = new HarnessConfig { Worktrees = Worktrees, Mutations = settings, Defaults = Defaults };
            var context = new HarnessContext(new HarnessLayout(Tree, Tree), config);
            var project = new ProjectConfig { Name = "app", Type = "cmake", Test = Test };

            foreach (var (name, value) in CacheVars)
            {
                project.CacheVars[name] = value;
            }
            var host = new HostReport { Host = Host, Os = os, Processor = LegVariant.Processor, ProgramDirectories = DssHarness.Core.Processes.ProgramDirectories.After(ProgramDirectories) };
            var leg = new PlacedLeg(
                LegName,
                new LegConfig { Os = os, Processor = LegVariant.Processor, Config = LegVariant.Config, Sanitizer = LegVariant.Sanitizer },
                host,
                project,
                LegVariant,
                Tree,
                Tree,
                LegVariant.DirectoryUnder(Tree),
                new LocalHostConfig { Env = HostEnv },
                Emulated: false);

            if (Named is { } named)
            {
                leg = leg with { Named = named };
            }

            leg = leg with { Floor = Floor };

            foreach (var (path, text) in More)
            {
                _temp.WriteFile(Path.Combine("tree", path), text);
            }

            Reader = new Source(Read(context));

            Run = RunId.New();

            var work = new LegWork(leg, context, Run, RunDirectory, Time: false)
            {
                AdmitUnit = (unit, token) =>
                {
                    Admissions.Enqueue(unit);
                    return AdmitAsync is { } asked ? asked(unit, token) : Task.FromResult(Admit(unit));
                },
                Progress = Said.Enqueue,
                DeveloperEnvironment = DeveloperEnvironment,
            };

            var plainSites = new WorkerSite(SiteFiles ?? Harness.FileSystem, _clock);
            Copies.Asking = Force;
            var runner = new MutationLegRunner(
                Reader,
                Copies,
                Sites is { } wrap ? wrap(plainSites) : plainSites,
                Builder,
                Tests,
                Ctests,
                Budget,
                Files ?? Harness.FileSystem,
                Harness.Platform,
                Harness.Output,
                _clock,
                MutationService.CommandName);

            return await runner.RunAsync(
                new MutationSubject
                {
                    TreeRoot = Tree,
                    Workers = Family,
                    Project = project,
                    Fetched = Fetched,
                    Tests = Test,
                    PathReserve = PathReserve,
                    Reserves = TestReserves.Of(config.Worktrees),
                    Hold = Hold,
                    Arms = new LegArms(driven, unselected ?? []),
                    Settings = settings,
                    SweepSettings = SweepSettings.Of(config, LegVariant, project, Test, os, settings, HostEnv),
                    ComparesKeys = ComparesKeys,
                    Sink = Sink,
                    Recorded = Recorded,
                    SweptIn = SweptIn,
                    ExpectedBuildBytes = ExpectedBuildBytes,
                    ExpectedBuildSource = ExpectedBuildBytes is null ? string.Empty : "as declared",
                },
                work,
                cancellationToken ?? TestContext.Current.CancellationToken);
        }

        public void Dispose() => _temp.Dispose();

        /// <summary>Every source a worker that was made holds is as the tree holds it: each site an arm mutated was put back.</summary>
        public void AssertEverySiteAsTheTreeHoldsIt()
        {
            foreach (var worker in Copies.Synced.Select(sync => sync.Worker))
            {
                foreach (var site in new[] { "src/fixture.cpp", "src/budget.hpp" })
                {
                    Assert.Equal(TreeFiles[site], File.ReadAllText(Path.Combine(worker, site)));
                }
            }
        }

        /// <summary>
        /// The tree as a sync reads it: each file by its size and hash, keyed as <see cref="ReadingSpells"/> spells it, with
        /// where the tree holds it noted for the copies made of the reading.
        /// </summary>
        private SyncSource Read(HarnessContext context)
        {
            var entries = new Dictionary<string, SyncEntry>(StringComparer.Ordinal);

            foreach (var path in TreeFiles.Keys.Concat(More.Keys))
            {
                if (ReadingSpells(path) is { } spelt)
                {
                    var bytes = File.ReadAllBytes(Path.Combine(Tree, path));
                    entries[spelt] = new SyncEntry(spelt, bytes.Length, FileContentHash.Of(bytes));
                    _held[spelt] = path;
                }
            }

            return new SyncSource(context, new SyncExclusions(new SyncConfig(), ".worktrees"), new SyncManifest(Tree, entries), [], history: null);
        }
    }

    /// <summary>The one reading of the tree, counting how many times it was asked for.</summary>
    private sealed class Source(SyncSource reading) : IMutationSource
    {
        private int _reads;

        public SyncSource Reading { get; } = reading;

        public int Reads => _reads;

        /// <summary>The trees read, in the order they were.</summary>
        public ConcurrentQueue<string> Trees { get; } = new();

        public Task<SyncSource> ReadAsync(string treeRoot, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _reads);
            Trees.Enqueue(treeRoot);
            return Task.FromResult(Reading);
        }
    }

    /// <summary>
    /// Workers' copies made by copying the tree's files, claimed, given up and removed as the test says: each file the reading
    /// names copied from where the tree holds it, as <paramref name="held"/> says.
    /// </summary>
    /// <param name="tree">The tree every copy is made of.</param>
    /// <param name="held">Where the tree holds a file the reading names, by the reading's spelling of it.</param>
    private sealed class Copies(string tree, Func<string, string> held) : IWorkerCopies
    {
        /// <summary>How a refusal names the sweep holding a worker.</summary>
        public const string Holder = "run 20250101-120000-deadbeef (pid 4242 on this machine)";

        public List<WorkerCopy> Listed { get; } = [];

        /// <summary>
        /// The real copies the workers kept in the tree are listed, asked about and removed through, where a test gives them;
        /// what the test says otherwise.
        /// </summary>
        public IWorkerCopies? Kept { get; set; }

        /// <summary>Each worker synced, with the reading it was made from and the variant it was synced for, in the order synced.</summary>
        public ConcurrentQueue<(SyncSource Reading, string Worker)> Synced { get; } = new();

        public ConcurrentQueue<(string Worker, LockForce Force)> Claimed { get; } = new();

        /// <summary>What the sweep's --force-lock comes to, as the copies were made with it.</summary>
        public LockForce Asking { get; set; }

        public ConcurrentQueue<string> Released { get; } = new();

        public ConcurrentQueue<string> Removed { get; } = new();

        public ConcurrentQueue<string> Abandoned { get; } = new();

        public Dictionary<string, string> Held { get; } = new(StringComparer.Ordinal);

        /// <summary>What asking whether a sweep holds a worker raises, by the worker, where it raises anything: its claim does not read.</summary>
        public Dictionary<string, Exception> Untellable { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Taken { get; } = new(StringComparer.Ordinal);

        public Func<string, Exception?> SyncFails { get; set; } = _ => null;

        /// <summary>What claiming a worker raises, where it raises anything.</summary>
        public Func<string, Exception?> ClaimThrows { get; set; } = _ => null;

        public Action<string> AfterSync { get; set; } = _ => { };

        /// <summary>The families a listing was asked for, in the order they were.</summary>
        public ConcurrentQueue<WorkerFamily> Families { get; } = new();

        public Task<IReadOnlyList<WorkerCopy>> ListAsync(WorkerFamily family, CancellationToken cancellationToken)
        {
            Families.Enqueue(family);
            return Kept?.ListAsync(family, cancellationToken) ?? Task.FromResult<IReadOnlyList<WorkerCopy>>([.. Listed]);
        }

        public Task<WorkersRemoval> FinishRemovalsAsync(WorkerFamily family, CancellationToken cancellationToken)
            => Kept?.FinishRemovalsAsync(family, cancellationToken) ?? Task.FromResult(WorkersRemoval.None);

        public LogOwner? ReleaseAbandoned(string worker)
        {
            Abandoned.Enqueue(worker);
            return null;
        }

        public LogClaim Claim(string worker, RunId runId)
        {
            var force = Asking;
            Claimed.Enqueue((worker, force));

            if (ClaimThrows(worker) is { } failure)
            {
                throw failure;
            }

            return Taken.Contains(worker) && force != LockForce.Given
                ? new LogClaim(false, null, worker + MutationWorkers.ClaimSuffix) { HeldBy = Holder }
                : new LogClaim(true, null, worker + MutationWorkers.ClaimSuffix);
        }

        public void Release(string worker, RunId runId) => Released.Enqueue(worker);

        public string? HeldBy(string worker)
            => Kept is { } real ? real.HeldBy(worker)
                : Untellable.TryGetValue(worker, out var raised) ? throw raised
                : Held.GetValueOrDefault(worker);

        /// <summary>What git keeps of the tree's history in a worker made new, and how many times it was asked.</summary>
        public long History { get; set; }

        public int HistoryAsked;

        public Task<long> HistoryBytesAsync(SyncSource source, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref HistoryAsked);
            return Task.FromResult(History);
        }

        public Task SyncAsync(SyncSource source, string worker, CancellationToken cancellationToken)
        {
            if (SyncFails(worker) is { } failure)
            {
                throw failure;
            }

            foreach (var path in source.Files.Entries.Keys)
            {
                // A reading that spells a file in another case than the tree holds it is one a file system that folds
                // case read: copied from, and kept under, the name the tree holds it by - the one file such a file system
                // gives for either name, and the only one this machine's may give.
                var file = held(path);
                var copied = Path.Combine(worker, file);

                Directory.CreateDirectory(Path.GetDirectoryName(copied)!);
                File.Copy(Path.Combine(tree, file), copied, overwrite: true);
            }

            Synced.Enqueue((source, worker));
            AfterSync(worker);

            return Task.CompletedTask;
        }

        /// <summary>The dependency sources read, in the order they were.</summary>
        public ConcurrentQueue<string> FetchedRead { get; } = new();

        /// <summary>What each worker was given of them, in the order they were.</summary>
        public ConcurrentQueue<(string Worker, IReadOnlyList<FetchedReading> Fetched)> FetchedGiven { get; } = new();

        /// <summary>The links every dependency's sources are read as holding.</summary>
        public IReadOnlyList<string> FetchedLinks { get; set; } = [];

        /// <summary>What reading a dependency's sources raises, where it raises anything.</summary>
        public Func<string, Exception?> FetchedReadFails { get; set; } = _ => null;

        /// <summary>What giving a worker its dependency sources raises, where it raises anything.</summary>
        public Func<string, Exception?> FetchedFails { get; set; } = _ => null;

        /// <summary>What each dependency's sources are read as coming to.</summary>
        public const int FetchedBytes = 1000;

        /// <summary>The file each dependency's sources are read as holding, beside one of the shortest path.</summary>
        public string FetchedPath { get; set; } = "CMakeLists.txt";

        /// <summary>What a dependency's sources are read as holding, by its directory, where a test says: each file's path and size.</summary>
        public Func<string, IReadOnlyList<(string Path, long Bytes)>>? FetchedFiles { get; set; }

        /// <summary>What happens as a dependency's sources are read, given the token the reading was asked with.</summary>
        public Func<string, CancellationToken, Task> WhileFetchedRead { get; set; } = (_, _) => Task.CompletedTask;

        /// <summary>What happens as a worker is given them, given the token the giving was asked with.</summary>
        public Func<string, CancellationToken, Task> WhileFetchedGiven { get; set; } = (_, _) => Task.CompletedTask;

        public async Task<SyncManifest> ReadFetchedAsync(string directory, CancellationToken cancellationToken)
        {
            FetchedRead.Enqueue(directory);
            await WhileFetchedRead(directory, cancellationToken);

            if (FetchedReadFails(directory) is { } failure)
            {
                throw failure;
            }

            // Two files, the shorter path of nothing, unless a test says what: the longest is the one a path limit is reckoned by.
            var files = FetchedFiles is { } said
                ? said(directory).ToDictionary(file => file.Path, file => new SyncEntry(file.Path, file.Bytes, "read"), StringComparer.Ordinal)
                : new Dictionary<string, SyncEntry>(StringComparer.Ordinal)
                {
                    [FetchedPath] = new(FetchedPath, FetchedBytes, "read"),
                    ["x"] = new("x", 0, "empty"),
                };

            return new SyncManifest(directory, files) { Links = FetchedLinks };
        }

        public async Task SyncFetchedAsync(IReadOnlyList<FetchedReading> fetched, string worker, CancellationToken cancellationToken)
        {
            // Given into a worker that is the tree already: its copy comes first.
            Assert.Contains(Synced, sync => sync.Worker == worker);
            await WhileFetchedGiven(worker, cancellationToken);

            if (FetchedFails(worker) is { } failure)
            {
                throw failure;
            }

            FetchedGiven.Enqueue((worker, fetched));
        }

        /// <summary>What removing a worker raises, where it raises anything: nothing is removed then.</summary>
        public Func<string, Exception?> RemoveThrows { get; set; } = _ => null;

        public Task<CopyRemoval> RemoveAsync(string worker, CancellationToken cancellationToken)
        {
            if (Kept is { } real)
            {
                return real.RemoveAsync(worker, cancellationToken);
            }

            if (RemoveThrows(worker) is { } thrown)
            {
                throw thrown;
            }

            Removed.Enqueue(worker);
            return Task.FromResult(CopyRemoval.Removed);
        }
    }

    /// <summary>
    /// Builds as the fixture would: failing where the header says its depth is no integer, and every object rebuilt by each
    /// build that passes, as ninja's log says - unless the test says otherwise. Each build notes a site it finds mutated and
    /// dated at or after <paramref name="now"/>, which a build could leave its own outputs dated before.
    /// </summary>
    private sealed class Builder(Func<DateTime> now) : IArmBuilder
    {
        private readonly ConcurrentDictionary<string, int> _generations = new(StringComparer.Ordinal);

        public ConcurrentQueue<BuildRequest> Builds { get; } = new();

        /// <summary>Each build that started while a site it builds was dated at or after the clock.</summary>
        public ConcurrentQueue<string> DatedAhead { get; } = new();

        /// <summary>The one build graph every worker reads, recording what it is asked.</summary>
        public Graph Graph { get; } = new();

        public Func<BuildRequest, ReachedVerdict?> Answer { get; set; } = _ => null;

        /// <summary>
        /// Whether a build asks for its phase's process slot first, as the build service does: one refused never runs, and
        /// the build ends not admitted, carrying the refusal (<see cref="BuildResult.NotLetStart"/>).
        /// </summary>
        public bool AsksForSlots { get; set; }

        public Func<BuildRequest, Exception?> Throws { get; set; } = _ => null;

        /// <summary>The refusal of the run a build carries, as one its floor stopped beside a place does (<see cref="BuildResult.EndsTheRun"/>).</summary>
        public Func<BuildRequest, HarnessException?> EndsTheRun { get; set; } = _ => null;

        /// <summary>What a build that fails printed, where not the failed step a build of the fixture prints.</summary>
        public Func<BuildRequest, PhaseOutput?> Output { get; set; } = _ => null;

        /// <summary>What happens before a build answers or throws, once it has been noted as started.</summary>
        public Func<BuildRequest, CancellationToken, Task> Before { get; set; } = (_, _) => Task.CompletedTask;

        /// <summary>Whether a build spanned a clock step, which its phase then says: one that passes, or one that fails.</summary>
        public Func<BuildRequest, bool> Stepped { get; set; } = _ => false;

        /// <summary>Why a build was rebuilt from clean, or <see langword="null"/> where it was not.</summary>
        public Func<BuildRequest, string?> RebuiltFromClean { get; set; } = _ => null;

        public bool Rebuilds { get; set; } = true;

        public bool Logs { get; set; } = true;

        public async Task<BuildResult> BuildAsync(HarnessConfig config, BuildRequest request, CancellationToken cancellationToken)
        {
            Builds.Enqueue(request);

            foreach (var (path, text) in TreeFiles.Where(pair => pair.Key.StartsWith("src/", StringComparison.Ordinal)))
            {
                var site = Path.Combine(request.TreeRoot, path);

                if (File.Exists(site) && File.ReadAllText(site) != text && File.GetLastWriteTimeUtc(site) >= now())
                {
                    DatedAhead.Enqueue($"{request.Leg}: {path}");
                }
            }

            await Before(request, cancellationToken);

            if (AsksForSlots && request.ProcessSlot is { } take && await take(CMakeAdapter.BuildPhase, cancellationToken) is { } slot)
            {
                using (slot)
                {
                    if (slot.Refusal is { } refusal)
                    {
                        var refused = new ProcessSlotRefusedException(request.Leg, CMakeAdapter.BuildPhase, refusal);

                        return new BuildResult(ReachedVerdict.Of(LegVerdict.NotAdmitted, refused.Message), request.BuildDirectory, [], null, null) { NotLetStart = refused };
                    }
                }
            }

            if (Throws(request) is { } failure)
            {
                throw failure;
            }

            var directory = request.BuildDirectory;
            var broken = File.ReadAllText(Path.Combine(request.TreeRoot, "src", "budget.hpp")).Contains("three", StringComparison.Ordinal);
            var verdict = Answer(request) ?? (broken ? ReachedVerdict.Of(LegVerdict.Failed, "build exited 1") : ReachedVerdict.Of(LegVerdict.Passed, "built"));

            if (verdict.Verdict == LegVerdict.Passed)
            {
                _generations.AddOrUpdate(directory, 1, (_, generation) => generation + 1);
            }

            var stepped = Stepped(request);
            IReadOnlyList<PhaseResult> phases = verdict.Verdict == LegVerdict.Failed
                ? [new PhaseResult(request.Leg, CMakeAdapter.BuildPhase, 1, PhaseStop.None, 0, null, TimeSpan.Zero, stepped ? TimeSpan.FromSeconds(90) : TimeSpan.Zero, stepped, [], Path.Combine(directory, "build.log"), Output(request) ?? PhaseOutput.Of($"[1/2] Building CXX object {SiteObject}\nFAILED: {SiteObject}\nerror: depth is no integer\n"))]
                : [];

            if (verdict.Verdict == LegVerdict.Passed && stepped)
            {
                phases = [new PhaseResult(request.Leg, CMakeAdapter.BuildPhase, 0, PhaseStop.None, 0, null, TimeSpan.Zero, TimeSpan.FromSeconds(90), true, [], Path.Combine(directory, "build.log"), PhaseOutput.Of("built"))];
            }

            return new BuildResult(verdict, directory, phases, RebuiltFromClean(request), null) { EndsTheRun = EndsTheRun(request) };
        }

        /// <summary>What reading a build's graph raises, or <see langword="null"/> where it is read.</summary>
        public Func<BuildRequest, Exception?> GraphThrows { get; set; } = _ => null;

        public Task<IWorkerGraph> ReadGraphAsync(HarnessConfig config, BuildRequest request, CancellationToken cancellationToken)
            => GraphThrows(request) is { } failure ? Task.FromException<IWorkerGraph>(failure) : Task.FromResult(Graph.In(request.TreeRoot));

        public NinjaLog? ReadLog(string buildDirectory)
        {
            if (!Logs)
            {
                return null;
            }

            var generation = Rebuilds ? _generations.GetValueOrDefault(buildDirectory) : 0;

            return NinjaLog.Read(["# ninja log v5", $"{generation}\t{generation + 1}\t{generation}\t{SiteObject}\tfeed{generation}"]);
        }
    }

    /// <summary>
    /// The fixture's build as its manifest and records would say it: a library target, its test binary, and one object both
    /// build from the sites - recording the targets each question about what depends on a site was asked of - and what each
    /// target's build reads in the worker it is asked of: its sources, and a line naming the worker's own path.
    /// </summary>
    private sealed class Graph
    {
        /// <summary>What a target's build reads in a worker, given the worker's root, where a test says; the fixture's own otherwise.</summary>
        public Func<string, string, BuiltFromSource?> Reads { get; set; } = (_, _) => null;

        /// <summary>Each worker the reads of a target's build were asked of, with the target, in the order asked.</summary>
        public ConcurrentQueue<(string Worker, string Target)> AskedOfReads { get; } = new();

        /// <summary>The graph as the build in <paramref name="worker"/> reads it.</summary>
        public IWorkerGraph In(string worker) => new InWorker(this, worker);

        /// <summary>
        /// What <paramref name="target"/>'s build reads in <paramref name="worker"/>: the fixture's object compiled from its
        /// sources, named by the worker's own path, and the library or the test binary made of it.
        /// </summary>
        public BuiltFromSource ReadBy(string worker, string target)
        {
            AskedOfReads.Enqueue((worker, target));

            return Reads(worker, target) ?? Fixture(worker, target);
        }

        /// <summary>
        /// What <paramref name="target"/>'s build reads in <paramref name="worker"/> as the fixture's build reads it: its
        /// object compiled from its sources, named by the worker's own path, and the library or the test binary made of it.
        /// </summary>
        public BuiltFromSource Fixture(string worker, string target)
        {
            var source = Path.Combine(worker, "src", "fixture.cpp");
            var objectFile = Path.Combine(MutationWorkers.BuildDirectoryOf(worker), SiteObject);
            var compile = new NinjaEdge("CXX_COMPILER__fixture_", [SiteObject], [source], source, "gcc", $"g++ -I{worker}/src -c {source} -o {SiteObject}");
            var made = new NinjaEdge("CXX_LINKER__" + target + "_", [.. OutputsOf(target)], [SiteObject], SiteObject, null, $"g++ {SiteObject} -o {OutputsOf(target).FirstOrDefault()}");

            return new BuiltFromSource(
                target,
                [made, compile],
                [new BuiltFromPath(source, false), new BuiltFromPath(Path.Combine(worker, "src", "budget.hpp"), false), new BuiltFromPath(objectFile, true)]);
        }

        /// <summary>What the build's manifest is generated from in <paramref name="worker"/>: the fixture's list file, and a module outside it.</summary>
        public IReadOnlyCollection<string> GeneratedFrom(string worker)
            => [Path.Combine(worker, "CMakeLists.txt"), Path.Combine(Path.GetTempPath(), "cmake", "Modules", "CMakeCXXInformation.cmake")];

        public ConcurrentQueue<IReadOnlyList<string>> AskedOfTargets { get; } = new();

        /// <summary>The sites each question about what depends on them named, in the order asked.</summary>
        public ConcurrentQueue<IReadOnlyCollection<string>> AskedOfSites { get; } = new();

        public IReadOnlyList<string> OutputsOf(string target) => target switch
        {
            "fixture" => ["bin/fixture"],
            "fixture_tests" => [Program],
            _ => [],
        };

        /// <summary>What a target is said to build, in place of the fixture's own answer, or <see langword="null"/> for that answer.</summary>
        public Func<string, WorkerProgram?> Programs { get; set; } = _ => null;

        public WorkerProgram ProgramOf(string target)
            => Programs(target)
                ?? (target == "fixture_tests" ? WorkerProgram.Of(Program) : WorkerProgram.None($"runner '{target}' is built by no line of the leg's build"));

        public IReadOnlyList<string> DependentObjects(IReadOnlyList<string> targets, IReadOnlyCollection<string> sites)
        {
            AskedOfTargets.Enqueue(targets);
            AskedOfSites.Enqueue(sites);

            return sites.Any(site => Path.GetFileName(site) is "fixture.cpp" or "budget.hpp") ? [SiteObject] : [];
        }

        public IReadOnlyList<string> FailedOutputs(IEnumerable<string> lines)
            => [.. lines.Where(line => line.StartsWith("FAILED: ", StringComparison.Ordinal)).Select(line => line["FAILED: ".Length..])];

        /// <summary>The graph a worker's build reads, asking the one graph every worker shares.</summary>
        private sealed class InWorker(Graph graph, string worker) : IWorkerGraph
        {
            public IReadOnlyList<string> OutputsOf(string target) => graph.OutputsOf(target);

            public WorkerProgram ProgramOf(string target) => graph.ProgramOf(target);

            public IReadOnlyList<string> DependentObjects(IReadOnlyList<string> targets, IReadOnlyCollection<string> sites) => graph.DependentObjects(targets, sites);

            public IReadOnlyList<string> FailedOutputs(IEnumerable<string> lines) => graph.FailedOutputs(lines);

            public BuiltFromSource ReadBy(string target) => graph.ReadBy(worker, target);

            public IReadOnlyCollection<string> GeneratedFrom => graph.GeneratedFrom(worker);
        }
    }

    /// <summary>Each verdict a sweep hands it, in the order handed, and what the leg's line is to say of those not kept.</summary>
    private sealed class Kept : IArmRecordSink
    {
        public ConcurrentQueue<(string Arm, RecordedVerdict Verdict, IReadOnlyList<BuiltFromTable> Tables)> Judgements { get; } = new();

        /// <summary>What the sweep's clock said as each verdict was handed, by arm.</summary>
        public ConcurrentDictionary<string, DateTime> HandedAt { get; } = new(StringComparer.Ordinal);

        /// <summary>The sweep's clock, where a test reads it as each verdict is handed.</summary>
        public Func<DateTime>? Clock { get; set; }

        public string? Unrecorded { get; init; }

        public void Judged(string arm, RecordedVerdict verdict, IReadOnlyList<BuiltFromTable> tables)
        {
            HandedAt[arm] = Clock?.Invoke() ?? default;
            Judgements.Enqueue((arm, verdict, tables));
        }

        /// <summary>Each set of arms a sweep said held, with the run that verified them, in the order said.</summary>
        public ConcurrentQueue<(IReadOnlyDictionary<string, string> Keys, RecordedRun By)> Verifications { get; } = new();

        public void Verified(IReadOnlyDictionary<string, string> keys, RecordedRun by) => Verifications.Enqueue((keys, by));
    }

    /// <summary>Runs the fixture's test binary as it would run: a case red for each mutation its source holds, and its diagnostic said with one.</summary>
    private sealed class Tests : IArmTestRunner
    {
        /// <summary>How long every run takes.</summary>
        public static readonly TimeSpan Took = TimeSpan.FromSeconds(30);

        public ConcurrentQueue<ArmRunRequest> Runs { get; } = new();

        public Func<ArmRunRequest, ArmRun> Answer { get; set; } = Judged;

        public Func<ArmRunRequest, CancellationToken, Task> Before { get; set; } = (_, _) => Task.CompletedTask;

        /// <summary>How far a run's clocks disagreed, past its tolerance, or <see langword="null"/> where they did not.</summary>
        public Func<ArmRunRequest, TimeSpan?> SteppedBy { get; set; } = _ => null;

        /// <summary>The refusal of the run a run met beside its stop at its bound, or <see langword="null"/> where it met none.</summary>
        public Func<ArmRunRequest, HarnessException?> EndsTheRun { get; set; } = _ => null;

        public async Task<ArmRunResult> RunAsync(ArmRunRequest request, CancellationToken cancellationToken)
        {
            Runs.Enqueue(request);
            await Before(request, cancellationToken);

            return new ArmRunResult(Answer(request), Took) { SteppedBy = SteppedBy(request), EndsTheRun = EndsTheRun(request) };
        }

        /// <summary>What the binary built in the request's worker says, read from the worker's source as it stands.</summary>
        public static ArmRun Judged(ArmRunRequest request)
        {
            // The program is <worker>/build/<variant>/bin/fixture_tests.
            var worker = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(request.Program))))!;
            var source = File.ReadAllText(Path.Combine(worker, "src", "fixture.cpp"));
            var reds = new List<string>();

            if (source.Contains("c < b", StringComparison.Ordinal))
            {
                reds.Add("Fixture.Charge");
            }

            if (source.Contains("c >= 0", StringComparison.Ordinal))
            {
                reds.Add("Fixture.Floor");
            }

            return Ran(reds, said: request.Diagnostic == "charge exceeded" && reds.Count > 0);
        }

        /// <summary>
        /// A whole run of the binary's three cases, those in <paramref name="reds"/> red, exiting 1 where any is - its
        /// diagnostic said where <paramref name="said"/>.
        /// </summary>
        public static ArmRun Ran(IReadOnlyList<string> reds, bool said = false)
        {
            var cases = string.Concat(new[] { "Charge", "Floor", "Depth" }.Select(name =>
                $"<testcase classname=\"Fixture\" name=\"{name}\">{(reds.Contains($"Fixture.{name}") ? "<failure message=\"red\"/>" : string.Empty)}</testcase>"));

            return ArmRun.Exited(
                reds.Count > 0 ? 1 : 0,
                RunReport.Of(JUnitReport.Read($"<testsuites><testsuite name=\"Fixture\">{cases}</testsuite></testsuites>")!),
                said);
        }
    }

    /// <summary>
    /// What a red control's asking of ctest is answered with, as a test scripts it: what each question asked, and what
    /// ctest said of it - nothing, by default, which is also what the leg's tests running through no ctest ask for.
    /// </summary>
    private sealed class Ctests : ICtestDescription
    {
        public ConcurrentQueue<CtestQuestion> Asked { get; } = new();

        public Func<CtestQuestion, CtestAsked?> Answer { get; set; } = _ => null;

        public Task<CtestAsked?> AskAsync(CtestQuestion question, CancellationToken cancellationToken)
        {
            Asked.Enqueue(question);

            return Task.FromResult(Answer(question));
        }
    }

    /// <summary>A file system, recording each file written through it.</summary>
    private sealed class RecordingWrites(IWorkerSite inner) : WorkerSites(inner)
    {
        public ConcurrentQueue<string> Written { get; } = new();

        public override Task WriteAsync(string worker, string path, byte[] contents, DateTime stamp, CancellationToken cancellationToken)
        {
            Written.Enqueue(path);
            return base.WriteAsync(worker, path, contents, stamp, cancellationToken);
        }
    }

    /// <summary>
    /// What a disk raises of a file it will not give or take: an <see cref="IOException"/>, or, where it is
    /// <paramref name="denied"/> - not this user's, read-only - an <see cref="UnauthorizedAccessException"/>, which is no
    /// kind of the other.
    /// </summary>
    private static Exception Raised(bool denied, string message) => denied ? new UnauthorizedAccessException(message) : new IOException(message);

    /// <summary>
    /// The worker's sites as they are, for a double to answer one question otherwise: every question passed to the
    /// <paramref name="inner"/> sites the runner was given.
    /// </summary>
    private abstract class WorkerSites(IWorkerSite inner) : IWorkerSite
    {
        public virtual byte[]? Read(string worker, string path) => inner.Read(worker, path);

        public virtual DateTime Stamp(string buildDirectory) => inner.Stamp(buildDirectory);

        public virtual Task WriteAsync(string worker, string path, byte[] contents, DateTime stamp, CancellationToken cancellationToken)
            => inner.WriteAsync(worker, path, contents, stamp, cancellationToken);

        public virtual Task UntilPastAsync(DateTime stamp, Action<WaitTold> told, CancellationToken cancellationToken) => inner.UntilPastAsync(stamp, told, cancellationToken);
    }

    /// <summary>
    /// The worker's sites, save that no file named as one of <paramref name="names"/> can be read, as one another process
    /// holds cannot - or, where <paramref name="denied"/>, as one this user may not read cannot.
    /// </summary>
    private sealed class Unreadable(IWorkerSite inner, bool denied, params string[] names) : WorkerSites(inner)
    {
        public override byte[]? Read(string worker, string path)
            => names.Contains(Path.GetFileName(path), StringComparer.Ordinal)
                ? throw Raised(denied, $"'{Path.GetFileName(path)}' is held by another process.")
                : base.Read(worker, path);
    }

    /// <summary>
    /// The worker's real sites, save that a file named <paramref name="name"/> cannot be read once
    /// <paramref name="pristine"/> was written back to it, as a disk that went away once the write returned cannot.
    /// </summary>
    private sealed class UnreadableOncePutBack(IWorkerSite inner, string name, string pristine, bool denied = false) : WorkerSites(inner)
    {
        private bool _putBack;

        public override Task WriteAsync(string worker, string path, byte[] contents, DateTime stamp, CancellationToken cancellationToken)
        {
            if (Path.GetFileName(path) == name && System.Text.Encoding.UTF8.GetString(contents) == pristine)
            {
                _putBack = true;
            }

            return base.WriteAsync(worker, path, contents, stamp, cancellationToken);
        }

        public override byte[]? Read(string worker, string path)
            => _putBack && Path.GetFileName(path) == name ? throw Raised(denied, "the disk went away.") : base.Read(worker, path);
    }

    /// <summary>A file system, recording each date a file was given through it, with what the file held then.</summary>
    private sealed class RecordingDates(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public ConcurrentQueue<(string Path, string Text, DateTime Stamp)> Dated { get; } = new();

        public override void SetLastWriteTimeUtc(string path, DateTime writtenUtc)
        {
            Dated.Enqueue((path, File.ReadAllText(path), writtenUtc));
            base.SetLastWriteTimeUtc(path, writtenUtc);
        }
    }

    /// <summary>
    /// The worker's real sites, saying each file among <paramref name="sites"/> as its pristine text is about to be
    /// written back to it.
    /// </summary>
    private sealed class WhenPutBack(IWorkerSite inner, Action<string> putBack, params (string Name, string Pristine)[] sites) : WorkerSites(inner)
    {
        public override Task WriteAsync(string worker, string path, byte[] contents, DateTime stamp, CancellationToken cancellationToken)
        {
            if (sites.Any(site => site.Name == Path.GetFileName(path) && site.Pristine == System.Text.Encoding.UTF8.GetString(contents)))
            {
                putBack(Path.GetFileName(path));
            }

            return base.WriteAsync(worker, path, contents, stamp, cancellationToken);
        }
    }

    /// <summary>
    /// A file system that meets a link on the way to a file named <paramref name="name"/> the <paramref name="at"/>th time
    /// it is asked to open one - to write it where <paramref name="written"/>, else to read it - and at no other, or, where
    /// it <paramref name="stays"/>, at that time and every one after, and every open of it to read or write once it was met:
    /// as a worker's copy whose own build put a link there does, which no open of the file gets past.
    /// </summary>
    private sealed class LinkedSite(IFileSystem inner, string name, bool written, int at = 1, bool stays = false) : PassThroughFileSystem(inner)
    {
        private int _asked;

        /// <summary>The link met, once it was: the last time where it stays.</summary>
        public LinkOnTheWayException? Met { get; private set; }

        /// <summary>The link met the last time the file was opened to write it, where it was.</summary>
        public LinkOnTheWayException? MetWriting { get; private set; }

        /// <summary>The link met the last time the file was opened to read it, where it was.</summary>
        public LinkOnTheWayException? MetReading { get; private set; }

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            if (asked is not null && Path.GetFileName(asked) == name
                && ((stays && Met is not null)
                    || (make == written && Interlocked.Increment(ref _asked) is var count && (stays ? count >= at : count == at))))
            {
                Met = new LinkOnTheWayException(directory, asked);

                if (make)
                {
                    MetWriting = Met;
                }
                else
                {
                    MetReading = Met;
                }

                throw Met;
            }

            return base.Hold(anchor, directory, make, asked);
        }
    }

    /// <summary>The worker's real sites, save that writing <paramref name="name"/> back as <paramref name="pristine"/> fails, as a disk that went away fails.</summary>
    private sealed class FailingRestore(IWorkerSite inner, string name, string pristine, bool denied = false) : WorkerSites(inner)
    {
        public override Task WriteAsync(string worker, string path, byte[] contents, DateTime stamp, CancellationToken cancellationToken)
            => Path.GetFileName(path) == name && System.Text.Encoding.UTF8.GetString(contents) == pristine
                ? throw Raised(denied, "the disk went away.")
                : base.WriteAsync(worker, path, contents, stamp, cancellationToken);
    }

    /// <summary>
    /// The worker's real sites, save that writing <paramref name="name"/> as anything but <paramref name="pristine"/>
    /// fails with half of it written: a mutation the disk filled under.
    /// </summary>
    private sealed class FailingMutation(IWorkerSite inner, string name, string pristine) : WorkerSites(inner)
    {
        public override async Task WriteAsync(string worker, string path, byte[] contents, DateTime stamp, CancellationToken cancellationToken)
        {
            if (Path.GetFileName(path) != name || System.Text.Encoding.UTF8.GetString(contents) == pristine)
            {
                await base.WriteAsync(worker, path, contents, stamp, cancellationToken);
                return;
            }

            await base.WriteAsync(worker, path, contents[..(contents.Length / 2)], stamp, cancellationToken);

            throw new IOException("the disk is full.");
        }
    }
}
