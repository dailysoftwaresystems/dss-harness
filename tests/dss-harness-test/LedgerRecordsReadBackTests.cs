using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Mutations;
using DssHarness.Core.SetUps;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;
using ChangeAsked = DssHarness.Core.Testing.Affected.AffectedChange;

namespace DssHarness.Tests;

/// <summary>
/// Each record another owner keeps beneath a leg's line, as a ledger read back holds it (<see cref="LedgerDocument.Read"/>):
/// every member every release that wrote the record wrote must be there, refused where it is left out, saying where; and a
/// ledger the oldest release that has the record wrote is read as it was written, each member that release did not write
/// read as the record's own remarks say.
/// </summary>
public sealed class LedgerRecordsReadBackTests
{
    /// <summary>A leg's line holding every such record, some of their members left null or at their default.</summary>
    private static readonly LegEntry Whole = new()
    {
        Leg = "linux",
        Verdict = LegVerdict.Failed,
        Detail = "test exited 1",
        Duration = TimeSpan.FromSeconds(70),
        Records = "/runs/r1/linux",
        Logs = [new PhaseLogFile("test", "/runs/r1/linux/test.log")],
        Compilers = [new CompilerFact("CXX", "GNU", "13.2.0")],
        DeveloperEnvironment = new DeveloperEnvironmentFact("vs2022", @"C:\VS\2022", "17.14.36310.24", "14.44.35207", "amd64"),
        SetUps = [new SetUpFact("db", SetUpFact.BroughtUp, SetUpFact.BroughtDown)],
        Admission = new AdmissionFact(Admitted: true, WaitedSeconds: 3),
        Space = new BuildSpace("/b/linux", 1024, Removed: false, new DiskSpace(2048, 4096, "/")),
        KeptOnFailure = new KeptOnFailure("/runs/r1/linux/kept-on-failure", 12, ["Testing/Temporary/LastTest.log"], [], [], []),
        FailedUnits = new FailedUnits("ninja", [new FailedUnit(null, "CMakeFiles/app.dir/a.c.o")], null, KeptGoing: false, StopsAtFirst: true),
        Shards = new LegShards(
            2,
            null,
            2,
            [new LegShard(1, 2, 1, null, 1.5, "failed", "1 test failed", Undealt: [new UndealtTest("Shop.LateTests.Runs")]), new LegShard(2, 2, 1, 3, 1, "passed")],
            "94631fb7167375ad",
            Whole: new LegWhole(3, 1, "passed")),
        Affected = new AffectedLeg(
            "linux",
            2,
            [new AffectedUnit("Shop.CartTests", AffectedSources.Changes, ["csharp:Shop.CartTests.Adds()"], [new ChangeAsked("src/Cart.cs")], [new AffectedStep("csharp:Shop.Cart.Add()", "Shop.Cart.Add", "changed")])],
            [new AffectedDoubt(AffectedDoubtKinds.Runner, "src/Cart.cs", "its runner lists by file")],
            Whole: false)
        {
            Untold = [new AffectedUntold("Shop.GoneTests", "its runner could not list")],
            NamedUnits = [new AffectedNamedUnits("Shop", ["Shop.CartTests"])],
        },
        Red = new LegRed([new LegRedTest("Shop.CartTests.Adds", "Shop.CartTests")]) { Beyond = new LegRedBeyond("s1of2", "it was dealt more") },
        Again = [new LegAgainTest("Shop.CartTests.Adds", null, "passed")],
        Arms =
        [
            new ArmEntry { Arm = "A-ONE", Verdict = LegVerdict.Passed, Detail = "held", Key = "k1", Held = new ArmHeld("20261011-101500-0a1b2c3d", new DateTimeOffset(2026, 10, 11, 10, 20, 0, TimeSpan.Zero)) },
            new ArmEntry { Arm = "A-TWO", Verdict = LegVerdict.Survived, Detail = "no test failed", Key = "k2", Pending = new ArmPending("files-moved", "its files moved") },
        ],
        Proofs =
        [
            new ProofEntry
            {
                Arm = "P-ONE",
                Verdict = ProofVerdicts.Missed,
                Detail = "1 red test(s) the selection did not run",
                Listed = 4,
                Selected = ["Shop.CartTests"],
                Red = ["Shop.CartTests.Adds", "Shop.RateTests.Reads"],
                Missed = [new ProofMiss("Shop.RateTests.Reads", "'tests/RateTests.cs' line 5"), new ProofMiss("Shop.Unread.Runs", null)],
                Reached = [new ProofReach("Shop.CartTests.Adds", ["Shop.Cart.Add changed", "Shop.CartTests.Adds calls it"])],
                SelectedSeconds = 1.5,
                WholeSeconds = 9,
                Records = "/runs/r1/proof/linux/P-ONE",
            },
            new ProofEntry { Arm = "P-TWO", Verdict = ProofVerdicts.Unjudged, Detail = "the selection ran the leg whole", WholeBecause = "its runner lists nothing" },
        ],
        PendingSweep = new PendingSweep(1, 1),
        Controls = [new ControlEntry("ctest", "failed", "1 case failed", ["charge"], "/runs/r1/linux/control", new CtestControl(null, null, [new CtestTestLine("charge_tests", ["charge"], [new NotApplied("ENVIRONMENT", ["TZ"])])]))],
    };

    /// <summary>The ledger the writer writes of <see cref="Whole"/>.</summary>
    private static readonly string Written = LedgerReport.From([Whole], durationWarningFactor: 0).ToJson(cancelled: false, unfinished: []);

    /// <summary>
    /// Every record type a ledger is read as (<see cref="LedgerDocument.Read"/>), and every one the run's store reads back
    /// (<see cref="Core.Orchestration.OrchestrationStore"/>'s readers, a generic one's every record it can be asked for among
    /// them, through <see cref="JsonStateFile.Options"/>), is one
    /// the serializer can read by its reader's options: each type each holds, at any depth, is configured - so a type the
    /// serializer refuses outright, whatever a document holds, fails here, named, on every system. Red where a member its
    /// record must have has no setter the reader may use.
    /// </summary>
    [Fact]
    public void EveryRecordTypeTheLedgerAndTheRunsStoreRead_IsOneTheSerializerCanRead()
    {
        var store = typeof(Core.Orchestration.OrchestrationStore)
            .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Where(method => method.Name.StartsWith("Read", StringComparison.Ordinal))
            .SelectMany(method => method.ReturnType.IsGenericParameter ? ReadAs(method.ReturnType) : [method.ReturnType]);

        Assert.Empty(Unconfigured(LedgerDocument.LedgerOptions, [typeof(LedgerDocument)]));
        Assert.Empty(Unconfigured(JsonStateFile.Options, store));
    }

    /// <summary>
    /// The record types a generic reader of the store reads its <paramref name="parameter"/> as - a resolver's own record
    /// (<see cref="Core.Orchestration.OrchestrationStore.ReadGraphResolved{T}(string, string)"/>): each concrete type of the
    /// tool's that meets every constraint the parameter has, so a record a caller reads through it is held to the store's
    /// options as one it reads by name is.
    /// </summary>
    private static IEnumerable<Type> ReadAs(Type parameter)
        => ArchitectureTests.CoreTypes
            .Where(type => type is { IsAbstract: false, IsInterface: false, ContainsGenericParameters: false }
                && parameter.GetGenericParameterConstraints().All(constraint => constraint.IsAssignableFrom(type)));

    /// <summary>
    /// Each type <paramref name="roots"/> hold, at any depth - each member the serializer reads of each, each item of a list
    /// and each key of a map, each type a record may be read as, and each part of a nullable or a tuple - that
    /// <paramref name="options"/> cannot configure, with why; none where every one can be.
    /// </summary>
    private static List<string> Unconfigured(JsonSerializerOptions options, IEnumerable<Type> roots)
    {
        var refused = new List<string>();
        var seen = new HashSet<Type>();
        var left = new Stack<Type>(roots);

        while (left.TryPop(out var type))
        {
            if (!seen.Add(type))
            {
                continue;
            }

            if (Nullable.GetUnderlyingType(type) is { } under)
            {
                left.Push(under);
                continue;
            }

            if (type.IsGenericType && type.FullName?.StartsWith("System.ValueTuple`", StringComparison.Ordinal) == true)
            {
                foreach (var part in type.GetGenericArguments())
                {
                    left.Push(part);
                }

                continue;
            }

            System.Text.Json.Serialization.Metadata.JsonTypeInfo info;

            try
            {
                info = options.GetTypeInfo(type);
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
            {
                refused.Add($"{type.FullName}: {ex.Message}");
                continue;
            }

            if (Unmade(options, info) is { } unmade)
            {
                refused.Add($"{type.FullName}: {unmade}");
            }

            foreach (var property in info.Properties)
            {
                left.Push(property.PropertyType);
            }

            if (info.ElementType is { } element)
            {
                left.Push(element);
            }

            if (info.KeyType is { } key)
            {
                left.Push(key);
            }

            foreach (var derived in info.PolymorphismOptions?.DerivedTypes ?? [])
            {
                left.Push(derived.DerivedType);
            }
        }

        return refused;
    }

    /// <summary>
    /// Why the serializer can make no <paramref name="type"/> whatever a document holds - a parameter of its constructor that no
    /// member it reads gives, which it says only as it reads one, never as it configures the type - or null where it can.
    /// What an empty document lacks is that document's want, and no answer.
    /// </summary>
    internal static string? Unmade(JsonSerializerOptions options, System.Text.Json.Serialization.Metadata.JsonTypeInfo type)
    {
        if (type.Kind != System.Text.Json.Serialization.Metadata.JsonTypeInfoKind.Object || type.Type.IsAbstract)
        {
            return null;
        }

        try
        {
            _ = JsonSerializer.Deserialize("{}", type.Type, options);
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            // A member it needs left out, or a constructor its nothing does not suit: it read as far as making one.
        }

        return null;
    }

    /// <summary>
    /// A line holding every such record, as the writer writes it - some of their members null or at their default, and so
    /// left out - is read back as it was.
    /// </summary>
    [Fact]
    public void ALineHoldingEveryRecord_AsTheWriterWritesIt_IsReadAsItWas()
    {
        var line = LedgerDocument.Read(Written)!.Legs!.Single().Entry(said => said);

        Assert.Equal(Whole.Compilers, line.Compilers);
        Assert.Equal(Whole.DeveloperEnvironment, line.DeveloperEnvironment);
        Assert.Equal(Whole.SetUps, line.SetUps);
        Assert.Equal(Whole.Admission, line.Admission);
        Assert.Equal(Whole.Space, line.Space);
        Assert.Equivalent(Whole.KeptOnFailure, line.KeptOnFailure, strict: true);
        Assert.Equivalent(Whole.FailedUnits, line.FailedUnits, strict: true);
        Assert.Equal(Whole.Shards, line.Shards);
        Assert.Equivalent(Whole.Affected, line.Affected, strict: true);
        Assert.Equivalent(Whole.Red, line.Red, strict: true);
        Assert.Equal(Whole.Again, line.Again);
        Assert.Equal(Whole.Arms.Select(arm => (arm.Held, arm.Pending)), line.Arms.Select(arm => (arm.Held, arm.Pending)));
        Assert.Equivalent(Whole.Proofs, line.Proofs, strict: true);
        Assert.Equal(Whole.PendingSweep, line.PendingSweep);
        Assert.Equivalent(Whole.Controls, line.Controls, strict: true);
        Assert.Equal(Whole.Logs, line.Logs);
    }

    /// <summary>
    /// A proof whose verdict is no word of a proof's is read as one that could not be judged, saying the word: never as a
    /// verdict nobody here can stand on.
    /// </summary>
    [Fact]
    public void AProofOfAnUnknownVerdict_IsReadAsUnjudged_SayingTheWord()
    {
        var document = JsonNode.Parse(Written)!;

        At(document, "$.legs[0].proofs[0]")["verdict"] = "nearly";

        var proof = LedgerDocument.Read(document.ToJsonString())!.Legs!.Single().Entry(said => said).Proofs[0];

        Assert.Equal((ProofVerdicts.Unjudged, "its line says 'nearly' of it, which is no verdict of a proof"), (proof.Verdict, proof.Detail));
    }

    /// <summary>
    /// A member every writer of its record wrote, left out of a ledger read back, is refused, naming the record, the member
    /// and where in the document it was wanted: never read as nothing, nor as 0, for something to fail on later.
    /// </summary>
    [Theory]
    [InlineData("$.legs[0].compilers[0]", "language")]
    [InlineData("$.legs[0].compilers[0]", "id")]
    [InlineData("$.legs[0].compilers[0]", "version")]
    [InlineData("$.legs[0].developerEnvironment", "name")]
    [InlineData("$.legs[0].developerEnvironment", "installationPath")]
    [InlineData("$.legs[0].developerEnvironment", "installationVersion")]
    [InlineData("$.legs[0].developerEnvironment", "toolsVersion")]
    [InlineData("$.legs[0].developerEnvironment", "architecture")]
    [InlineData("$.legs[0].setUps[0]", "name")]
    [InlineData("$.legs[0].setUps[0]", "up")]
    [InlineData("$.legs[0].admission", "admitted")]
    [InlineData("$.legs[0].admission", "waitedSeconds")]
    [InlineData("$.legs[0].space", "directory")]
    [InlineData("$.legs[0].space", "buildBytes")]
    [InlineData("$.legs[0].space", "removed")]
    [InlineData("$.legs[0].space.disk", "freeBytes")]
    [InlineData("$.legs[0].space.disk", "totalBytes")]
    [InlineData("$.legs[0].space.disk", "filesystem")]
    [InlineData("$.legs[0].keptOnFailure", "directory")]
    [InlineData("$.legs[0].keptOnFailure", "bytes")]
    [InlineData("$.legs[0].keptOnFailure", "kept")]
    [InlineData("$.legs[0].keptOnFailure", "refusedOverCap")]
    [InlineData("$.legs[0].keptOnFailure", "unreadable")]
    [InlineData("$.legs[0].keptOnFailure", "namedNothing")]
    [InlineData("$.legs[0].keptOnFailure", "links")]
    [InlineData("$.legs[0].keptOnFailure", "unreadableDirectories")]
    [InlineData("$.legs[0].keptOnFailure", "leftAtStop")]
    [InlineData("$.legs[0].failedUnits", "tool")]
    [InlineData("$.legs[0].failedUnits", "units")]
    [InlineData("$.legs[0].failedUnits", "keptGoing")]
    [InlineData("$.legs[0].failedUnits", "stopsAtFirst")]
    [InlineData("$.legs[0].failedUnits.units[0]", "step")]
    [InlineData("$.legs[0].shards", "asked")]
    [InlineData("$.legs[0].shards", "units")]
    [InlineData("$.legs[0].shards", "ran")]
    [InlineData("$.legs[0].shards", "listing")]
    [InlineData("$.legs[0].shards.ran[0]", "index")]
    [InlineData("$.legs[0].shards.ran[0]", "count")]
    [InlineData("$.legs[0].shards.ran[0]", "units")]
    [InlineData("$.legs[0].shards.ran[0]", "seconds")]
    [InlineData("$.legs[0].shards.ran[0]", "verdict")]
    [InlineData("$.legs[0].shards.ran[0].undealt[0]", "name")]
    [InlineData("$.legs[0].shards.whole", "tests")]
    [InlineData("$.legs[0].shards.whole", "seconds")]
    [InlineData("$.legs[0].shards.whole", "verdict")]
    [InlineData("$.legs[0].affected", "leg")]
    [InlineData("$.legs[0].affected", "listed")]
    [InlineData("$.legs[0].affected", "units")]
    [InlineData("$.legs[0].affected", "doubts")]
    [InlineData("$.legs[0].affected", "whole")]
    [InlineData("$.legs[0].affected", "elsewhere")]
    [InlineData("$.legs[0].affected", "unlisted")]
    [InlineData("$.legs[0].affected", "untold")]
    [InlineData("$.legs[0].affected", "again")]
    [InlineData("$.legs[0].affected", "absent")]
    [InlineData("$.legs[0].affected", "gone")]
    [InlineData("$.legs[0].affected", "namedUnits")]
    [InlineData("$.legs[0].affected.units[0]", "name")]
    [InlineData("$.legs[0].affected.units[0]", "source")]
    [InlineData("$.legs[0].affected.units[0]", "tests")]
    [InlineData("$.legs[0].affected.units[0]", "changes")]
    [InlineData("$.legs[0].affected.units[0]", "path")]
    [InlineData("$.legs[0].affected.units[0].changes[0]", "path")]
    [InlineData("$.legs[0].affected.units[0].path[0]", "id")]
    [InlineData("$.legs[0].affected.units[0].path[0]", "name")]
    [InlineData("$.legs[0].affected.units[0].path[0]", "said")]
    [InlineData("$.legs[0].affected.doubts[0]", "kind")]
    [InlineData("$.legs[0].affected.doubts[0]", "path")]
    [InlineData("$.legs[0].affected.doubts[0]", "why")]
    [InlineData("$.legs[0].affected.doubts[0]", "unbounded")]
    [InlineData("$.legs[0].affected.untold[0]", "unit")]
    [InlineData("$.legs[0].affected.untold[0]", "why")]
    [InlineData("$.legs[0].affected.namedUnits[0]", "unit")]
    [InlineData("$.legs[0].affected.namedUnits[0]", "chose")]
    [InlineData("$.legs[0].red", "tests")]
    [InlineData("$.legs[0].red.tests[0]", "name")]
    [InlineData("$.legs[0].red.beyond", "why")]
    [InlineData("$.legs[0].again[0]", "name")]
    [InlineData("$.legs[0].again[0]", "came")]
    [InlineData("$.legs[0].arms[0].held", "run")]
    [InlineData("$.legs[0].arms[0].held", "at")]
    [InlineData("$.legs[0].arms[1].pending", "code")]
    [InlineData("$.legs[0].arms[1].pending", "said")]
    [InlineData("$.legs[0].proofs[0]", "arm")]
    [InlineData("$.legs[0].proofs[0]", "verdict")]
    [InlineData("$.legs[0].proofs[0]", "detail")]
    [InlineData("$.legs[0].proofs[0]", "selected")]
    [InlineData("$.legs[0].proofs[0]", "red")]
    [InlineData("$.legs[0].proofs[0]", "missed")]
    [InlineData("$.legs[0].proofs[0]", "reached")]
    [InlineData("$.legs[0].proofs[0].missed[0]", "test")]
    [InlineData("$.legs[0].proofs[0].reached[0]", "test")]
    [InlineData("$.legs[0].proofs[0].reached[0]", "path")]
    [InlineData("$.legs[0].pendingSweep", "held")]
    [InlineData("$.legs[0].pendingSweep", "swept")]
    [InlineData("$.legs[0].controls[0].ctest.tests[0]", "test")]
    [InlineData("$.legs[0].controls[0].ctest.tests[0]", "cases")]
    [InlineData("$.legs[0].controls[0].ctest.tests[0]", "notApplied")]
    [InlineData("$.legs[0].controls[0].ctest.tests[0].notApplied[0]", "name")]
    [InlineData("$.legs[0].controls[0].ctest.tests[0].notApplied[0]", "value")]
    [InlineData("$.legs[0].logs[0]", "phase")]
    [InlineData("$.legs[0].logs[0]", "file")]
    public void AMemberEveryWriterWrote_LeftOut_IsRefused_SayingWhere(string where, string member)
    {
        var document = JsonNode.Parse(Written)!;

        Assert.True(At(document, where).Remove(member), $"the writer wrote '{member}' at {where}");

        var refused = Assert.Throws<JsonException>(() => LedgerDocument.Read(document.ToJsonString()));

        Assert.Equal($"what must be given is missing: '{member}', at {where}", refused.Message);
    }

    /// <summary>
    /// A ledger 0.5.8 wrote, the first to name a leg's compilers and developer environment, is read as it was written.
    /// </summary>
    [Fact]
    public void ALedgerOf0_5_8_IsRead_ItsCompilersAndDeveloperEnvironmentAsWritten()
    {
        var line = Line(
            """
            {"verdict": "passed", "exitCode": 0, "summary": "1 leg(s) passed", "passed": true, "cancelled": false, "unfinished": [], "complete": true,
             "legs": [{"leg": "windows", "verdict": "passed", "failure": false, "durationSeconds": 95.2, "commandSeconds": 94.1, "overheadSeconds": 1.1,
              "detail": "", "timingsSuspect": false, "timingNotes": [], "testCountDiffers": false,
              "compilers": [{"language": "CXX", "id": "MSVC", "version": "19.44.35207.1"}],
              "developerEnvironment": {"name": "vs2022", "installationPath": "C:\\VS\\2022", "installationVersion": "17.14.36310.24", "toolsVersion": "14.44.35207", "architecture": "amd64"},
              "timings": []}]}
            """);

        Assert.Equal(new CompilerFact("CXX", "MSVC", "19.44.35207.1"), Assert.Single(line.Compilers));
        Assert.Equal(new DeveloperEnvironmentFact("vs2022", @"C:\VS\2022", "17.14.36310.24", "14.44.35207", "amd64"), line.DeveloperEnvironment);
    }

    /// <summary>
    /// A ledger 0.5.12 wrote, the first to name a build's space, is read as it was written: what its workers and copies held,
    /// which it never said, read as not said.
    /// </summary>
    [Fact]
    public void ALedgerOf0_5_12_IsRead_ItsSpaceAsWritten()
    {
        var line = Line(
            """
            {"verdict": "passed", "exitCode": 0, "summary": "1 leg(s) passed", "passed": true, "cancelled": false, "unfinished": [], "complete": true,
             "legs": [{"leg": "arm", "verdict": "passed", "failure": false, "durationSeconds": 1.5, "commandSeconds": 0, "overheadSeconds": 1.5,
              "detail": "removed 8 GiB", "timingsSuspect": false, "timingNotes": [], "testCountDiffers": false, "ranSteps": ["clean"],
              "space": {"directory": "/srv/repo/build/arm64", "buildBytes": 8589934592, "removed": true, "disk": {"freeBytes": 32212254720, "totalBytes": 51539607552, "filesystem": "/"}},
              "timings": []}]}
            """);

        Assert.Equal(new BuildSpace("/srv/repo/build/arm64", 8589934592, Removed: true, new DiskSpace(32212254720, 51539607552, "/")), line.Space);
    }

    /// <summary>
    /// A ledger 0.6.5 wrote, the first to say how a leg's machine took it, is read as it was written: the room it claimed and
    /// what it reclaimed, which it never said, read as not said.
    /// </summary>
    [Fact]
    public void ALedgerOf0_6_5_IsRead_ItsAdmissionAsWritten()
    {
        var line = Line(
            """
            {"verdict": "passed", "exitCode": 0, "summary": "1 leg(s) passed", "passed": true, "cancelled": false, "unfinished": [], "complete": true,
             "legs": [{"leg": "linux", "verdict": "passed", "failure": false, "durationSeconds": 240, "commandSeconds": 40, "overheadSeconds": 200,
              "detail": "", "timingsSuspect": false, "timingNotes": [], "testCountDiffers": false,
              "admission": {"admitted": true, "waitedSeconds": 192.5, "memoryPercent": 71.2, "memory": "71.2% in use (commit 81 GiB of 113.7 GiB)", "record": "/srv/state/heavy.json"},
              "timings": []}]}
            """);

        Assert.Equal(new AdmissionFact(true, 192.5, 71.2, "71.2% in use (commit 81 GiB of 113.7 GiB)", Record: "/srv/state/heavy.json"), line.Admission);
    }

    /// <summary>
    /// A ledger 0.6.14 wrote, the first to name an arm's hold and why it was swept, a sweep's count, a control's ctest entries
    /// and each phase's log, is read as it was written: the paths a reason names, which it never said, read as not said.
    /// </summary>
    [Fact]
    public void ALedgerOf0_6_14_IsRead_ItsArmsSweepControlsAndLogsAsWritten()
    {
        var line = Line(
            """
            {"verdict": "survived", "exitCode": 3, "summary": "1 arm(s) survived", "runId": "20261012-145811-0a1b2c3d", "runDirectory": "/runs/r1",
             "mutationRecord": "/srv/repo/.harness-config/mutations/native.json", "passed": false, "cancelled": false, "unfinished": [], "complete": true,
             "legs": [{"leg": "native", "verdict": "survived", "failure": true, "durationSeconds": 61, "commandSeconds": 60, "overheadSeconds": 1,
              "detail": "1 arm survived", "timingsSuspect": false, "timingNotes": [], "testCountDiffers": false, "records": "/runs/r1/native",
              "logs": [{"phase": "build", "file": "/runs/r1/native/build.log"}],
              "arms": [{"arm": "A-ONE", "verdict": "passed", "failure": false, "detail": "held", "durationSeconds": 0, "declaredCases": 0, "declaredReds": [], "key": "k1",
                        "held": {"run": "20261011-101500-0a1b2c3d", "at": "2026-10-11T10:20:00+00:00"}},
                       {"arm": "A-TWO", "verdict": "survived", "failure": true, "detail": "no test failed", "durationSeconds": 30, "worker": 1, "cases": 4,
                        "declaredCases": 4, "reds": [], "declaredReds": ["charge"], "records": "/runs/r1/native/A-TWO", "key": "k2",
                        "pending": {"code": "files-moved", "said": "its files moved"}}],
              "pendingSweep": {"held": 1, "swept": 1},
              "controls": [{"runner": "ctest", "verdict": "failed", "detail": "1 case failed", "reds": ["charge"], "records": "/runs/r1/native/control",
                            "ctest": {"matched": "by-name", "tests": [{"test": "charge_tests", "cases": ["charge"], "notApplied": [{"name": "ENVIRONMENT", "value": ["TZ"]}]}]}}],
              "timings": []}]}
            """);

        Assert.Equal(new ArmHeld("20261011-101500-0a1b2c3d", new DateTimeOffset(2026, 10, 11, 10, 20, 0, TimeSpan.Zero)), line.Arms[0].Held);
        Assert.Equal(new ArmPending("files-moved", "its files moved"), line.Arms[1].Pending);
        Assert.Equal(new PendingSweep(1, 1), line.PendingSweep);
        Assert.Equivalent(new CtestTestLine("charge_tests", ["charge"], [new NotApplied("ENVIRONMENT", ["TZ"])]), Assert.Single(Assert.Single(line.Controls).Ctest!.Tests), strict: true);
        Assert.Equal(new PhaseLogFile("build", "/runs/r1/native/build.log"), Assert.Single(line.Logs!));
    }

    /// <summary>
    /// A ledger 0.6.15 wrote, the first to say what a leg did with its set-ups, is read as it was written: how one that
    /// failed to come up came down, which it never said, read as not said.
    /// </summary>
    [Fact]
    public void ALedgerOf0_6_15_IsRead_ItsSetUpsAsWritten()
    {
        var line = Line(
            """
            {"verdict": "failed", "exitCode": 1, "summary": "1 leg(s) failed", "passed": false, "cancelled": false, "unfinished": [], "complete": true,
             "legs": [{"leg": "linux", "verdict": "failed", "failure": true, "durationSeconds": 12, "commandSeconds": 10, "overheadSeconds": 2,
              "detail": "set-up 'cache' failed", "timingsSuspect": false, "timingNotes": [], "testCountDiffers": false,
              "setUps": [{"name": "db", "up": "brought-up", "down": "brought-down", "inputs": {"port": "5432"}, "leftRunning": false},
                         {"name": "cache", "up": "failed", "detail": "its up line exited 1", "leftRunning": false}],
              "timings": []}]}
            """);

        Assert.Equivalent(
            new[] { new SetUpFact("db", SetUpFact.BroughtUp, SetUpFact.BroughtDown, Inputs: new Dictionary<string, string> { ["port"] = "5432" }), new SetUpFact("cache", SetUpFact.Failed, Detail: "its up line exited 1") },
            line.SetUps,
            strict: true);
    }

    /// <summary>A ledger 0.6.19 wrote, the first to say what a test invocation kept as failure evidence, is read as it was written.</summary>
    [Fact]
    public void ALedgerOf0_6_19_IsRead_ItsKeptOnFailureAsWritten()
    {
        var line = Line(
            """
            {"verdict": "failed", "exitCode": 1, "summary": "1 leg(s) failed", "passed": false, "cancelled": false, "unfinished": [], "complete": true,
             "legs": [{"leg": "linux", "verdict": "failed", "failure": true, "durationSeconds": 30, "commandSeconds": 29, "overheadSeconds": 1,
              "detail": "1 test failed", "timingsSuspect": false, "timingNotes": [], "testCountDiffers": false, "tailPhase": "test", "logTail": ["boom"],
              "keptOnFailure": {"directory": "~/repo/.harness-config/runs/r1/linux/kept-on-failure", "files": 1, "bytes": 12, "kept": ["Testing/Temporary/LastTest.log"],
                                "refusedOverCap": [], "unreadable": [], "unreadableDirectories": [], "links": [], "namedNothing": ["core.*"], "leftAtStop": []},
              "timings": []}]}
            """);

        Assert.Equivalent(new KeptOnFailure("~/repo/.harness-config/runs/r1/linux/kept-on-failure", 12, ["Testing/Temporary/LastTest.log"], [], [], ["core.*"]), line.KeptOnFailure, strict: true);
    }

    /// <summary>
    /// A ledger 0.6.20 wrote, the first to name the units a build failed to build, is read as it was written: a unit it named
    /// by no source read as named by none, and the lines it could tell no unit's, which it said only where there were any, as 0.
    /// </summary>
    [Fact]
    public void ALedgerOf0_6_20_IsRead_ItsFailedUnitsAsWritten()
    {
        var line = Line(
            """
            {"verdict": "failed", "exitCode": 1, "summary": "1 leg(s) failed", "passed": false, "cancelled": false, "unfinished": [], "complete": true,
             "legs": [{"leg": "linux", "verdict": "failed", "failure": true, "durationSeconds": 30, "commandSeconds": 29, "overheadSeconds": 1,
              "detail": "the build failed", "timingsSuspect": false, "timingNotes": [], "testCountDiffers": false, "tailPhase": "build", "logTail": ["error: x"],
              "failedUnits": {"tool": "ninja", "count": 2, "units": [{"source": "src/a.c", "step": "CMakeFiles/app.dir/a.c.o"}, {"step": "CMakeFiles/app.dir/gen.o"}],
                              "keptGoing": true, "stopsAtFirst": true, "stepsRun": 2, "stepsPlanned": 3, "said": "2 unit(s) failed to build"},
              "timings": []}]}
            """);

        Assert.Equivalent(
            new FailedUnits("ninja", [new FailedUnit("src/a.c", "CMakeFiles/app.dir/a.c.o"), new FailedUnit(null, "CMakeFiles/app.dir/gen.o")], null, KeptGoing: true, StopsAtFirst: true, StepsRun: 2, StepsPlanned: 3),
            line.FailedUnits,
            strict: true);
    }

    /// <summary>The one leg's line <paramref name="document"/> holds, read back.</summary>
    private static LegEntry Line(string document) => LedgerDocument.Read(document)!.Legs!.Single().Entry(said => said);

    /// <summary>The object at <paramref name="where"/> in <paramref name="document"/>: <c>$.legs[0].space.disk</c>, a name and an index a step.</summary>
    private static JsonObject At(JsonNode document, string where)
    {
        var node = document;

        foreach (var step in where["$.".Length..].Split('.'))
        {
            var index = step.IndexOf('[', StringComparison.Ordinal);

            node = node[index < 0 ? step : step[..index]]!;

            if (index >= 0)
            {
                node = node[int.Parse(step[(index + 1)..^1], CultureInfo.InvariantCulture)]!;
            }
        }

        return node.AsObject();
    }
}
