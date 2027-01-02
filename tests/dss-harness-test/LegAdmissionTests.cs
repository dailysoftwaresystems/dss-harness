using NSubstitute;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;

namespace DssHarness.Tests;

/// <summary>
/// A heavy leg waits for its machine to take it: one of the machine's slots, in the dispatch queue's fair order, then the memory
/// in use below the limit - read again after a settle where another leg holds a slot. A unit is served by the fair
/// order. Four worktrees' builds on one machine drove its committed memory to 81 of 113.7 GiB and the process that started
/// them died; the limit of 76% is the one the consumer's own scripts kept, and a slot is held by the process that asked
/// for it, so one that crashed never keeps it.
/// </summary>
public sealed class LegAdmissionTests
{
    /// <summary>
    /// The record of the slot a process runs under is the harness's own, set over its environment as the last layer: spelt as
    /// this tool reads it over one the environment holds in another case, which a system that tells spellings apart would
    /// give the command instead - and the environment is otherwise as it was.
    /// </summary>
    [Fact]
    public void TheProcessSlotsRecord_StandsOverAConfiguredTwin_SpeltAsThisToolReadsIt()
    {
        var environment = LegAdmission.UnderSlot(
            PhaseEnvironment.Layered(new Dictionary<string, string> { ["dssharness_process_slot"] = "configured", ["RH_HOST"] = "host" }),
            "slot-record");

        Assert.Equal(
            [new KeyValuePair<string, string?>(LegAdmission.ProcessSlotVariable, "slot-record"), new KeyValuePair<string, string?>("RH_HOST", "host")],
            environment.OrderBy(pair => pair.Key, StringComparer.Ordinal));
    }

    /// <summary>A machine nothing else builds on takes the leg at once, and its line names the memory it started at.</summary>
    [Fact]
    public async Task AnIdleMachine_TakesALegAtOnce_NamingTheMemoryItStartedAt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("state", "admission.json");
        var clock = new ManualClock();
        var said = new List<string>();

        using (var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(41.25), clock)
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), said), TestContext.Current.CancellationToken))
        {
            Assert.Null(admitted.Refusal);
            Assert.True(admitted.Fact.Admitted);
            Assert.Equal(0, admitted.Fact.WaitedSeconds);
            Assert.Equal(41.3, admitted.Fact.MemoryPercent);
            Assert.Equal("admitted at once, memory 41.3% in use (41.25 of 100 by the test)", admitted.Fact.Describe());
            Assert.Equal("mine", Assert.Single(AdmissionKit.Read(record)).Leg);
        }

        // Given back as the leg's work ends, and the settle skipped: nothing else held a slot.
        Assert.Empty(AdmissionKit.Read(record));
        Assert.Equal(TimeSpan.Zero, clock.Moved);
    }

    /// <summary>
    /// With every slot held the leg waits its turn, saying who holds each - tree, variant, leg, process, run, since - and
    /// is taken once one of them has given its slot back.
    /// </summary>
    [Fact]
    public async Task ALegWaitsItsTurnForASlot_NamingWhoHoldsThem()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var said = new List<string>();
        var first = AdmissionKit.Holder(harness, "first");
        var second = AdmissionKit.Holder(harness, "second");

        AdmissionKit.Write(record, first, second);

        // The first holder gives its slot back while this leg waits, seen within the second.
        var waits = 0;
        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(30), clock, onWait: () =>
        {
            if (++waits == 2)
            {
                AdmissionKit.Write(record, [.. AdmissionKit.Read(record).Where(entry => entry.Leg != "first")]);
                AdmissionKit.Dated(record);
            }
        });

        // No settle: what the settle is for is WhereAnotherLegHoldsASlot_ALegStartsOnlyIfTheMemoryIsStillBelowAfterASettle's.
        using var admitted = await admission.AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 2, settleMost: 0), said), TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(2, admitted.Fact.WaitedSeconds);

        var waiting = Assert.Single(said, line => line.StartsWith("waits for", StringComparison.Ordinal));

        Assert.Contains("one of this machine's 2 heavy-leg slot(s) as tenant 'local/src/mine', 2 leg(s) ahead", waiting, StringComparison.Ordinal);
        Assert.Contains($"'/src/first' variant 'x86_64-gcc-release' on local (leg 'first', test, pid {harness.Identity.CurrentId}, run run-first, since 2026-09-30 16:29:42Z)", waiting, StringComparison.Ordinal);
        Assert.Contains("'/src/second'", waiting, StringComparison.Ordinal);

        // Taken after the other two, and holding one of the two slots with the second.
        Assert.Equal(["second", "mine"], AdmissionKit.Read(record).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A slot given back is taken within the second though the record's date stands still, as it does within one tick of the
    /// file system's clock, however long that lasts and however often the record was looked at under it: what the record
    /// holds tells that it changed. Red where its date tells it (MachineDispatchQueue.RecordOf), though two looks have to
    /// read one date before it counts: the leg then waits out its poll.
    /// </summary>
    /// <param name="givenBack">The wait, a second each, at which the slot is given back.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public async Task ASlotGivenBack_IsTakenWithinTheSecond_ThoughTheRecordsDateStandsStill(int givenBack)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var waits = 0;

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "first"));

        using var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), new ManualClock(), fileSystem: new DatesStandStill(harness.FileSystem), onWait: () =>
        {
            if (++waits == givenBack)
            {
                AdmissionKit.Write(record, [.. AdmissionKit.Read(record).Where(entry => entry.Leg != "first")]);
            }
        }).AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 1, settleMost: 0), []), TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted, admitted.Refusal);
        Assert.Equal((givenBack, givenBack), (admitted.Fact.WaitedSeconds, waits));
    }

    /// <summary>The real file system, save that every file has one date, whoever writes it and whenever.</summary>
    private sealed class DatesStandStill(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override DateTime LastWriteTimeUtc(string path) => new(2026, 12, 24, 9, 0, 0, DateTimeKind.Utc);
    }

    /// <summary>
    /// A leg that waited as long as its machine allows is not taken: its line names what held the slots, it gives its
    /// place back, and nothing of it runs. Never failed: the machine had no room, which says nothing of the code.
    /// </summary>
    [Fact]
    public async Task ALegThatWaitedAsLongAsItsMachineAllows_IsNotTaken_NamingWhatHeldTheSlots()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var said = new List<string>();

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "first"), AdmissionKit.Holder(harness, "second"));

        using var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), clock)
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(pollSeconds: 30, maxWaitMinutes: 2), said), TestContext.Current.CancellationToken);

        Assert.False(admitted.Fact.Admitted);
        Assert.Equal(120, admitted.Fact.WaitedSeconds);
        Assert.StartsWith("not admitted after 2m00s waiting for one of this machine's 2 heavy-leg slot(s), held by '/src/first'", admitted.Refusal, StringComparison.Ordinal);
        Assert.EndsWith($"; the machine's heavy legs are recorded in '{record}'", admitted.Refusal, StringComparison.Ordinal);
        Assert.Equal(record, admitted.Fact.Record);
        Assert.Equal(2, admitted.Fact.Holders?.Count);
        Assert.Equal(["first", "second"], AdmissionKit.Read(record).Select(entry => entry.Leg));
    }

    /// <summary>
    /// Holding a slot, a leg waits for the memory in use to fall below the limit, saying so once, and starts at the
    /// reading that was below it - its caller told each stage of it once, the end as its slot is given back.
    /// </summary>
    [Fact]
    public async Task ALegHoldingASlot_WaitsForTheMemoryToFallBelowTheLimit()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var said = new List<string>();
        var stages = new List<AdmissionTold>();

        var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(84.1, 80, 75.9), clock)
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(pollSeconds: 30), said) with { Told = stages.Add }, TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(60, admitted.Fact.WaitedSeconds);
        Assert.Equal(75.9, admitted.Fact.MemoryPercent);
        Assert.Equal(
            "holds a heavy-leg slot, and waits for the memory 84.1% in use (84.1 of 100 by the test) to fall below 76%",
            Assert.Single(said, line => line.StartsWith("holds", StringComparison.Ordinal)));
        Assert.Equal("admitted after 1m00s, memory 75.9% in use (75.9 of 100 by the test)", said[^1]);

        // Its caller is told each stage, once: the wait on the memory, the start, and - once its slot is given back - the end.
        Assert.Equal([new AdmissionTold(AdmissionStage.Memory), new AdmissionTold(AdmissionStage.Taken)], stages);
        admitted.Dispose();
        admitted.Dispose();
        Assert.Equal([new AdmissionTold(AdmissionStage.Memory), new AdmissionTold(AdmissionStage.Taken), new AdmissionTold(AdmissionStage.Ended)], stages);
    }

    /// <summary>
    /// A leg's caller is told each stage of its admission as it is reached: a wait for a slot, and - the leg not let start
    /// once it waited as long as its machine allows - the admission's end, with no start between.
    /// </summary>
    [Fact]
    public async Task ALegsCaller_IsToldTheWaitForASlot_AndTheEndOfARefusedAdmission()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var stages = new List<AdmissionTold>();

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "first"), AdmissionKit.Holder(harness, "second"));

        using var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), new ManualClock())
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(pollSeconds: 30, maxWaitMinutes: 2), []) with { Told = stages.Add }, TestContext.Current.CancellationToken);

        Assert.False(admitted.Fact.Admitted);
        Assert.Equal([new AdmissionTold(AdmissionStage.Queue, new QueueAhead(DispatchClassName.Heavy, ["local"])), new AdmissionTold(AdmissionStage.Ended)], stages);
    }

    /// <summary>
    /// A leg granted after a wait for a slot is told the queue once, as the wait begins - with the class of the queue and
    /// each tenant ahead in it, again as who stands ahead changes - then Taken as it starts, never before the wait has
    /// ended, and Ended once its admission ends with the slot given back.
    /// </summary>
    [Fact]
    public async Task ALegGrantedAfterItsQueueWait_IsToldTheQueue_ThenTaken_ThenEnded()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var slots = new MachineDispatchQueue(harness.FileSystem, harness.Output, harness.Identity, record, clock: clock);
        var wide = slots.Ask("run-a", "build", "a-1", "local", "/src/a", null, 3, repository: "/src/a");
        var narrow = slots.Ask("run-b", "build", "b-1", "local", "/src/b", null, 3, repository: "/src/b");
        var stages = new List<AdmissionTold>();
        var waits = 0;

        Assert.True(slots.Look(wide).Holding);
        Assert.True(slots.Look(narrow).Holding);

        // The wide holder ends at the first wait - the leg's own rule, allowing one at once, still holds it back behind
        // the narrow - and the narrow at the second: the leg looks after each.
        var admitted = await AdmissionKit.Admission(slots, new ScriptedGauge(30), clock, onWait: () =>
        {
            switch (++waits)
            {
                case 1:
                    wide.Dispose();
                    break;
                case 2:
                    narrow.Dispose();
                    break;
            }

            AdmissionKit.Dated(record);
        }).AdmitAsync(
            AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 1, settleMost: 0), []) with { Told = stages.Add },
            TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(2, admitted.Fact.WaitedSeconds);

        // The queue's telling says who stands ahead, each tenant once, and says so again as the line ahead shortens.
        Assert.Equal(
            [
                new AdmissionTold(AdmissionStage.Queue, new QueueAhead(DispatchClassName.Heavy, ["local/src/a", "local/src/b"])),
                new AdmissionTold(AdmissionStage.Queue, new QueueAhead(DispatchClassName.Heavy, ["local/src/b"])),
                new AdmissionTold(AdmissionStage.Taken),
            ],
            stages);

        admitted.Dispose();
        Assert.Equal([.. stages.Take(3), new AdmissionTold(AdmissionStage.Ended)], stages);
    }

    /// <summary>
    /// A leg holding its slot that waits for room is told the room once, as the wait begins, then Taken as it starts:
    /// the room is a wait of the machine's own, told as the queue's is, and never counted as the leg's run.
    /// </summary>
    [Fact]
    public async Task ALegThatWaitsForRoom_IsToldTheRoomBeforeTaken()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var room = new ScriptedRoom(harness.FileSystem, 40 * AdmissionKit.Gibibyte);
        var stages = new List<AdmissionTold>();
        var waits = 0;

        AdmissionKit.WriteClaims(record, new RoomClaim(AdmissionKit.Holder(harness, "first"), 35 * AdmissionKit.Gibibyte, "/data"));

        var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), new ManualClock(), fileSystem: room, onWait: () =>
        {
            if (++waits == 2)
            {
                AdmissionKit.WriteClaims(record);
            }
        }).AdmitAsync(
            AdmissionKit.Request(AdmissionKit.Rule(settleMost: 0, pollSeconds: 30), [], room: AdmissionKit.Room(10)) with { Told = stages.Add },
            TestContext.Current.CancellationToken);
        using (admitted)
        {
            Assert.True(admitted.Fact.Admitted);
            Assert.Equal(60, admitted.Fact.WaitedSeconds);
            Assert.Equal([new AdmissionTold(AdmissionStage.Room), new AdmissionTold(AdmissionStage.Taken)], stages);
        }
    }

    /// <summary>
    /// A leg about to wait on the memory has WSL's page cache dropped first - memory this machine counts as in use and
    /// could have back - and reads the memory again once what the drop gives back has reached this machine's count, a
    /// minute later at the most: its line says how much was dropped, and the memory before and after, and the leg goes on
    /// from that reading as from any other - here, with no other leg holding a slot and no room to claim, it starts on it.
    /// </summary>
    [Fact]
    public async Task ALegAboutToWaitOnTheMemory_HasWslsPageCacheDropped_AndStartsOnceWhatCameBackReadsBelowTheLimit()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var said = new List<string>();
        var drops = 0;

        using var admitted = await AdmissionKit.Admission(harness, temp.Combine("admission.json"), new ScriptedGauge(93.8, 74.1), new ManualClock())
            .AdmitAsync(
                AdmissionKit.Request(AdmissionKit.Rule(pollSeconds: 30), said) with
                {
                    DropPageCache = _ =>
                    {
                        drops++;
                        return Task.FromResult<PageCacheDrop?>(PageCacheDrop.Dropped(HostId.Wsl("Ubuntu"), 22 * AdmissionKit.Gibibyte));
                    },
                },
                TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(1, drops);
        Assert.Equal(60, admitted.Fact.WaitedSeconds);
        Assert.Equal(74.1, admitted.Fact.MemoryPercent);
        Assert.Equal(
            [
                "holds a heavy-leg slot, and waits for the memory 93.8% in use (93.8 of 100 by the test) to fall below 76%",
                "WSL's page cache was dropped as root in wsl Ubuntu, 22 GiB of it, and 1m00s later the memory read 74.1% in use "
                    + "(74.1 of 100 by the test), from 93.8% in use (93.8 of 100 by the test)",
                "admitted after 1m00s, memory 74.1% in use (74.1 of 100 by the test)",
            ],
            said);
    }

    /// <summary>
    /// WSL's page cache is dropped at most once a minute, whichever leg of the process is about to wait: one asking within
    /// the minute of another's drop waits a poll without one. A drop's minute is cut at what is left of the time the leg
    /// may wait, and its line says how long after the memory was read again.
    /// </summary>
    [Fact]
    public async Task WslsPageCache_IsDroppedAtMostOnceAMinute_WhicheverLegIsAboutToWait()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var said = new List<string>();
        var dropped = new List<TimeSpan>();
        var admission = AdmissionKit.Admission(harness, temp.Combine("admission.json"), new ScriptedGauge(90), clock);

        Task<PageCacheDrop?> DropAsync(CancellationToken token)
        {
            dropped.Add(clock.Moved);
            return Task.FromResult<PageCacheDrop?>(PageCacheDrop.Dropped(HostId.Wsl("Ubuntu"), 0));
        }

        using (var first = await admission.AdmitAsync(
            AdmissionKit.Request(AdmissionKit.Rule(pollSeconds: 30, maxWaitMinutes: 1.5), said, "first") with { DropPageCache = DropAsync },
            TestContext.Current.CancellationToken))
        {
            Assert.False(first.Fact.Admitted);
        }

        said.Clear();

        using var second = await admission.AdmitAsync(
            AdmissionKit.Request(AdmissionKit.Rule(pollSeconds: 30, maxWaitMinutes: 1), said, "second") with { DropPageCache = DropAsync },
            TestContext.Current.CancellationToken);

        Assert.False(second.Fact.Admitted);
        Assert.Equal([TimeSpan.Zero, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(120)], dropped);
        Assert.Equal(
            [
                "holds a heavy-leg slot, and waits for the memory 90.0% in use (90 of 100 by the test) to fall below 76%",
                "WSL's page cache was dropped as root in wsl Ubuntu, 0 bytes of it, and 30s later the memory read 90.0% in use "
                    + "(90 of 100 by the test), from 90.0% in use (90 of 100 by the test)",
            ],
            said);
    }

    /// <summary>
    /// A drop of WSL's page cache that could not be made is said once, however many times it is tried, and one with nothing
    /// to drop says nothing: either way the leg waits as it would have, reading the memory every poll.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADropThatCouldNotBeMade_IsSaidOnce_AndALegWaitsAsItWouldHave(bool failed)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var said = new List<string>();
        var dropped = new List<TimeSpan>();
        const string Why = "WSL's page cache was not dropped: WSL did not say which distributions run (exit 1): Wsl/Service/E_UNEXPECTED";

        using var admitted = await AdmissionKit.Admission(harness, temp.Combine("admission.json"), new ScriptedGauge(90, 90, 90, 90, 70), clock)
            .AdmitAsync(
                AdmissionKit.Request(AdmissionKit.Rule(pollSeconds: 30), said) with
                {
                    DropPageCache = _ =>
                    {
                        dropped.Add(clock.Moved);
                        return Task.FromResult(failed ? PageCacheDrop.NotDropped(Why) : null);
                    },
                },
                TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(120, admitted.Fact.WaitedSeconds);
        Assert.Equal([TimeSpan.Zero, TimeSpan.FromSeconds(60)], dropped);
        Assert.Equal(
            [
                "holds a heavy-leg slot, and waits for the memory 90.0% in use (90 of 100 by the test) to fall below 76%",
                .. failed ? [Why] : Array.Empty<string>(),
                "admitted after 2m00s, memory 70.0% in use (70 of 100 by the test)",
            ],
            said);
    }

    /// <summary>
    /// A long wait says where it stands again at least every five minutes - with the memory in use as read now, and how
    /// long of the time it may wait it has waited - so a wait never goes silent for long: measured, a reader's pipe
    /// passed a line on only once the next one came, and a leg's one line of a 39-minute wait arrived with its admission.
    /// </summary>
    [Fact]
    public async Task ALongWaitForTheMemory_SaysWhereItStandsAgain_EveryFiveMinutes()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var said = new List<string>();

        // Read every 30 seconds: 84.1% at first, 83% for the next 21 reads, then 75.9%.
        double?[] readings = [84.1, .. Enumerable.Repeat<double?>(83, 21), 75.9];

        using var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(readings), clock)
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(pollSeconds: 30), said), TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(
            [
                "holds a heavy-leg slot, and waits for the memory 84.1% in use (84.1 of 100 by the test) to fall below 76%",
                "holds a heavy-leg slot, and still waits for the memory 83.0% in use (83 of 100 by the test) to fall below 76%, after 5m00s of the 1h00m it may wait",
                "holds a heavy-leg slot, and still waits for the memory 83.0% in use (83 of 100 by the test) to fall below 76%, after 10m00s of the 1h00m it may wait",
                "admitted after 11m00s, memory 75.9% in use (75.9 of 100 by the test)",
            ],
            said);
    }

    /// <summary>
    /// A wait for a slot whose holders stay the same says so again at least every five minutes too, naming them, as it
    /// does whenever they change.
    /// </summary>
    [Fact]
    public async Task ALongWaitForASlot_SaysWhoHoldsThemAgain_EveryFiveMinutes()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var said = new List<string>();

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "first"));

        using var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), clock)
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 1, pollSeconds: 60, maxWaitMinutes: 12), said), TestContext.Current.CancellationToken);

        Assert.False(admitted.Fact.Admitted);
        Assert.Collection(
            said,
            line => Assert.StartsWith("waits for one of this machine's 1 heavy-leg slot(s) as tenant 'local/src/mine', 1 leg(s) ahead; held by '/src/first'", line, StringComparison.Ordinal),
            line => Assert.StartsWith("still waits for one of this machine's 1 heavy-leg slot(s), after 5m00s of the 12m00s it may wait, 1 leg(s) ahead; held by '/src/first'", line, StringComparison.Ordinal),
            line => Assert.StartsWith("still waits for one of this machine's 1 heavy-leg slot(s), after 10m00s of the 12m00s it may wait, 1 leg(s) ahead; held by '/src/first'", line, StringComparison.Ordinal));
    }

    /// <summary>
    /// A leg waiting only for slots its own command's legs hold - a WSL leg behind its command's two Windows legs, all
    /// asked for at once by the process that dispatched them - is never refused for that wait, which is certain to end:
    /// it waits them out however long they take, says that they are its own, and is taken when one gives its slot back.
    /// </summary>
    [Fact]
    public async Task ALegWaitingOnlyForItsOwnCommandsLegs_IsNeverRefusedForThatWait()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var said = new List<string>();

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "windows-debug", run: "run-mine"), AdmissionKit.Holder(harness, "windows-release", run: "run-mine"));

        // Its own command's first leg gives its slot back after 90 minutes, half again what the leg may wait.
        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(30), clock, onWait: () =>
        {
            if (clock.Moved >= TimeSpan.FromMinutes(90))
            {
                AdmissionKit.Write(record, [.. AdmissionKit.Read(record).Where(entry => entry.Leg != "windows-debug")]);
            }
        });

        using var admitted = await admission.AdmitAsync(
            AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 2, settleMost: 0, pollSeconds: 60, maxWaitMinutes: 60), said),
            TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted, admitted.Refusal);
        Assert.Equal(90 * 60, admitted.Fact.WaitedSeconds);
        Assert.Contains(said, line => line.StartsWith("waits for one of this machine's 2 heavy-leg slot(s)", StringComparison.Ordinal)
            && line.Contains("its own command's", StringComparison.Ordinal));
    }

    /// <summary>
    /// The wait for slots another command's legs hold still counts, once its own command's legs are no longer all that
    /// holds them: a leg waiting behind a leg of its own and one of another command is refused as it always was.
    /// </summary>
    [Fact]
    public async Task ALegWaitingBehindAnotherCommandsLeg_IsRefused_AsItAlwaysWas()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var said = new List<string>();

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "windows-debug", run: "run-mine"), AdmissionKit.Holder(harness, "theirs"));

        using var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), clock)
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 2, pollSeconds: 60, maxWaitMinutes: 60), said), TestContext.Current.CancellationToken);

        Assert.False(admitted.Fact.Admitted);
        Assert.Equal(60 * 60, admitted.Fact.WaitedSeconds);
        Assert.StartsWith("not admitted after 1h00m waiting for one of this machine's 2 heavy-leg slot(s)", admitted.Refusal, StringComparison.Ordinal);
    }

    /// <summary>
    /// A wait with another command's leg in line ahead counts, though only legs of its own command hold the slots: that
    /// leg takes the next slot given back, and how long it holds it is nothing the leg's own command decides.
    /// </summary>
    [Fact]
    public async Task ALegWithAnotherCommandsLegInLineAhead_IsRefused_ThoughItsOwnHoldTheSlots()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var said = new List<string>();

        AdmissionKit.Write(
            record,
            AdmissionKit.Holder(harness, "windows-debug", run: "run-mine"),
            AdmissionKit.Holder(harness, "windows-release", run: "run-mine"),
            AdmissionKit.Holder(harness, "theirs"));

        // Taken for a wait of its own, it would wait as long as they hold: three hours on, every entry goes, and it is taken.
        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(30), clock, onWait: () =>
        {
            if (clock.Moved >= TimeSpan.FromHours(3))
            {
                AdmissionKit.Write(record);
            }
        });

        using var admitted = await admission.AdmitAsync(
            AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 2, pollSeconds: 60, maxWaitMinutes: 60), said),
            TestContext.Current.CancellationToken);

        Assert.False(admitted.Fact.Admitted);
        Assert.Equal(60 * 60, admitted.Fact.WaitedSeconds);
        Assert.DoesNotContain(said, line => line.Contains("its own command's", StringComparison.Ordinal));
    }

    /// <summary>
    /// A leg waiting for a slot has nothing dropped for it: WSL's page cache is dropped as a leg is about to wait on the
    /// memory, which one holding no slot does not yet do - and it is, once the leg holds one and the memory is above the
    /// limit.
    /// </summary>
    [Fact]
    public async Task ALegWaitingForASlot_HasNothingDropped_UntilItWaitsOnTheMemory()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var dropped = new List<TimeSpan>();

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "theirs"));

        // Their leg gives its slot back ten minutes on; the memory then reads above the limit once, and below it after.
        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(90, 30), clock, onWait: () =>
        {
            if (clock.Moved >= TimeSpan.FromMinutes(10))
            {
                AdmissionKit.Write(record, [.. AdmissionKit.Read(record).Where(entry => entry.Leg != "theirs")]);
            }
        });

        using var admitted = await admission.AdmitAsync(
            AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 1, settleMost: 0, pollSeconds: 60, maxWaitMinutes: 60), []) with
            {
                DropPageCache = _ =>
                {
                    dropped.Add(clock.Moved);
                    return Task.FromResult<PageCacheDrop?>(PageCacheDrop.Dropped(HostId.Wsl("Ubuntu"), 0));
                },
            },
            TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted, admitted.Refusal);
        Assert.Equal([TimeSpan.FromMinutes(10)], dropped);
    }

    /// <summary>
    /// The time a leg spent behind its own command's legs alone is not counted against what it waits for after: fifty
    /// minutes behind its own, then the whole hour it may wait for the memory once it holds the slot, refused at an hour and
    /// fifty minutes, saying what of it did not count.
    /// </summary>
    [Fact]
    public async Task ATimeSpentBehindItsOwnCommandsLegs_IsNotCountedAgainstWhatItWaitsForAfter_SayingSo()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var said = new List<string>();

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "windows-debug", run: "run-mine"));

        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(90), clock, onWait: () =>
        {
            if (clock.Moved == TimeSpan.FromMinutes(50))
            {
                AdmissionKit.Write(record, [.. AdmissionKit.Read(record).Where(entry => entry.Leg != "windows-debug")]);
            }
        });

        using var admitted = await admission.AdmitAsync(
            AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 1, settleMost: 0, pollSeconds: 60, maxWaitMinutes: 60), said),
            TestContext.Current.CancellationToken);

        Assert.False(admitted.Fact.Admitted);
        Assert.Equal(110 * 60, admitted.Fact.WaitedSeconds);
        Assert.StartsWith(
            "not admitted after 1h50m (50m00s of it behind its own command's legs, which does not count): it held a heavy-leg slot, and the memory",
            admitted.Refusal,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg whose time ran out just as the slot passed from another command's leg to its own command's is kept waiting -
    /// that wait is certain to end - and pauses a whole poll between looks while it does: its time spent, a pause cut to
    /// what is left of it would be no pause at all, and the leg would read the machine's record without rest.
    /// </summary>
    [Fact]
    public async Task ALegWhoseTimeRanOutBehindAnotherCommand_ThenWaitsBehindItsOwnLegs_PausesAWholePollBetweenLooks()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var said = new List<string>();
        var looked = new List<TimeSpan>();
        var slots = new MachineDispatchQueue(harness.FileSystem, harness.Output, harness.Identity, record, () =>
        {
            looked.Add(clock.Moved);
            return null;
        });

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "theirs"));

        var admission = new LegAdmission(
            slots,
            new ScriptedGauge(30),
            clock,
            (delay, _) =>
            {
                if (delay <= TimeSpan.Zero)
                {
                    throw new InvalidOperationException($"a pause of {delay} between looks, after {clock.Moved}");
                }

                clock.Advance(delay);

                // The other command's leg hands the slot to one of the leg's own command's as the hour ends, which gives it
                // back a quarter of an hour later.
                if (clock.Moved == TimeSpan.FromMinutes(60))
                {
                    AdmissionKit.Write(record, AdmissionKit.Holder(harness, "windows-debug", run: "run-mine"));
                }
                else if (clock.Moved == TimeSpan.FromMinutes(75))
                {
                    AdmissionKit.Write(record);
                }

                return Task.CompletedTask;
            });

        using var admitted = await admission.AdmitAsync(
            AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 1, settleMost: 0, pollSeconds: 60, maxWaitMinutes: 60), said),
            TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted, admitted.Refusal);
        Assert.Equal(75 * 60, admitted.Fact.WaitedSeconds);

        // One look a minute, and one more within the second of a change of the record.
        Assert.InRange(looked.Count(at => at >= TimeSpan.FromMinutes(60)), 16, 18);
    }

    /// <summary>
    /// A machine that looks rarely - a poll of an hour - still has a waiting leg say where it stands every five minutes,
    /// whatever it waits for: a slot, the memory, a count of the memory that stopped reading, room, or room where the
    /// memory was never read. Each wait before a look is cut at when the wait is next due to say so; cut only at what is
    /// left of the wait, a leg's one line of a 22-minute wait came with its refusal.
    /// </summary>
    [Theory]
    [InlineData("a slot", "still waits for one of this machine's 1 heavy-leg slot(s)")]
    [InlineData("the memory", "holds a heavy-leg slot, and still waits for the memory 83.0% in use (83 of 100 by the test) to fall below 76%")]
    [InlineData("a reading lost", "holds a heavy-leg slot, and still could not read the memory in use again")]
    [InlineData("room", "holds a heavy-leg slot, and still waits for room")]
    [InlineData("room, the memory unread", "holds a heavy-leg slot, and still waits for room")]
    public async Task AMachineThatLooksRarely_StillSaysWhereAWaitStands_EveryFiveMinutes(string waitingFor, string saidAgain)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var said = new List<(TimeSpan At, string Line)>();
        var room = new ScriptedRoom(harness.FileSystem, 40 * AdmissionKit.Gibibyte);
        var forRoom = waitingFor.StartsWith("room", StringComparison.Ordinal);

        if (waitingFor == "a slot")
        {
            AdmissionKit.Write(record, AdmissionKit.Holder(harness, "first"));
        }

        if (forRoom)
        {
            AdmissionKit.WriteClaims(record, new RoomClaim(AdmissionKit.Holder(harness, "first"), 35 * AdmissionKit.Gibibyte, "/data"));
        }

        var gauge = waitingFor switch
        {
            "the memory" => new ScriptedGauge(83),
            "a reading lost" => new ScriptedGauge(90, null),
            "room, the memory unread" => new ScriptedGauge([null]),
            _ => new ScriptedGauge(30),
        };
        var rule = AdmissionKit.Rule(heavyLegs: waitingFor == "a slot" ? 1 : 2, settleMost: 0, pollSeconds: 3600, maxWaitMinutes: 22);
        var request = AdmissionKit.Request(rule, [], room: forRoom ? AdmissionKit.Room(10) : null) with { Progress = line => said.Add((clock.Moved, line)) };

        using var refused = await AdmissionKit.Admission(harness, record, gauge, clock, fileSystem: room).AdmitAsync(request, TestContext.Current.CancellationToken);

        Assert.False(refused.Fact.Admitted);
        Assert.Equal(TimeSpan.FromMinutes(22), clock.Moved);

        // Said as the wait began, and then every five minutes - a reading lost, first as the memory it read, then as lost.
        Assert.Equal([.. Enumerable.Range(0, 5).Select(line => TimeSpan.FromMinutes(5 * line))], said.Select(line => line.At));
        Assert.All(
            said.Skip(waitingFor == "a reading lost" ? 2 : 1),
            line =>
            {
                Assert.StartsWith(saidAgain, line.Line, StringComparison.Ordinal);
                Assert.Contains($", after {line.At.TotalMinutes:0}m00s of the 22m00s it may wait", line.Line, StringComparison.Ordinal);
            });
    }

    /// <summary>
    /// A wait before a look is the machine's poll, cut at what is left of the wait and at when the wait is next due to
    /// say where it stands, counted from when it last did - and nothing where that line is due already, as the time
    /// that passes between a look and its wait can make it: a poll waited out then would hold the line back for as long
    /// as the machine's poll is.
    /// </summary>
    [Theory]
    [InlineData(30, 600, 0, 30)]
    [InlineData(3600, 600, 0, 300)]
    [InlineData(240, 600, 240, 60)]
    [InlineData(240, 600, 60, 240)]
    [InlineData(3600, 120, 0, 120)]
    [InlineData(3600, 120, 240, 60)]
    [InlineData(3600, 600, 300, 0)]
    [InlineData(3600, 600, 301, 0)]
    [InlineData(30, 600, 3600, 0)]
    [InlineData(3600, 0, 0, 0)]
    [InlineData(3600, -1, 0, 0)]
    public void AWaitBeforeALook_IsThePoll_CutAtWhatIsLeft_AndAtWhenItsLineIsDue(int poll, int left, int sinceSaid, int waited)
        => Assert.Equal(
            TimeSpan.FromSeconds(waited),
            LegAdmission.Pause(TimeSpan.FromSeconds(poll), TimeSpan.FromSeconds(left), TimeSpan.FromSeconds(sinceSaid)));

    /// <summary>
    /// A poll that five minutes is no multiple of is cut at when the line is due, counted from the leg's last line and
    /// not from the look before: looking every four minutes, a leg looks at four and again at five, where it says so.
    /// </summary>
    [Fact]
    public async Task APollFiveMinutesIsNoMultipleOf_IsCutAtWhenTheLineIsDue_CountedFromTheLastLine()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var said = new List<TimeSpan>();
        var looked = new List<TimeSpan>();
        var slots = new MachineDispatchQueue(harness.FileSystem, harness.Output, harness.Identity, record, () =>
        {
            looked.Add(clock.Moved);
            return null;
        });

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "first"));

        var rule = AdmissionKit.Rule(heavyLegs: 1, pollSeconds: 240, maxWaitMinutes: 12);
        var request = AdmissionKit.Request(rule, []) with { Progress = _ => said.Add(clock.Moved) };

        using var refused = await AdmissionKit.Admission(slots, new ScriptedGauge(30), clock)
            .AdmitAsync(request, TestContext.Current.CancellationToken);

        Assert.False(refused.Fact.Admitted);
        Assert.Equal([.. new[] { 0, 4, 5, 9, 10, 12 }.Select(minute => TimeSpan.FromMinutes(minute))], looked);
        Assert.Equal([.. new[] { 0, 5, 10 }.Select(minute => TimeSpan.FromMinutes(minute))], said);
    }

    /// <summary>
    /// A settle longer than five minutes is waited whole - the memory is read again only once all of it has passed - the leg
    /// saying every five that it still waits for the start it stands behind, how long it has waited, and how much more. The
    /// neighbour's start is kept nowhere, its record removed: it is waited for from when it is first seen.
    /// </summary>
    [Fact]
    public async Task ASettleLongerThanFiveMinutes_IsWaitedWhole_SayingSoEveryFiveMinutes()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var said = new List<(TimeSpan At, string Line)>();
        var gauge = new ScriptedGauge(60, 70);

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "neighbour"));

        var neighbour = $"{AdmissionKit.Holder(harness, "neighbour").Describe()}, let start when the record no longer says";
        var rule = AdmissionKit.Rule(settleMost: 720, pollSeconds: 3600, maxWaitMinutes: 120);
        var request = AdmissionKit.Request(rule, []) with { Progress = line => said.Add((clock.Moved, line)) };

        using var admitted = await AdmissionKit.Admission(harness, record, gauge, clock).AdmitAsync(request, TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(2, gauge.Reads);
        Assert.Equal(
            [
                (TimeSpan.Zero, $"memory 60.0% in use (60 of 100 by the test); waits for what was let start before it to show in the memory: {neighbour}, 12m00s more at most"),
                (TimeSpan.FromMinutes(5), $"still waits for what was let start before it to show in the memory, after 5m00s of the 2h00m it may wait: {neighbour}, 7m00s more at most"),
                (TimeSpan.FromMinutes(10), $"still waits for what was let start before it to show in the memory, after 10m00s of the 2h00m it may wait: {neighbour}, 2m00s more at most"),
                (TimeSpan.FromMinutes(12), "admitted after 12m00s, memory 70.0% in use (70 of 100 by the test)"),
            ],
            said);
    }

    /// <summary>
    /// Where a leg was let start before it, a reading below the limit is read again after a settle, and the leg starts only
    /// if it still is: two legs taking their slots together would otherwise both start on one reading. One whose reading
    /// rose during the settle goes on waiting, and starts on the first below it: what the neighbour took shows by then.
    /// </summary>
    [Fact]
    public async Task WhereAnotherLegHoldsASlot_ALegStartsOnlyIfTheMemoryIsStillBelowAfterASettle()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var said = new List<string>();

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "neighbour"));

        // Below, then above once the neighbour's build has grown, then below.
        var gauge = new ScriptedGauge(60, 79, 70);

        using var admitted = await AdmissionKit.Admission(harness, record, gauge, clock)
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(settleMost: 20, pollSeconds: 30), said), TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(70, admitted.Fact.MemoryPercent);
        Assert.Equal(3, gauge.Reads);

        // Settled once, and polled once: the neighbour had run longer than a settle by then.
        Assert.Equal(TimeSpan.FromSeconds(20 + 30), clock.Moved);
        Assert.Single(said, line => line.Contains("waits for what was let start before it to show in the memory", StringComparison.Ordinal));
    }

    /// <summary>
    /// Two legs that ask together never both start on one reading, and neither waits for one that has not started: the first
    /// is let start at once, and the second, which holds its slot too, waits for that start alone - and starts as that leg
    /// ends, never once a settle has passed. Red where a slot held is waited for as a start is.
    /// </summary>
    [Fact]
    public async Task OfTwoLegsAskingTogether_OneStartsAtOnce_AndTheOtherAsItEnds()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var said = new List<string>();
        var first = await AdmissionKit.Admission(Starts(harness, record, clock), new ScriptedGauge(60), clock)
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), [], "first"), TestContext.Current.CancellationToken);

        Assert.Equal(0, first.Fact.WaitedSeconds);

        using var second = await AdmissionKit.Admission(Starts(harness, record, clock), new ScriptedGauge(60), clock, onWait: () =>
            {
                if (clock.Moved == TimeSpan.FromSeconds(6))
                {
                    first.Dispose();
                }
            })
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), said, "second"), TestContext.Current.CancellationToken);

        Assert.Equal(6, second.Fact.WaitedSeconds);
        Assert.EndsWith(", let start, 1m30s more at most", said[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg waits for no leg that only holds a slot - it waits itself, for the memory or for room, and took nothing - and,
    /// where a leg came to stand before it and has not started, for that one's start alone, which it then waits to see: of
    /// one that came to stand after it, whatever it starts, it waits for nothing.
    /// </summary>
    [Fact]
    public async Task ALeg_WaitsForTheStartsItStandsBehind_NeverForASlotHeldNorForALaterStart()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var slots = Starts(harness, record, clock);
        using var idle = Place("idle");
        using var before = Place("before");
        using var after = Place("after");
        var said = new List<string>();

        Assert.Empty(slots.StandToStart(before, slots.Look(before).Holders));

        using var mine = await AdmissionKit.Admission(slots, new ScriptedGauge(60), clock, onWait: () =>
            {
                switch (clock.Moved.TotalSeconds)
                {
                    case 1:
                        // It stands behind this leg, which is about to start: so does its start.
                        Assert.Equal(["before", "mine"], slots.StandToStart(after, slots.Look(after).Holders).Select(start => start.Holder.Leg).Order(StringComparer.Ordinal));

                        // Whatever the look it holds found: one that came to hold its slot since stands before it all the same.
                        Assert.Equal(["before", "mine"], slots.StandToStart(after, []).Select(start => start.Holder.Leg).Order(StringComparer.Ordinal));
                        slots.Start(after);
                        break;
                    case 3:
                        slots.Start(before);
                        break;
                    default:
                        break;
                }
            })
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 4, settleMost: 10), said), TestContext.Current.CancellationToken);

        Assert.Equal(13, mine.Fact.WaitedSeconds);
        Assert.Collection(
            said,
            line => Assert.EndsWith($": {before.Entry.Describe()}, about to start", line, StringComparison.Ordinal),
            line => Assert.EndsWith($": {before.Entry.Describe()}, let start, 10s more at most", line, StringComparison.Ordinal),
            line => Assert.StartsWith("admitted after 13s", line, StringComparison.Ordinal));

        SlotPlace Place(string leg)
        {
            var place = slots.Ask($"run-{leg}", "build", leg, "local", $"/src/{leg}", null, 4, repository: $"/src/{leg}");
            Assert.True(slots.Look(place).Holding);
            return place;
        }
    }

    /// <summary>
    /// A start dated ahead of this process's time of day - which a machine steps back - is waited for a settle from when it
    /// is first seen, never for as long as the clock was stepped; one longer ago than a settle, for nothing.
    /// </summary>
    /// <param name="ago">How many seconds ago the start is dated.</param>
    /// <param name="waited">How many it is waited for.</param>
    [Theory]
    [InlineData(-3600, 90)]
    [InlineData(0, 90)]
    [InlineData(60, 30)]
    [InlineData(90, 0)]
    [InlineData(3600, 0)]
    public async Task AStart_IsWaitedForWhatIsLeftOfItsSettle_WhateverTheTimeOfDayWasSetTo(int ago, int waited)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var earlier = new ManualClock(clock.GetUtcNow() - TimeSpan.FromSeconds(ago));

        using var first = await AdmissionKit.Admission(Starts(harness, record, earlier), new ScriptedGauge(60), earlier)
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), [], "first"), TestContext.Current.CancellationToken);
        using var second = await AdmissionKit.Admission(Starts(harness, record, clock), new ScriptedGauge(60), clock)
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), [], "second"), TestContext.Current.CancellationToken);

        Assert.Equal(waited, second.Fact.WaitedSeconds);
    }

    /// <summary>
    /// A leg in line sees a slot given back within a second, however long its machine's poll is. Red where it looks only once
    /// the poll has passed (LegAdmission's PauseInLineAsync).
    /// </summary>
    [Fact]
    public async Task ASlotGivenBack_IsTakenWithinASecond_WhateverThePoll()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "first", slots: 1));

        using var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(10), clock, onWait: () =>
            {
                if (clock.Moved == TimeSpan.FromSeconds(4))
                {
                    AdmissionKit.Write(record, [.. AdmissionKit.Read(record).Skip(1)]);
                    File.SetLastWriteTimeUtc(record, DateTime.UtcNow.AddSeconds(5));
                }
            })
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 1, pollSeconds: 3600), []), TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(4, admitted.Fact.WaitedSeconds);
    }

    /// <summary>
    /// What is kept of the legs' starts is a file of its own: the slots' record holds what a build before this one reads,
    /// and nothing more, and one that cannot be read refuses the leg, naming it.
    /// </summary>
    [Fact]
    public async Task WhatIsKeptOfTheStarts_IsAFileOfItsOwn_WhichRefusesALegWhereItCannotBeRead()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock());

        using (await admission.AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), []), TestContext.Current.CancellationToken))
        {
            Assert.DoesNotContain("started", await File.ReadAllTextAsync(record, TestContext.Current.CancellationToken), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("\"startedUtc\"", await File.ReadAllTextAsync(MachineDispatchQueue.StartsPathFor(record), TestContext.Current.CancellationToken), StringComparison.Ordinal);
        }

        await File.WriteAllTextAsync(MachineDispatchQueue.StartsPathFor(record), "{", TestContext.Current.CancellationToken);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => admission.AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), []), TestContext.Current.CancellationToken));

        Assert.Contains(MachineDispatchQueue.StartsPathFor(record), refused.Message, StringComparison.Ordinal);
        Assert.Empty(AdmissionKit.Read(record));
    }

    /// <summary>
    /// A leg whose runs before say what it takes is waited for by that, never by a settle: the next starts at once where the
    /// reading, what the legs let start are still to take and its own peak come below the limit, its line saying what it
    /// takes - and where they do not it waits, for that leg to take its memory and the reading to show it, or to end.
    /// </summary>
    /// <param name="takes">What the leg takes by its runs before, in GiB of a machine that gives 100.</param>
    /// <param name="waits">Whether it waits.</param>
    [Theory]
    [InlineData(10, false)]
    [InlineData(20, true)]
    public async Task ALegWithRunsKept_StartsByWhatItAndTheLegsLetStartTake_NeverByASettle(int takes, bool waits)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var slots = Starts(harness, record, clock);
        var said = new List<string>();
        var request = AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 4, maxMemoryPercent: 76), said);

        using var before = slots.Ask("run-before", "build", "before", "local", "/src/before", null, 4, repository: "/src/before");
        Assert.True(slots.Look(before).Holding);
        slots.Start(before, 30 * AdmissionKit.Gibibyte);

        using (var kept = slots.Ask("run-kept", request.Command, request.Leg, "local", request.Tree, request.Variant, 4, repository: request.Repository))
        {
            slots.KeepPeak(kept, takes * AdmissionKit.Gibibyte, whole: true, expected: null);
        }

        var took = false;

        // It takes its memory as the reading is made, which does not show it yet: its claim holds for that reading still.
        var gauge = new ScriptedGauge(35, 55)
        {
            Whole = 100 * AdmissionKit.Gibibyte,
            OnRead = () =>
            {
                if (waits && !took)
                {
                    slots.Took(before, 30 * AdmissionKit.Gibibyte);
                    took = true;
                }
            },
        };

        using var mine = await AdmissionKit.Admission(slots, gauge, clock).AdmitAsync(request, TestContext.Current.CancellationToken);


        // Told in the record of the starts that the other took its memory, it looks again at its next second, never a poll later.
        Assert.Equal(waits ? LegAdmission.LooksEvery.TotalSeconds : 0, mine.Fact.WaitedSeconds);
        Assert.EndsWith($", and it takes ~{DiskSpace.Size(takes * AdmissionKit.Gibibyte)} by its runs before", mine.Fact.Memory, StringComparison.Ordinal);
        Assert.Equal(waits, said.Exists(line => line.Contains($"~{DiskSpace.Size(30 * AdmissionKit.Gibibyte)} still to be taken by {before.Entry.Describe()}", StringComparison.Ordinal)));
        Assert.DoesNotContain(said, line => line.Contains("to show in the memory", StringComparison.Ordinal));
    }

    /// <summary>
    /// A leg whose own peak does not fit beside the legs that run waits until they end, and alone starts whatever it took
    /// before: waiting then would free nothing.
    /// </summary>
    [Fact]
    public async Task ALegWhosePeakFitsBesideNoOther_StartsAsTheyEnd()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var slots = Starts(harness, temp.Combine("admission.json"), clock);
        var request = AdmissionKit.Request(AdmissionKit.Rule(maxMemoryPercent: 76), []);
        var before = slots.Ask("run-before", "build", "before", "local", "/src/before", null, 2, repository: "/src/before");

        Assert.True(slots.Look(before).Holding);
        slots.Start(before, AdmissionKit.Gibibyte);

        using (var kept = slots.Ask("run-kept", request.Command, request.Leg, "local", request.Tree, request.Variant, 2, repository: request.Repository))
        {
            slots.KeepPeak(kept, 90 * AdmissionKit.Gibibyte, whole: true, expected: null);
        }

        using var mine = await AdmissionKit.Admission(slots, new ScriptedGauge(20) { Whole = 100 * AdmissionKit.Gibibyte }, clock, onWait: () =>
            {
                if (clock.Moved == TimeSpan.FromSeconds(4))
                {
                    before.Dispose();
                }
            })
            .AdmitAsync(request, TestContext.Current.CancellationToken);

        Assert.InRange(mine.Fact.WaitedSeconds, 4, AdmissionSettings.DefaultPollSeconds);
    }

    /// <summary>
    /// A leg held back for the memory it takes itself keeps its number while it waits: a leg that comes later, however small,
    /// waits behind it, and so does a unit asking not to settle, each to the end of its own wait - or a stream of small ones
    /// would pass it for ever. One of a command that runs within a leg let start before does not, for that leg would wait for it.
    /// </summary>
    /// <param name="settles">Whether the later leg asks to settle.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALegHeldBackForItsOwnMemory_IsPassedByNoneThatComesLater_ButOneItWaitsFor(bool settles)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var slots = Starts(harness, temp.Combine("admission.json"), clock);
        var gauge = new ScriptedGauge(20) { Whole = 100 * AdmissionKit.Gibibyte };
        var rule = AdmissionKit.Rule(heavyLegs: 9, maxMemoryPercent: 76);
        var said = new List<string>();
        var request = AdmissionKit.Request(rule, said, "large");
        var before = slots.Ask("run-before", "build", "before", "local", "/src/before", null, 9, repository: "/src/before");

        Assert.True(slots.Look(before).Holding);
        slots.Start(before, AdmissionKit.Gibibyte);

        using (var kept = slots.Ask("run-kept", request.Command, request.Leg, "local", request.Tree, request.Variant, 9, repository: request.Repository))
        {
            slots.KeepPeak(kept, 60 * AdmissionKit.Gibibyte, whole: true, expected: null);
        }

        Admission? passed = null;
        Admission? inner = null;
        Task? asked = null;

        using var large = await AdmissionKit.Admission(slots, gauge, clock, onWait: () =>
            {
                asked ??= AskLaterAsync();
            })
            .AdmitAsync(request, TestContext.Current.CancellationToken);

        Assert.NotNull(asked);
        await asked;
        Assert.NotNull(passed);
        Assert.NotNull(inner);
        Assert.False(passed.Fact.Admitted);
        Assert.Contains("run run-large, ", passed.Refusal, StringComparison.Ordinal);
        Assert.EndsWith(", which waits for the memory it takes itself", passed.Refusal, StringComparison.Ordinal);
        Assert.True(inner.Fact.Admitted, inner.Refusal);
        Assert.Equal(0, inner.Fact.WaitedSeconds);
        Assert.True(large.Fact.Admitted, large.Refusal);
        Assert.Contains(said, line => line.StartsWith("holds a heavy-leg slot, and waits for the memory", StringComparison.Ordinal));

        // While the large one waits, a small one and one within the leg it waits for ask; then that one and its own end.
        async Task AskLaterAsync()
        {
            var small = AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 9, maxMemoryPercent: 76, maxWaitMinutes: 2), [], "small") with { Settle = settles };

            passed = await AdmissionKit.Admission(slots, gauge, new ManualClock()).AdmitAsync(small, TestContext.Current.CancellationToken);
            inner = await AdmissionKit.Admission(slots, gauge, new ManualClock(), within: HeavyLegTold.Of(slots.Location, before.Entry))
                .AdmitAsync(AdmissionKit.Request(rule, [], "within") with { Settle = settles }, TestContext.Current.CancellationToken);
            inner.Dispose();
            before.Dispose();
        }
    }

    /// <summary>
    /// A command of this tool that a heavy leg's work starts never waits for that leg, which waits for it: one of its legs at a
    /// time runs under that leg's slot, the next as it ends, though the machine takes one heavy leg at once, and neither the
    /// leg's start nor what it is still to take of the memory holds them back. A leg of any other command waits for the slot
    /// till the leg gives it back.
    /// </summary>
    [Fact]
    public async Task ACommandWithinALeg_RunsItsLegsUnderThatLegsSlot_OneAtATime_AndWaitsForNothingOfIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var slots = Starts(harness, temp.Combine("admission.json"), clock);
        var gauge = new ScriptedGauge(20) { Whole = 100 * AdmissionKit.Gibibyte };
        var rule = AdmissionKit.Rule(heavyLegs: 1, maxMemoryPercent: 76, maxWaitMinutes: 5);
        var token = TestContext.Current.CancellationToken;
        var asked = AdmissionKit.Request(rule, [], "outer");

        using (var kept = slots.Ask("run-kept", asked.Command, asked.Leg, "local", asked.Tree, asked.Variant, 1, repository: asked.Repository))
        {
            slots.KeepPeak(kept, 70 * AdmissionKit.Gibibyte, whole: true, expected: null);
        }

        var outer = await AdmissionKit.Admission(slots, gauge, clock).AdmitAsync(asked, token);
        string told;

        using (outer.Tells())
        {
            Assert.Equal(LegAdmission.HeavyLegVariable, ChildrenTold.Current?.Key);
            told = ChildrenTold.Current!.Value.Value;
        }

        Assert.Null(ChildrenTold.Current);

        var first = await AdmissionKit.Admission(slots, gauge, clock, within: told).AdmitAsync(AdmissionKit.Request(rule, [], "first"), token);

        Assert.True(first.Fact.Admitted, first.Refusal);
        Assert.Equal(0, first.Fact.WaitedSeconds);
        Assert.Equal([("outer", true), ("first", true)], slots.Line().Select(standing => (standing.Entry.Leg, standing.HoldsSlot)));

        var from = clock.Moved;

        using var second = await AdmissionKit.Admission(slots, gauge, clock, within: told, onWait: () =>
            {
                if (clock.Moved - from == TimeSpan.FromSeconds(4))
                {
                    first.Dispose();
                }
            })
            .AdmitAsync(AdmissionKit.Request(rule, [], "second"), token);

        Assert.True(second.Fact.Admitted, second.Refusal);
        Assert.InRange(second.Fact.WaitedSeconds, 4, AdmissionSettings.DefaultPollSeconds);

        using var other = await AdmissionKit.Admission(slots, gauge, clock).AdmitAsync(AdmissionKit.Request(rule, [], "other"), token);

        Assert.False(other.Fact.Admitted);

        outer.Dispose();
    }

    /// <summary>
    /// The variable is text from outside: one that holds what this tool did not write - no JSON, JSON of another shape, a member
    /// left out, a string that is no text, a nesting deeper than the framework reads - is no leg and ends nothing. The leg
    /// waits as any other, and says so once as it asks, never the value.
    /// </summary>
    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"Record\":7}")]
    [InlineData("{\"ProcessId\":7,\"RunId\":\"r\",\"Leg\":\"l\"}")]
    [InlineData("{\"Record\":\"\\ud800\",\"ProcessId\":7,\"RunId\":\"r\",\"Leg\":\"l\"}")]
    [InlineData("deep")]
    public async Task AVariableThisToolDidNotWrite_IsNoLeg_AndTheLegSaysSoOnce(string told)
    {
        using var temp = new TempDirectory();
        var slots = AdmissionKit.Slots(new HarnessFactory(), temp.Combine("admission.json"));
        var value = told == "deep" ? new string('[', 200) + new string(']', 200) : told;
        var rule = AdmissionKit.Rule(heavyLegs: 1, maxWaitMinutes: 1);
        var token = TestContext.Current.CancellationToken;
        List<string> said = [];

        using var holder = await AdmissionKit.Admission(slots, new ScriptedGauge(20), new ManualClock()).AdmitAsync(AdmissionKit.Request(rule, [], "holder"), token);
        using var asked = await AdmissionKit.Admission(slots, new ScriptedGauge(20), new ManualClock(), within: value).AdmitAsync(AdmissionKit.Request(rule, said, "asked"), token);

        Assert.True(holder.Fact.Admitted, holder.Refusal);
        Assert.False(asked.Fact.Admitted);
        Assert.Single(said, line => line.Contains($"runs within no leg: what {LegAdmission.HeavyLegVariable} holds is nothing this tool wrote", StringComparison.Ordinal));
        Assert.DoesNotContain(said, line => line.Contains(value, StringComparison.Ordinal));
    }

    /// <summary>
    /// Two legs that each run this tool never have their inner legs wait for each other's outer one, which waits for its own:
    /// an inner leg starts whatever the memory in use, what the other outer leg is still to take and what it takes itself, and
    /// whatever room is claimed. The room it needs is claimed all the same.
    /// </summary>
    [Fact]
    public async Task TheLegsWithinTwoLegs_NeverWaitForEachOthersOuterOne()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var room = new ScriptedRoom(harness.FileSystem, 50 * AdmissionKit.Gibibyte);
        var slots = new MachineDispatchQueue(room, harness.Output, harness.Identity, record, clock: clock);
        var gauge = new ScriptedGauge(99) { Whole = 100 * AdmissionKit.Gibibyte };
        var rule = AdmissionKit.Rule(heavyLegs: 2, maxMemoryPercent: 76);
        var token = TestContext.Current.CancellationToken;
        using var one = Outer("one");
        using var two = Outer("two");
        using var withinOne = await WithinAsync(one, "within-one");
        using var withinTwo = await WithinAsync(two, "within-two");

        Assert.Equal((true, 0), (withinOne.Fact.Admitted, withinOne.Fact.WaitedSeconds));
        Assert.Equal((true, 0), (withinTwo.Fact.Admitted, withinTwo.Fact.WaitedSeconds));
        Assert.Equal(TimeSpan.Zero, clock.Moved);
        Assert.Equal(["one", "two", "within-one", "within-two"], AdmissionKit.ReadClaims(record).Select(claim => claim.Holder.Leg));

        // Each outer leg's place, let start with what it takes known and its room claimed.
        SlotPlace Outer(string leg)
        {
            var place = slots.Ask($"run-{leg}", "run", leg, "local", $"/src/{leg}", null, 2, repository: $"/src/{leg}");

            Assert.True(slots.Look(place).Holding);
            slots.Start(place, 30 * AdmissionKit.Gibibyte);
            Assert.True(slots.Claim(place, AdmissionKit.Room(40, leg), takeUnread: true, whatever: true).Fits);
            return place;
        }

        async Task<Admission> WithinAsync(SlotPlace outer, string leg)
        {
            var request = AdmissionKit.Request(rule, [], leg, AdmissionKit.Room(40, leg));

            using (var kept = slots.Ask("run-kept", request.Command, request.Leg, "local", request.Tree, request.Variant, 2, repository: request.Repository))
            {
                slots.KeepPeak(kept, 50 * AdmissionKit.Gibibyte, whole: true, expected: null);
            }

            return await AdmissionKit.Admission(slots, gauge, clock, within: HeavyLegTold.Of(slots.Location, outer.Entry)).AdmitAsync(request, token);
        }
    }

    /// <summary>
    /// A leg within another waits for no start: not for a small leg that stands behind a large one held back until the outer
    /// leg ends, which each would else wait for in turn, the outer leg for this one.
    /// </summary>
    [Fact]
    public async Task ALegWithinAnother_NeverWaitsForALegThatStandsBehindOneHeldBackForTheOuter()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var slots = Starts(harness, temp.Combine("admission.json"), clock);
        using var outer = Place("outer");
        using var large = Place("large");
        using var small = Place("small");

        slots.Start(outer);
        Assert.Equal(["outer"], slots.StandToStart(large, []).Select(start => start.Holder.Leg));
        slots.HoldBack(large);
        Assert.Equal(["outer", "large"], slots.StandToStart(small, []).Select(start => start.Holder.Leg));

        using var within = await AdmissionKit.Admission(slots, new ScriptedGauge(20) { Whole = 100 * AdmissionKit.Gibibyte }, clock, within: HeavyLegTold.Of(slots.Location, outer.Entry))
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 3), [], "within"), TestContext.Current.CancellationToken);

        Assert.True(within.Fact.Admitted, within.Refusal);
        Assert.Equal(0, within.Fact.WaitedSeconds);

        SlotPlace Place(string leg)
        {
            var place = slots.Ask($"run-{leg}", "build", leg, "local", $"/src/{leg}", null, 3, repository: $"/src/{leg}");

            Assert.True(slots.Look(place).Holding);
            return place;
        }
    }

    /// <summary>
    /// The legs within another take that leg's slot in turn and none of the machine's, though one is free, for as long as that
    /// leg stands: once it has gone, one that waits is a leg like any other.
    /// </summary>
    [Fact]
    public void ALegWithinAnother_TakesThatLegsSlotAlone_WhileThatLegStands()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var slots = Starts(harness, temp.Combine("admission.json"), new ManualClock());
        var outer = Place("outer", null);

        Assert.True(slots.Look(outer).Holding);

        using var first = Place("first", outer);
        using var second = Place("second", outer);

        Assert.True(slots.Look(first).Holding);

        var waits = slots.Look(second);

        Assert.Equal((false, outer.Entry), (waits.Holding, waits.Lender));
        Assert.Equal([first.Entry], waits.InLineAhead);
        Assert.Equal([("outer", true), ("first", true), ("second", false)], slots.Line().Select(standing => (standing.Entry.Leg, standing.HoldsSlot)));

        outer.Dispose();

        var alone = slots.Look(second);

        Assert.Equal((true, null), (alone.Holding, alone.Lender));

        SlotPlace Place(string leg, SlotPlace? within)
            => slots.Ask(
                $"run-{leg}", "build", leg, "local", $"/src/{leg}", null, 9, repository: $"/src/{leg}",
                under: within is null ? null : HeavyLegTold.Read(HeavyLegTold.Of(slots.Location, within.Entry)));
    }

    /// <summary>
    /// What a leg takes that runs within another is in what that one takes, all it starts counted: a third leg is held to it
    /// once, never twice, where the outer leg's is known, and to the inner one's where it is not.
    /// </summary>
    /// <param name="known">Whether what the outer leg takes is known.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatALegWithinAnotherTakes_IsCountedOnce(bool known)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var slots = Starts(harness, temp.Combine("admission.json"), new ManualClock());
        using var outer = Place("outer", null);
        using var inner = Place("inner", outer);
        using var third = Place("third", null);

        slots.Start(outer, known ? 50 * AdmissionKit.Gibibyte : null);
        slots.Start(inner, 40 * AdmissionKit.Gibibyte);

        Assert.Equal(known ? ["outer"] : ["inner", "outer"], slots.LetStart(third).Select(start => start.Holder.Leg).Order(StringComparer.Ordinal));

        SlotPlace Place(string leg, SlotPlace? within)
            => slots.Ask(
                $"run-{leg}", "build", leg, "local", $"/src/{leg}", null, 9, repository: $"/src/{leg}",
                under: within is null ? null : HeavyLegTold.Read(HeavyLegTold.Of(slots.Location, within.Entry)));
    }

    /// <summary>A leg is weighed by its runs of the work it runs now alone: one of its runs of another says nothing of it.</summary>
    /// <param name="work">What it ran before.</param>
    /// <param name="weighed">Whether it is weighed by that.</param>
    [Theory]
    [InlineData("filtered", true)]
    [InlineData("whole", false)]
    public async Task ALeg_IsWeighedByItsRunsOfTheWorkItRuns(string work, bool weighed)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var slots = Starts(harness, temp.Combine("admission.json"), clock);
        var request = AdmissionKit.Request(AdmissionKit.Rule(), []) with { Work = "filtered" };

        using (var kept = slots.Ask("run-kept", request.Command, request.Leg, "local", request.Tree, request.Variant, 2, repository: request.Repository, work: work))
        {
            slots.KeepPeak(kept, AdmissionKit.Gibibyte, whole: true, expected: null);
        }

        using var mine = await AdmissionKit.Admission(slots, new ScriptedGauge(20) { Whole = 100 * AdmissionKit.Gibibyte }, clock).AdmitAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(weighed, mine.Fact.Memory!.Contains("by its runs before", StringComparison.Ordinal));
    }

    /// <summary>
    /// A leg that asks its machine again, its slot given back while another run held what it builds in, goes on from what it
    /// waited: its line says the whole, and the time it may wait is over the whole.
    /// </summary>
    [Fact]
    public async Task ALegThatAsksAgain_GoesOnFromWhatItWaited()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var waited = new AdmissionWaited();
        var request = AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 1, maxWaitMinutes: 1), []) with { Waited = waited };

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "first", slots: 1));

        using (await AdmissionKit.Admission(harness, record, new ScriptedGauge(10), clock, onWait: () =>
            {
                if (clock.Moved == TimeSpan.FromSeconds(40))
                {
                    AdmissionKit.Write(record, [.. AdmissionKit.Read(record).Skip(1)]);
                    File.SetLastWriteTimeUtc(record, DateTime.UtcNow.AddSeconds(5));
                }
            }).AdmitAsync(request, TestContext.Current.CancellationToken))
        {
            Assert.Equal(40, waited.Whole.TotalSeconds);
        }

        clock.Advance(TimeSpan.FromHours(1));

        using (var again = await AdmissionKit.Admission(harness, record, new ScriptedGauge(10), clock).AdmitAsync(request, TestContext.Current.CancellationToken))
        {
            Assert.Equal(40, again.Fact.WaitedSeconds);
        }

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "first", slots: 1));

        var from = clock.Moved;
        using var refused = await AdmissionKit.Admission(harness, record, new ScriptedGauge(10), clock).AdmitAsync(request, TestContext.Current.CancellationToken);

        Assert.False(refused.Fact.Admitted);
        Assert.Equal(20, (clock.Moved - from).TotalSeconds);
        Assert.Equal(60, refused.Fact.WaitedSeconds);
    }

    /// <summary>
    /// What a leg takes is the most of its newest runs in its own tree, and of its repository's other trees only where it
    /// never ran in its own; never another repository's, nor another variant's. A run that did not reach its end is kept only
    /// where it took more, and never first.
    /// </summary>
    [Fact]
    public void WhatALegTakes_IsTheMostOfItsRunsKept_InItsTreeFirst_AndNeverLessForARunThatFailed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var peaks = new UnitPeaks(harness.FileSystem, harness.Output, temp.Combine("admission.peaks"));
        var name = new PeakName("/src/one", "build", "gcc", "x86_64-gcc-debug");
        var tree = temp.Path;
        var other = temp.Combine("other");
        var at = new DateTimeOffset(2026, 12, 22, 8, 0, 0, TimeSpan.Zero);

        Directory.CreateDirectory(other);
        peaks.Record(name, tree, 5, whole: false, at);
        Assert.Null(peaks.Expected(name, tree));

        peaks.Record(name, tree, 40, whole: true, at);
        peaks.Record(name, tree, 20, whole: false, at.AddMinutes(1));
        peaks.Record(name, other, 90, whole: true, at.AddMinutes(2));
        Assert.Equal(40, peaks.Expected(name, tree));
        Assert.Equal(90, peaks.Expected(name, temp.Combine("new")));
        Assert.Null(peaks.Expected(name with { Repository = "/src/two" }, tree));
        Assert.Null(peaks.Expected(name with { Variant = "x86_64-gcc-release" }, tree));
        Assert.Null(peaks.Expected(name with { Work = "filtered" }, tree));

        peaks.Record(name, tree, 60, whole: false, at.AddMinutes(3));
        Assert.Equal(60, peaks.Expected(name, tree));

        for (var run = 0; run < UnitPeaks.Kept; run++)
        {
            peaks.Record(name, tree, 30, whole: true, at.AddMinutes(4 + run));
        }

        Assert.Equal(30, peaks.Expected(name, tree));
        Assert.Equal(90, peaks.Expected(name, other));
    }

    /// <summary>
    /// A leg none of whose runs did this work is weighed by a guess: the most any other work of its leg took, else the most any leg of its repository did, and
    /// never another repository's. Its own runs, once one is kept, are what it is weighed by, however much less.
    /// </summary>
    [Fact]
    public void ALegWithoutARunOfItsWork_IsWeighedByAGuess()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var peaks = new UnitPeaks(harness.FileSystem, harness.Output, temp.Combine("admission.peaks"));
        var name = new PeakName("/src/one", "test", "gcc", "x86_64-gcc-debug", "affected");
        var tree = temp.Path;
        var at = new DateTimeOffset(2026, 12, 29, 8, 0, 0, TimeSpan.Zero);

        Assert.Null(peaks.Weighed(name, tree));

        peaks.Record(name with { Repository = "/src/two" }, tree, 900, whole: true, at);
        Assert.Null(peaks.Weighed(name, tree));

        peaks.Record(name with { Unit = "clang" }, tree, 70, whole: true, at);
        Assert.Equal((70L, true), Of(peaks.Weighed(name, tree)));

        peaks.Record(name with { Work = "whole" }, tree, 50, whole: true, at);
        peaks.Record(name with { Command = "build", Work = "" }, tree, 40, whole: true, at);
        Assert.Equal((50L, true), Of(peaks.Weighed(name, tree)));

        peaks.Record(name, tree, 5, whole: true, at);
        Assert.Equal(new PeakWeight(5, "by its runs before", Guess: false), peaks.Weighed(name, tree));

        static (long, bool) Of(PeakWeight? weight) => (weight!.Bytes, weight.Guess);
    }

    /// <summary>
    /// The memory of a leg is at rest once it has not grown by a tenth for the settle's least, and grows again as its tests do after its build: each told once.
    /// </summary>
    [Fact]
    public void MemoryRests_OnceItHasNotGrown_AndIsToldAgainWhereItGrows()
    {
        var growth = new MemoryGrowth(TimeSpan.FromSeconds(15));

        Assert.Null(Look(0, 60));
        Assert.Equal((100, false), Look(100, 61));
        Assert.Null(Look(105, 70));
        Assert.Equal((200, false), Look(200, 75));
        Assert.Null(Look(210, 89));
        Assert.Equal((200, true), Look(210, 90));
        Assert.Null(Look(215, 500));
        Assert.Equal((900, false), Look(900, 501));
        Assert.Equal((900, true), Look(900, 516));

        (long, bool)? Look(long peak, int seconds) => growth.Look(peak, TimeSpan.FromSeconds(seconds));
    }

    /// <summary>
    /// A leg let start on a guess is waited for by none that fits beside that guess, and by one that does not for as long as its memory grows, at most a settle; a leg
    /// nothing is known of is waited for only until its memory rests. And where the first on a guess grew far past it, the next is weighed by that. Red where each is
    /// waited for a whole settle.
    /// </summary>
    /// <param name="guess">What the leg let start is guessed to take, in GiB of 100; none where nothing says.</param>
    /// <param name="holds">What it already holds as the next asks.</param>
    /// <param name="rests">After how many seconds it rests; it never does where 0.</param>
    /// <param name="waits">How long the next, which is guessed to take 5 GiB, waits at 40 % in use with a limit of 76.</param>
    /// <param name="restsWith">What it holds as it rests, in GiB: far less than its guess, it has not begun what that is of.</param>
    [Theory]
    [InlineData(20, 0, 0, 0)]
    [InlineData(37, 0, 10, 10, 20)]
    [InlineData(35, 0, 10, AdmissionSettings.DefaultSettleMostSeconds)]
    [InlineData(35, 0, 0, AdmissionSettings.DefaultSettleMostSeconds)]
    [InlineData(null, 0, 10, 10)]
    [InlineData(null, 0, 0, AdmissionSettings.DefaultSettleMostSeconds)]
    [InlineData(5, 30, 0, 0)]
    [InlineData(5, 37, 0, int.MaxValue)]
    public async Task ALegLetStartOnAGuess_IsWaitedForOnlyWhereItMatters(int? guess, int holds, int rests, int waits, int restsWith = 1)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var slots = Starts(harness, temp.Combine("admission.json"), clock);
        var request = AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 4, maxMemoryPercent: 76, maxWaitMinutes: 5), []) with { Work = "affected" };

        using var before = slots.Ask("run-before", "build", "before", "local", "/src/before", null, 4, repository: "/src/before");
        Assert.True(slots.Look(before).Holding);
        slots.Start(before, guess * AdmissionKit.Gibibyte, guessed: guess is not null);

        if (holds > 0)
        {
            slots.Took(before, holds * AdmissionKit.Gibibyte);
        }

        using (var kept = slots.Ask("run-kept", request.Command, request.Leg, "local", request.Tree, request.Variant, 4, repository: request.Repository, work: "whole"))
        {
            slots.KeepPeak(kept, 5 * AdmissionKit.Gibibyte, whole: true, expected: null);
        }

        var rested = false;
        using var mine = await AdmissionKit.Admission(slots, new ScriptedGauge(40) { Whole = 100 * AdmissionKit.Gibibyte }, clock, onWait: () =>
            {
                if (rests > 0 && !rested && clock.Moved >= TimeSpan.FromSeconds(rests))
                {
                    rested = true;
                    slots.Took(before, restsWith * AdmissionKit.Gibibyte, rests: true);
                }
            })
            .AdmitAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(waits != int.MaxValue, mine.Fact.Admitted);

        if (mine.Fact.Admitted)
        {
            Assert.InRange(mine.Fact.WaitedSeconds, waits, waits + (waits == AdmissionSettings.DefaultSettleMostSeconds ? AdmissionSettings.DefaultPollSeconds : 2));
            Assert.Contains("at a guess, as other work of the leg did", mine.Fact.Memory, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A leg whose memory nothing counts, a WSL distribution's, is weighed by no guess, which no run would ever correct: the next waits for its start to show. Red where
    /// four such legs each start at once on the need of a smaller one.
    /// </summary>
    /// <param name="counted">Whether the first leg's memory is counted.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALegWhoseMemoryIsNotCounted_IsWeighedByNoGuess(bool counted)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var slots = Starts(harness, temp.Combine("admission.json"), clock);
        var gauge = new ScriptedGauge(40) { Whole = 100 * AdmissionKit.Gibibyte };
        var rule = AdmissionKit.Rule(heavyLegs: 4, maxMemoryPercent: 76, maxWaitMinutes: 5);
        var first = AdmissionKit.Request(rule, [], "first", repository: "/src/one") with { MemoryCounted = counted };
        var next = AdmissionKit.Request(rule, [], "next", repository: "/src/one");

        using (var kept = slots.Ask("run-kept", "test", "small", "local", "/src/small", null, 4, repository: "/src/one"))
        {
            slots.KeepPeak(kept, 3 * AdmissionKit.Gibibyte, whole: true, expected: null);
        }

        using var one = await AdmissionKit.Admission(slots, gauge, clock).AdmitAsync(first, TestContext.Current.CancellationToken);
        Assert.Equal((true, 0), (one.Fact.Admitted, one.Fact.WaitedSeconds));
        Assert.Equal(counted, one.Fact.Memory!.Contains("at a guess", StringComparison.Ordinal));

        using (var counting = one.Counted())
        {
            Assert.Equal(counted, counting is not null);
        }

        // What it starts is told of it either way.
        using (var told = one.Tells())
        {
            Assert.NotNull(told);
        }

        using var two = await AdmissionKit.Admission(slots, gauge, clock).AdmitAsync(next, TestContext.Current.CancellationToken);
        Assert.True(two.Fact.Admitted, two.Refusal);
        Assert.InRange(two.Fact.WaitedSeconds, counted ? 0 : AdmissionSettings.DefaultSettleMostSeconds, counted ? 0 : AdmissionSettings.DefaultSettleMostSeconds + AdmissionSettings.DefaultPollSeconds);
    }

    /// <summary>
    /// An arm of a sweep is weighed by no guess while no arm of its leg ended, and by the most any took after: of one sweep the most stands for all, however many smaller ones
    /// ended since. What an arm that runs has taken is in the reading, and claimed by it no more. Red where the repository's largest leg holds the first arm back, where
    /// a sweep's last arms are all that is kept, or where an arm is held to what another holds already.
    /// </summary>
    [Fact]
    public async Task AnArm_IsWeighedByTheArmsThatEnded_AndByNoGuess()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var slots = Starts(harness, temp.Combine("admission.json"), clock);
        var gauge = new ScriptedGauge(60) { Whole = 100 * AdmissionKit.Gibibyte };
        var rule = AdmissionKit.Rule(heavyLegs: 9, maxMemoryPercent: 76, maxWaitMinutes: 5);
        var token = TestContext.Current.CancellationToken;

        using (var kept = slots.Ask("run-kept", "test", "large", "local", "/src/large", null, 9, repository: "/src/one"))
        {
            slots.KeepPeak(kept, 50 * AdmissionKit.Gibibyte, whole: true, expected: null);
        }

        using var running = slots.Ask("run-other", "test", "other", "local", "/src/other", null, 9, repository: "/src/two");
        Assert.True(slots.Look(running).Holding);
        slots.Start(running, AdmissionKit.Gibibyte);

        using (var first = await AdmissionKit.Admission(slots, gauge, clock).AdmitAsync(Arm("a1"), token))
        {
            Assert.Equal((true, 0), (first.Fact.Admitted, first.Fact.WaitedSeconds));
            Assert.DoesNotContain("it takes", first.Fact.Memory, StringComparison.Ordinal);
        }

        // Twelve arms of the sweep: the second took the most.
        foreach (var takes in new[] { 4, 10, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1 })
        {
            using var ended = slots.Ask("run-sweep", "check-mutations", "native/ended", "local", "/src/native", "x", 9, repository: "/src/one", countedAs: "native/arms");
            slots.KeepPeak(ended, takes * AdmissionKit.Gibibyte, whole: true, expected: null);
        }

        // 60 in use, of which the second arm holds its 10: with the 10 of the third it is 70, below 76, and 80 were they claimed again.
        using var second = await AdmissionKit.Admission(slots, gauge, clock).AdmitAsync(Arm("a2"), token);
        Assert.Contains("it takes ~10 GiB by its runs before", second.Fact.Memory, StringComparison.Ordinal);
        var place = Assert.Single(slots.LetStart(running), start => start.Holder.Leg == "native/a2");
        Assert.Equal(10 * AdmissionKit.Gibibyte, place.ClaimedBeside(0));
        slots.Took(running, AdmissionKit.Gibibyte);
        using var heard = second.Counted(hears: true)!;

        // It waits until the second is heard to have taken its own.
        var looks = 0;

        using (var third = await AdmissionKit.Admission(slots, gauge, clock, onWait: () =>
            {
                if (++looks == 3)
                {
                    heard.Hears(new MemoryNote(10 * AdmissionKit.Gibibyte));
                }
            })
            .AdmitAsync(Arm("a3"), token))
        {
            Assert.True(third.Fact.Admitted, third.Refusal);
            Assert.True(looks >= 3, $"it started after {looks} looks");

            // And the next until the third, which took nothing yet, has ended.
            looks = 0;

            using var fourth = await AdmissionKit.Admission(slots, gauge, clock, onWait: () =>
                {
                    if (++looks == 3)
                    {
                        third.Dispose();
                    }
                })
                .AdmitAsync(Arm("a4"), token);
            Assert.True(fourth.Fact.Admitted, fourth.Refusal);
            Assert.True(looks >= 3, $"it started after {looks} looks");
        }

        // One about to start has claimed nothing yet: a known arm behind it waits for that start, and then for what it claims.
        using var about = slots.Ask("run-sweep", "check-mutations", "native/about", "local", "/src/native", "x", 9, repository: "/src/one", countedAs: "native/arms");
        Assert.True(slots.Look(about).Holding);
        _ = slots.StandToStart(about, [running.Entry]);
        looks = 0;

        using var fifth = await AdmissionKit.Admission(slots, gauge, clock, onWait: () =>
            {
                looks++;

                if (looks == 3)
                {
                    slots.Start(about, 10 * AdmissionKit.Gibibyte);
                }
                else if (looks == 6)
                {
                    slots.Took(about, 10 * AdmissionKit.Gibibyte);
                }
            })
            .AdmitAsync(Arm("a5"), token);
        Assert.True(fifth.Fact.Admitted, fifth.Refusal);
        Assert.True(looks >= 6, $"it started after {looks} looks");

        AdmissionRequest Arm(string arm) => AdmissionKit.Request(rule, [], $"native/{arm}", repository: "/src/one") with
        {
            Command = "check-mutations",
            RunId = "run-sweep",
            Tree = "/src/native",
            Variant = "x",
            Settle = false,
            MemoryCounted = true,
            CountedAs = "native/arms",
        };
    }

    /// <summary>
    /// One about to start has claimed nothing yet: a unit that settles waits for that start, and so does an arm whose need is known; an arm of which nothing is known does not, nor
    /// does any unit that settles by a rule that waits for none. Red where every unit waits for it, or an arm that is known does not.
    /// </summary>
    /// <param name="settles">Whether the unit settles: an arm after its sweep's first does not.</param>
    /// <param name="known">Whether what it takes is known.</param>
    /// <param name="settleMost">The settle's most seconds.</param>
    /// <param name="waits">Whether it waits.</param>
    [Theory]
    [InlineData(true, false, AdmissionSettings.DefaultSettleMostSeconds, true)]
    [InlineData(false, true, AdmissionSettings.DefaultSettleMostSeconds, true)]
    [InlineData(false, false, AdmissionSettings.DefaultSettleMostSeconds, false)]
    [InlineData(true, false, 0, false)]
    [InlineData(true, true, 0, false)]
    public async Task OneAboutToStart_IsWaitedForByWhatSettlesOrIsKnown(bool settles, bool known, int settleMost, bool waits)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var slots = Starts(harness, temp.Combine("admission.json"), clock);
        var gauge = new ScriptedGauge(40) { Whole = 100 * AdmissionKit.Gibibyte };
        var request = AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 4, maxMemoryPercent: 76, settleMost: settleMost), []) with { Settle = settles };

        if (known)
        {
            using var kept = slots.Ask("run-kept", request.Command, request.Leg, "local", request.Tree, request.Variant, 4, repository: request.Repository);
            slots.KeepPeak(kept, AdmissionKit.Gibibyte, whole: true, expected: null);
        }

        using var about = slots.Ask("run-about", "build", "about", "local", "/src/about", null, 4, repository: "/src/about");
        Assert.True(slots.Look(about).Holding);
        Assert.Empty(slots.StandToStart(about, [about.Entry]));
        var looks = 0;

        using var mine = await AdmissionKit.Admission(slots, gauge, clock, onWait: () =>
            {
                if (++looks == 3)
                {
                    slots.Start(about, AdmissionKit.Gibibyte);
                }
            })
            .AdmitAsync(request, TestContext.Current.CancellationToken);

        Assert.True(mine.Fact.Admitted, mine.Refusal);
        Assert.Equal(waits, looks >= 3);
        Assert.Equal(waits, looks > 0);
    }

    /// <summary>
    /// A leg that stood to start and then waits for the memory to fall stands before no other: one that comes meanwhile starts without it. Red where it keeps its number, and
    /// every later leg waits as long as it does.
    /// </summary>
    [Fact]
    public async Task ALegThatStoodToStart_AndWaitsForTheMemory_HoldsNoLaterOneBack()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var slots = Starts(harness, temp.Combine("admission.json"), clock);
        var gauge = new ScriptedGauge(40, 90, 40) { Whole = 100 * AdmissionKit.Gibibyte };
        var rule = AdmissionKit.Rule(heavyLegs: 4, maxMemoryPercent: 76);

        using var before = slots.Ask("run-before", "build", "before", "local", "/src/before", null, 4, repository: "/src/before");
        Assert.True(slots.Look(before).Holding);
        slots.Start(before);

        using var later = slots.Ask("run-later", "build", "later", "local", "/src/later", null, 4, repository: "/src/later");
        IReadOnlyList<string>? whileItSettled = null;
        IReadOnlyList<string>? whileItWaited = null;

        using var mine = await AdmissionKit.Admission(slots, gauge, clock, onWait: () =>
            {
                if (gauge.Reads == 1)
                {
                    whileItSettled ??= StandsBehind();
                }
                else if (gauge.Reads == 2)
                {
                    whileItWaited ??= StandsBehind();
                }
            })
            .AdmitAsync(AdmissionKit.Request(rule, []), TestContext.Current.CancellationToken);

        Assert.True(mine.Fact.Admitted, mine.Refusal);
        Assert.Equal(["before", "mine"], whileItSettled!);
        Assert.Equal(["before"], whileItWaited!);

        IReadOnlyList<string> StandsBehind()
        {
            Assert.True(slots.Look(later).Holding);
            IReadOnlyList<string> starts = [.. slots.StandToStart(later, []).Select(start => start.Holder.Leg).Order(StringComparer.Ordinal)];
            slots.StandBack(later);
            return starts;
        }
    }

    /// <summary>
    /// What runs within a leg is held in that leg's need only where the need is known: a guess is of other work, which may have started nothing like it. Red where a
    /// leg known to take much starts within one guessed to take little, and nobody claims it.
    /// </summary>
    /// <param name="guessed">Whether the outer leg's need is a guess.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatRunsWithinAGuessedLeg_IsClaimedItself(bool guessed)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var slots = Starts(harness, temp.Combine("admission.json"), clock);
        var gauge = new ScriptedGauge(65) { Whole = 100 * AdmissionKit.Gibibyte };
        var rule = AdmissionKit.Rule(heavyLegs: 4, maxMemoryPercent: 76, maxWaitMinutes: 5);
        var token = TestContext.Current.CancellationToken;

        using var outer = slots.Ask("run-outer", "run", "outer", "local", "/src/outer", null, 4, repository: "/src/outer");
        Assert.True(slots.Look(outer).Holding);
        slots.Start(outer, 2 * AdmissionKit.Gibibyte, guessed);
        slots.Took(outer, 2 * AdmissionKit.Gibibyte, rests: guessed);

        using var inner = await AdmissionKit.Admission(slots, gauge, clock, within: HeavyLegTold.Of(slots.Location, outer.Entry)).AdmitAsync(Known("inner", 10), token);
        Assert.Equal((true, 0), (inner.Fact.Admitted, inner.Fact.WaitedSeconds));

        // 65 % in use and 5 of its own are below 76; with the 10 the inner one is still to take they are not.
        using var third = await AdmissionKit.Admission(slots, gauge, clock).AdmitAsync(Known("third", 5), token);
        Assert.Equal(!guessed, third.Fact.Admitted);

        AdmissionRequest Known(string leg, int takes)
        {
            var request = AdmissionKit.Request(rule, [], leg);
            using var kept = slots.Ask("run-kept", request.Command, request.Leg, "local", request.Tree, request.Variant, 4, repository: request.Repository);
            slots.KeepPeak(kept, takes * AdmissionKit.Gibibyte, whole: true, expected: null);
            return request;
        }
    }

    /// <summary>
    /// A leg whose tests ended red did all of its work, so what it took is known for its next run as a green one's is; one that did not build, was stopped, or
    /// whose reports are not whole did not. Red where only green runs are kept: while its tests are red a repository's legs then each wait out a settle.
    /// </summary>
    [Fact]
    public void ALegWhoseTestsEndedRed_RanToItsEnd()
    {
        LegRedTest[] red = [new("a.t", "a")];

        Assert.True(Ran(LegVerdict.Passed, null));
        Assert.True(Ran(LegVerdict.Failed, new LegRed(red)));
        Assert.True(Ran(LegVerdict.Failed, new LegRed([], LegRed.NoReport), tests: 7));
        Assert.False(Ran(LegVerdict.Failed, new LegRed(red), cutShort: true));
        Assert.False(Ran(LegVerdict.Failed, null));
        Assert.False(Ran(LegVerdict.Failed, new LegRed([], LegRed.NoReport)));
        Assert.False(Ran(LegVerdict.Failed, new LegRed(red, "its shard was ended")));
        Assert.False(Ran(LegVerdict.Stopped, new LegRed(red)));
        Assert.False(Ran(LegVerdict.InputsMoved, null));

        static bool Ran(LegVerdict verdict, LegRed? red, int? tests = null, bool cutShort = false) => new LegEntry { Leg = "a", Verdict = verdict, Red = red, TestCount = tests, CutShort = cutShort }.RanToItsEnd;
    }

    /// <summary>The slots kept at <paramref name="record"/>, whose starts are dated by <paramref name="clock"/>, the test's own.</summary>
    private static MachineDispatchQueue Starts(HarnessFactory harness, string record, TimeProvider clock)
        => new(harness.FileSystem, harness.Output, harness.Identity, record, clock: clock);

    /// <summary>
    /// A unit asking not to settle - an arm of a sweep its machine already took once - starts on its first reading below
    /// the limit, whoever holds a slot beside it: the slots it would wait out are its own sweep's. One above the limit
    /// still waits for the memory, as any leg does.
    /// </summary>
    [Fact]
    public async Task AUnitAskingNotToSettle_StartsOnItsFirstReadingBelowTheLimit()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var said = new List<string>();

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "mine/first-arm"));

        var gauge = new ScriptedGauge(79, 60);

        using var admitted = await AdmissionKit.Admission(harness, record, gauge, clock)
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 2, pollSeconds: 30), said) with { Settle = false }, TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(60, admitted.Fact.MemoryPercent);
        Assert.Equal(2, gauge.Reads);
        Assert.Equal(TimeSpan.FromSeconds(30), clock.Moved);
        Assert.DoesNotContain(said, line => line.Contains("was let start before it", StringComparison.Ordinal));
    }

    /// <summary>A leg whose memory never falls below the limit is not taken, naming the reading and the limit.</summary>
    [Fact]
    public async Task ALegWhoseMemoryNeverFalls_IsNotTaken_NamingTheReadingAndTheLimit()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var said = new List<string>();

        using var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(90), new ManualClock())
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(pollSeconds: 60, maxWaitMinutes: 3), said), TestContext.Current.CancellationToken);

        Assert.False(admitted.Fact.Admitted);
        Assert.Equal(90, admitted.Fact.MemoryPercent);
        Assert.Null(admitted.Fact.Holders);
        Assert.Equal(
            "not admitted after 3m00s: it held a heavy-leg slot, and the memory 90.0% in use (90 of 100 by the test) never fell below 76%",
            admitted.Refusal);
        Assert.Empty(AdmissionKit.Read(record));
    }

    /// <summary>
    /// A machine whose memory cannot be read takes the leg without it, and its line says so: refused instead, a
    /// machine whose count could not be read would never take a heavy leg.
    /// </summary>
    [Fact]
    public async Task AMachineWhoseMemoryCannotBeRead_TakesTheLegOnItsSlotAlone_SayingSo()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var said = new List<string>();

        using var admitted = await AdmissionKit.Admission(harness, temp.Combine("admission.json"), new ScriptedGauge([null]), new ManualClock())
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), said), TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Null(admitted.Fact.MemoryPercent);
        Assert.Equal("the test gave no reading", admitted.Fact.Unmeasured);
        Assert.Equal("admitted at once without the memory in use, which could not be read: the test gave no reading", admitted.Fact.Describe());
    }

    /// <summary>
    /// A slot held by a command that has ended - crashed, or killed - is reclaimed by the next leg that looks, and said
    /// to be; one whose command still runs holds its slot whatever name the machine had when it asked. Every entry of
    /// the record is this machine's, since the record is named by what tells the machine apart, so an entry is told by
    /// its process alone: a Mac takes its name from each network it joins.
    /// </summary>
    [Fact]
    public async Task ASlotWhoseCommandHasEnded_IsReclaimed_AndOneStillRunningUnderAnOldNameIsNot()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");

        AdmissionKit.Write(
            record,
            AdmissionKit.Holder(harness, "crashed", machine: "the-name-it-crashed-under", processId: int.MaxValue - 1),
            AdmissionKit.Holder(harness, "renamed", machine: "the-name-it-had"));

        using var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock())
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 1, maxWaitMinutes: 1), []), TestContext.Current.CancellationToken);

        Assert.False(admitted.Fact.Admitted);
        Assert.Contains("held by '/src/renamed'", admitted.Refusal, StringComparison.Ordinal);
        Assert.Equal(["renamed"], AdmissionKit.Read(record).Select(entry => entry.Leg));
        Assert.Contains("Reclaimed a heavy-leg slot from '/src/crashed'", harness.StandardOutput.ToString(), StringComparison.Ordinal);
        Assert.Contains("which is no longer running", harness.StandardOutput.ToString(), StringComparison.Ordinal);

        // A holder's line names its tree, its leg, its command and its process, never its machine: only the record keeps that.
        Assert.DoesNotContain("the-name-it-had", admitted.Refusal, StringComparison.Ordinal);
        Assert.DoesNotContain(admitted.Fact.Holders ?? [], holder => holder.Contains("the-name-it-had", StringComparison.Ordinal));
        Assert.DoesNotContain("the-name-it-crashed-under", harness.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg holding a slot and waiting for the memory whose place went - its record removed by hand - waits its turn
    /// again, rather than starting on a slot it no longer holds.
    /// </summary>
    [Fact]
    public async Task ALegWhosePlaceWentWhileItWaitedForTheMemory_WaitsItsTurnAgain()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var said = new List<string>();
        var waits = 0;

        // While it waits for the memory, its record is removed and another leg takes the machine's one slot.
        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(90, 10), new ManualClock(), onWait: () =>
        {
            if (++waits == 1)
            {
                AdmissionKit.Write(record, AdmissionKit.Holder(harness, "newcomer"));
            }
        });

        using var admitted = await admission.AdmitAsync(
            AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 1, maxWaitMinutes: 2), said),
            TestContext.Current.CancellationToken);

        Assert.False(admitted.Fact.Admitted);
        Assert.StartsWith("not admitted after 2m00s waiting for one of this machine's 1 heavy-leg slot(s), held by '/src/newcomer'", admitted.Refusal, StringComparison.Ordinal);
        Assert.Contains(said, line => line.StartsWith("holds a heavy-leg slot", StringComparison.Ordinal));
        Assert.Contains(said, line => line.StartsWith("waits for one of this machine's 1 heavy-leg slot(s) as tenant 'local/src/mine', 1 leg(s) ahead", StringComparison.Ordinal));
    }

    /// <summary>
    /// Each machine keeps its own record, named by what tells it from every other rather than by its name, so a home
    /// two machines share holds one for each, and neither's change can lose an entry the other wrote.
    /// </summary>
    [Fact]
    public void EachMachine_KeepsARecordOfItsOwn_NamedByWhatTellsItApart()
    {
        Assert.Equal("admission-0f0e0d0c-0b0a-4908-8706-050403020100.json", MachineDispatchQueue.FileNameFor("0f0e0d0c-0b0a-4908-8706-050403020100"));
        Assert.Equal("admission-a-b-c.json", MachineDispatchQueue.FileNameFor("a/b\\c"));

        var machine = new HarnessFactory().Platform.MachineId;

        // What the system keeps for it, or - a container its image gave none - its name, and why.
        if (machine.ByName is null)
        {
            Assert.Matches("^[0-9A-Fa-f-]{32,36}$", machine.Id);
        }
        else
        {
            Assert.Equal(Environment.MachineName, machine.Id);
        }

        Assert.Equal(machine, new HarnessFactory().Platform.MachineId);
    }

    /// <summary>
    /// A machine whose system keeps no identifier for it - a container its image gave none - is told by its name, and
    /// that is said with why, since a command started after the name changes keeps a record of its own.
    /// </summary>
    [Fact]
    public void AMachineToldOnlyByItsName_SaysSo_WithWhy()
    {
        var named = new HarnessFactory();
        var platform = Substitute.For<IHostPlatform>();
        platform.MachineId.Returns(new MachineIdentity("build-box", "neither /etc/machine-id nor /var/lib/dbus/machine-id holds one"));

        var path = MachineDispatchQueue.PathFor(platform, named.Output);

        Assert.Equal("admission-build-box.json", Path.GetFileName(path));
        Assert.Contains(
            "This machine's heavy legs are recorded under its name, 'build-box', since neither /etc/machine-id nor "
            + "/var/lib/dbus/machine-id holds one; a command started after that name changes keeps a record of its own",
            named.StandardOutput.ToString(),
            StringComparison.Ordinal);

        var identified = new HarnessFactory();
        platform.MachineId.Returns(new MachineIdentity("0f0e0d0c-0b0a-4908-8706-050403020100", null));

        MachineDispatchQueue.PathFor(platform, identified.Output);

        Assert.Empty(identified.StandardOutput.ToString());
        Assert.Empty(identified.StandardError.ToString());
    }

    /// <summary>
    /// A slot this process could not give back - a full disk - is never counted by this process's own later legs, which
    /// would otherwise wait behind a leg of their own command that had ended; it leaves the record with the next change.
    /// </summary>
    [Fact]
    public async Task ASlotThatCouldNotBeGivenBack_NeverHoldsThisProcessesOwnLaterLegs()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var disk = new FullDiskFileSystem(harness.FileSystem);
        var clock = new ManualClock();
        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(10), clock, fileSystem: disk);
        var rule = AdmissionKit.Rule(heavyLegs: 1);

        var first = await admission.AdmitAsync(AdmissionKit.Request(rule, [], "first"), TestContext.Current.CancellationToken);
        disk.Full = true;
        first.Dispose();
        disk.Full = false;

        Assert.Contains("admission: WARN - leg 'first' could not give its heavy-leg slot back", harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Equal("first", Assert.Single(AdmissionKit.Read(record)).Leg);

        using var second = await admission.AdmitAsync(AdmissionKit.Request(rule, [], "second"), TestContext.Current.CancellationToken);

        Assert.Equal("admitted at once, memory 10.0% in use (10 of 100 by the test)", second.Fact.Describe());
        Assert.Equal("second", Assert.Single(AdmissionKit.Read(record)).Leg);
        Assert.Equal(TimeSpan.Zero, clock.Moved);
    }

    /// <summary>
    /// The room a leg claimed is given back, and how long it held its slot kept, whatever came of the slot: one that could not
    /// be given back - its record's disk full - whose line saying so could not be told either. What was met is raised once
    /// both are done (MachineDispatchQueue.Leave, EachPart.Done), and that the admission has ended is told all the same
    /// (Admission.Dispose). Red where the line's failure leaves the room claimed by a leg that has ended, or that end untold.
    /// </summary>
    [Fact]
    public async Task ASlotWhoseLineCannotBeTold_KeepsNoRoomClaimed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var room = new ScriptedRoom(harness.FileSystem, 40 * AdmissionKit.Gibibyte);
        var disk = new FullDiskFileSystem(room) { Only = record };
        var unwritable = new IOException(FullDiskFileSystem.Why);
        var output = new UntellableOutput(harness.Output, line => line.Contains("could not give its heavy-leg slot back", StringComparison.Ordinal), unwritable);
        var slots = new MachineDispatchQueue(disk, output, harness.Identity, record);
        var stages = new List<AdmissionTold>();
        var admitted = await AdmissionKit.Admission(slots, new ScriptedGauge(30), new ManualClock())
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), [], room: AdmissionKit.Room(10)) with { Told = stages.Add }, TestContext.Current.CancellationToken);

        Assert.Single(AdmissionKit.ReadClaims(record));

        disk.Full = true;

        Assert.Same(unwritable, Assert.Throws<IOException>(admitted.Dispose));
        Assert.Single(output.Untold);
        Assert.Equal("mine", Assert.Single(AdmissionKit.Read(record)).Leg);
        Assert.Empty(AdmissionKit.ReadClaims(record));
        Assert.Single(Directory.GetFiles(MachineDispatchQueue.DurationsPathFor(record)));
        Assert.Equal(AdmissionStage.Ended, stages[^1].Stage);
    }

    /// <summary>
    /// A wait for a slot that a stop ended is a stop still where giving its place back meets something - its record's disk full,
    /// and the line saying so not told: what was met is said beside the stop, never in its place, and its caller is told all the
    /// same that its admission has ended (LegAdmission.AdmitAsync, EachPart.Met). Red where the giving back's failure alone is
    /// raised, the stop lost to it, or that end is left untold.
    /// </summary>
    [Fact]
    public async Task AWaitAStopEnded_IsAStop_WithWhatGivingItsPlaceBackMetBesideIt()
    {
        using var temp = new TempDirectory();
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var disk = new FullDiskFileSystem(harness.FileSystem) { Only = record };
        var unwritable = new IOException(FullDiskFileSystem.Why);
        var output = new UntellableOutput(harness.Output, line => line.Contains("could not give its heavy-leg slot back", StringComparison.Ordinal), unwritable);
        var slots = new MachineDispatchQueue(disk, output, harness.Identity, record);
        var stages = new List<AdmissionTold>();

        void StopAsItWaits()
        {
            disk.Full = true;
            stopping.Cancel();
            stopping.Token.ThrowIfCancellationRequested();
        }

        var raised = await Assert.ThrowsAnyAsync<Exception>(
            () => AdmissionKit.Admission(slots, new ScriptedGauge(90), new ManualClock(), onWait: StopAsItWaits)
                .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), []) with { Told = stages.Add }, stopping.Token));
        var kept = KnownCauses.KeptBeside(raised);

        Assert.True(KnownCauses.Stopped(raised));
        Assert.NotNull(kept);
        Assert.Same(unwritable, kept.Met);
        Assert.Single(output.Untold);
        Assert.Equal([new AdmissionTold(AdmissionStage.Memory), new AdmissionTold(AdmissionStage.Ended)], stages);
    }

    /// <summary>
    /// A count that fails once it has been read decides nothing: a leg waiting for the memory to fall is not let start the
    /// moment the count fails, but reads it again next time round, and starts once it reads below the limit.
    /// </summary>
    [Fact]
    public async Task ACountThatFailsOnceRead_DecidesNothing_AndIsReadAgain()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var said = new List<string>();
        var gauge = new ScriptedGauge(90, null, 50);

        using var admitted = await AdmissionKit.Admission(harness, record, gauge, clock)
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), said), TestContext.Current.CancellationToken);

        Assert.Null(admitted.Refusal);
        Assert.Equal(50, admitted.Fact.MemoryPercent);
        Assert.Null(admitted.Fact.Unmeasured);
        Assert.Equal(3, gauge.Reads);
        Assert.Equal(TimeSpan.FromSeconds(60), clock.Moved);
        Assert.Contains(
            "holds a heavy-leg slot, and could not read the memory in use again: the test gave no reading; it last read 90.0% in use (90 of 100 by the test)",
            said);
    }

    /// <summary>
    /// One that never reads again is not let start past the machine's wait, naming the count it last read and why it could
    /// not read it again - never let start on a count that stopped while it stood above the limit.
    /// </summary>
    [Fact]
    public async Task ACountThatNeverReadsAgain_IsNotAdmitted_NamingWhatItLastRead()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");

        using var refused = await AdmissionKit.Admission(harness, record, new ScriptedGauge(90, null), new ManualClock())
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(maxWaitMinutes: 1), []), TestContext.Current.CancellationToken);

        Assert.False(refused.Fact.Admitted);
        Assert.Equal(
            "not admitted after 1m00s: it held a heavy-leg slot, and the memory in use, last read as 90.0% in use "
            + "(90 of 100 by the test), could not be read again: the test gave no reading",
            refused.Refusal);
        Assert.Equal(90, refused.Fact.MemoryPercent);
        Assert.Equal("the test gave no reading", refused.Fact.Unmeasured);
        Assert.Empty(AdmissionKit.Read(record));
    }

    /// <summary>A leg stopped while it waits gives its place back, and says no verdict.</summary>
    [Fact]
    public async Task ALegStoppedWhileItWaits_GivesItsPlaceBack()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        using var stop = new CancellationTokenSource();

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "first"));

        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock(), onWait: stop.Cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            using var admitted = await admission.AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 1), []), stop.Token);
        });

        Assert.Equal(["first"], AdmissionKit.Read(record).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A leg stopped while it waits for another's start to show stops at its next look, and gives its slot back: it does not
    /// wait the rest of it first.
    /// </summary>
    [Fact]
    public async Task ALegStoppedWhileItSettles_StopsThere_AndGivesItsSlotBack()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        using var stop = new CancellationTokenSource();

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "neighbour"));

        // A settle of twelve minutes, stopped as its first look has passed.
        var rule = AdmissionKit.Rule(settleMost: 720, pollSeconds: 3600, maxWaitMinutes: 120);
        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(60), clock, onWait: stop.Cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            using var admitted = await admission.AdmitAsync(AdmissionKit.Request(rule, []), stop.Token);
        });

        Assert.Equal(LegAdmission.LooksEvery, clock.Moved);
        Assert.Equal(["neighbour"], AdmissionKit.Read(record).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A process that can name no directory of its user's own keeps no slots anywhere else - never in the directory every
    /// user shares - and refuses its heavy legs, saying why.
    /// </summary>
    [Fact]
    public async Task ARecordWithNowhereToBeKept_RefusesTheLeg_NeverKeptWhereEveryUserCanWrite()
    {
        var harness = new HarnessFactory();
        var slots = new MachineDispatchQueue(
            harness.FileSystem,
            harness.Output,
            harness.Identity,
            () => throw new DirectoryNotFoundException("the process was given no home"));
        var admission = AdmissionKit.Admission(slots, new ScriptedGauge(10), new ManualClock());

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => admission.AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), []), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Equal(
            "The record of the heavy legs admitted onto this machine has nowhere to be kept: the process was given no home. "
            + "Until it can be, no heavy leg is admitted onto this machine.",
            refusal.Message);
    }

    /// <summary>
    /// A record that cannot be read is never read as free - that is the one reading that would start every waiting
    /// leg at once - and is refused, naming it and what to do.
    /// </summary>
    [Fact]
    public async Task ARecordThatCannotBeRead_IsRefused_NeverReadAsFree()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");

        File.WriteAllText(record, "not a record");

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock())
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), []), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains($"The record of the heavy legs admitted onto this machine '{Path.GetFullPath(record)}' is not readable as JSON", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("Remove it once no heavy leg runs or waits on this machine.", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg whose command ended under a name the machine no longer has - a Mac renamed by the network it joined since -
    /// is reclaimed all the same: every entry of the record is this machine's, so it is told by its process alone.
    /// </summary>
    [Fact]
    public async Task ADeadEntryUnderTheMachinesOldName_IsReclaimed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "gone", machine: "the-name-it-had", processId: int.MaxValue - 1));

        using var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock())
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 1), []), TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(0, admitted.Fact.WaitedSeconds);
        Assert.Contains("Reclaimed a heavy-leg slot from '/src/gone'", harness.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A holder whose command ends while a leg waits - killed, say, by the very memory this waits on - has its slot
    /// reclaimed by the waiting leg's next look, and said to be once; the leg is taken then, not after its whole wait.
    /// </summary>
    [Fact]
    public async Task AHolderThatEndsWhileALegWaits_IsReclaimedByItsNextLook()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var identity = new EndingProcesses(harness.Identity, 1001);
        var clock = new ManualClock();

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "killed", processId: 1001, slots: 1));

        var admission = AdmissionKit.Admission(
            new MachineDispatchQueue(harness.FileSystem, harness.Output, identity, record),
            new ScriptedGauge(10),
            clock,
            onWait: () => identity.End(1001));

        using var admitted = await admission.AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 1), []), TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(TimeSpan.FromSeconds(AdmissionSettings.DefaultPollSeconds), clock.Moved);
        Assert.Single(
            harness.StandardOutput.ToString().Split('\n'),
            line => line.Contains("Reclaimed a heavy-leg slot from '/src/killed'", StringComparison.Ordinal));
    }

    /// <summary>
    /// A leg starts only where the count of every leg that holds a slot allows it, and its own. So a leg allowing three waits while entries
    /// allowing one run, and one allowing one waits while two run, never passing an earlier one whose count holds it back.
    /// </summary>
    [Theory]
    [InlineData(new[] { 1 }, 3, 1, 1)]
    [InlineData(new[] { 3, 3 }, 1, 1, 2)]
    [InlineData(new[] { 1, 1 }, 3, 1, 2)]
    public async Task LegsHolding_HoldALegToTheFewestAnyOfThemAllows(int[] ahead, int mine, int inForce, int legsAhead)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var said = new List<string>();

        AdmissionKit.Write(record, [.. ahead.Select((slots, index) => AdmissionKit.Holder(harness, $"other{index}", slots: slots))]);

        using var refused = await AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock())
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: mine, maxWaitMinutes: 1), said), TestContext.Current.CancellationToken);

        Assert.False(refused.Fact.Admitted);
        Assert.StartsWith($"waits for one of this machine's {inForce} heavy-leg slot(s) as tenant 'local/src/mine', {legsAhead} leg(s) ahead", said[0], StringComparison.Ordinal);
        Assert.Equal(ahead.Length, AdmissionKit.Read(record).Count);
    }

    /// <summary>
    /// A leg this build admits is served by the dispatch queue's fair order, not the order the line was asked in: the
    /// first tenant's second unit - its first charged for the slot it holds - is passed by a unit of a second tenant
    /// waiting ahead of it and by the leg itself, of a third, which is admitted once the holder ends and the second
    /// tenant's unit has taken its turn, its line counting the two ahead of it.
    /// </summary>
    [Fact]
    public async Task ALegThisBuildAdmits_IsServedByTheFairOrder_PassingAChargedTenantsNextUnit()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var slots = new MachineDispatchQueue(harness.FileSystem, harness.Output, harness.Identity, record, () => 1, clock: clock);
        var holding = slots.Ask("run-a", "build", "a-1", "local", "/src/a", null, 1, repository: "/src/a");

        Assert.True(slots.Look(holding).Holding);

        var charged = slots.Ask("run-a", "build", "a-2", "local", "/src/a", null, 1, repository: "/src/a");
        var ahead = slots.Ask("run-b", "build", "b-1", "local", "/src/b", null, 1, repository: "/src/b");
        var said = new List<string>();
        var waits = 0;

        // The holder ends at the first wait, and the unit ahead of the leg at the second: the leg looks after each.
        var admission = AdmissionKit.Admission(slots, new ScriptedGauge(10), clock, onWait: () =>
        {
            switch (++waits)
            {
                case 1:
                    holding.Dispose();
                    break;
                case 2:
                    ahead.Dispose();
                    break;
            }

            AdmissionKit.Dated(record);
        });

        using var admitted = await admission.AdmitAsync(
            AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 1, settleMost: 0), said),
            TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(2, admitted.Fact.WaitedSeconds);
        Assert.StartsWith(
            $"waits for one of this machine's 1 heavy-leg slot(s) as tenant 'local/src/mine', 2 leg(s) ahead; held by {holding.Entry.Describe()}",
            said[0],
            StringComparison.Ordinal);
        Assert.StartsWith(
            $"waits for one of this machine's 1 heavy-leg slot(s) as tenant 'local/src/mine', 1 leg(s) ahead; held by {ahead.Entry.Describe()}",
            said[1],
            StringComparison.Ordinal);
        Assert.False(slots.Look(charged).Holding);
    }

    /// <summary>A leg taking a slot beside others whose counts allow it starts at once, its own count keeping theirs.</summary>
    [Fact]
    public async Task ALegWhoseCountAndEveryCountAheadAllowIt_StartsAtOnce()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "first", slots: 3), AdmissionKit.Holder(harness, "second", slots: 3));

        using var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock())
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 3), []), TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal([3, 3, 3], AdmissionKit.Read(record).Select(entry => entry.Slots));
    }

    /// <summary>
    /// However many legs ask at once, no more hold a slot at a time than the machine allows, every one is taken in the
    /// end, and every slot is given back: the ask, the look and the give-back are each one step under the machine's lock.
    /// </summary>
    [Fact]
    public async Task ManyLegsAskingAtOnce_NeverRunMoreThanTheSlots()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var admission = new LegAdmission(
            AdmissionKit.Slots(harness, record),
            new ScriptedGauge(10),
            TimeProvider.System,
            (_, token) => Task.Delay(TimeSpan.FromMilliseconds(5), token));
        var rule = AdmissionKit.Rule(heavyLegs: 2, settleMost: 0);
        var running = 0;
        var most = 0;

        async Task RunAsync(int leg)
        {
            using var admitted = await admission.AdmitAsync(AdmissionKit.Request(rule, [], $"leg{leg}"), TestContext.Current.CancellationToken);

            Assert.True(admitted.Fact.Admitted);

            var now = Interlocked.Increment(ref running);

            lock (admission)
            {
                most = Math.Max(most, now);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), TestContext.Current.CancellationToken);
            Interlocked.Decrement(ref running);
        }

        await Task.WhenAll(Enumerable.Range(0, 8).Select(leg => Task.Run(() => RunAsync(leg), TestContext.Current.CancellationToken)));

        Assert.InRange(most, 1, 2);
        Assert.Empty(AdmissionKit.Read(record));
    }

    /// <summary>The last wait is cut to what is left of the machine's: a poll longer than that never outlasts it.</summary>
    [Fact]
    public async Task ALegsLastWait_IsCutToWhatIsLeftOfItsWait()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "first"), AdmissionKit.Holder(harness, "second"));

        using var refused = await AdmissionKit.Admission(harness, record, new ScriptedGauge(10), clock)
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(pollSeconds: 45, maxWaitMinutes: 1), []), TestContext.Current.CancellationToken);

        Assert.False(refused.Fact.Admitted);
        Assert.Equal(60, refused.Fact.WaitedSeconds);
        Assert.Equal(TimeSpan.FromMinutes(1), clock.Moved);
    }

    /// <summary>
    /// A leg is let start only at a reading its own line shows below the limit: one of 75.96 against 76 reads as 76.0,
    /// so it waits, where starting would put 76.0% on a line saying the limit was 76%.
    /// </summary>
    [Fact]
    public async Task AReadingTheLineShowsAtTheLimit_IsNotBelowIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var said = new List<string>();

        using var admitted = await AdmissionKit.Admission(harness, temp.Combine("admission.json"), new ScriptedGauge(75.96, 75.94), new ManualClock())
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), said), TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(75.9, admitted.Fact.MemoryPercent);
        Assert.Equal(AdmissionSettings.DefaultPollSeconds, admitted.Fact.WaitedSeconds);
        Assert.Contains("holds a heavy-leg slot, and waits for the memory 76.0% in use (75.96 of 100 by the test) to fall below 76%", said);
    }

    /// <summary>
    /// A leg whose readings fell below the limit only to rise above it again before it could start is not said to have waited
    /// on a memory that never fell: its refusal says what happened.
    /// </summary>
    [Fact]
    public async Task ALegWhoseMemoryFellOnlyToRiseAgain_IsNotTaken_SayingSo()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "neighbour"));

        using var refused = await AdmissionKit.Admission(harness, record, new ScriptedGauge(70, 80), new ManualClock())
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(settleMost: 20, maxWaitMinutes: 1), []), TestContext.Current.CancellationToken);

        Assert.False(refused.Fact.Admitted);
        Assert.Equal(
            "not admitted after 1m00s: it held a heavy-leg slot, and the memory fell below 76% only to rise above it again "
            + "before the leg could start; it last read 80.0% in use (80 of 100 by the test)",
            refused.Refusal);
    }

    /// <summary>A place given back is never looked at, nor held, again: a leg that gave its place back asks again.</summary>
    [Fact]
    public void APlaceGivenBack_IsNeverHeldAgain()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var slots = AdmissionKit.Slots(harness, record);
        var place = slots.Ask("run-mine", "build", "mine", "local", "/src/mine", null, 1);

        place.Dispose();

        Assert.Throws<ObjectDisposedException>(() => slots.Look(place));
        Assert.Empty(AdmissionKit.Read(record));
    }

    /// <summary>
    /// An entry of the record that leaves out what it needs - written by hand, or by something else - is refused as the
    /// record's not being this build's, never read in as a count of none that would hold every leg back.
    /// </summary>
    [Fact]
    public async Task AnEntryLeavingOutWhatItNeeds_IsRefused_NeverReadAsNothing()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");

        File.WriteAllText(
            record,
            $$"""[{ "machine": "box", "processId": {{harness.Identity.CurrentId}}, "runId": "r", "askedUtc": "2026-09-30T16:29:42+00:00", "command": "build", "leg": "old", "host": "local", "tree": "/src/old" }]""");

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock())
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), []), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("is not readable as JSON", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("slots", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg whose build needs room claims it as it is let start, its line saying what it took of what was free, and gives it
    /// back with its slot as its work ends. Counted only within one command, two commands each placing one leg on one host
    /// both found it room, and filled its disk at build step 931 of 1295.
    /// </summary>
    [Fact]
    public async Task ALegWhoseBuildNeedsRoom_ClaimsIt_AndGivesItBackWithItsSlot()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var room = new ScriptedRoom(harness.FileSystem, 40 * AdmissionKit.Gibibyte);
        var said = new List<string>();

        using (var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), new ManualClock(), fileSystem: room)
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), said, room: AdmissionKit.Room(10)), TestContext.Current.CancellationToken))
        {
            Assert.True(admitted.Fact.Admitted);
            Assert.Equal("admitted at once, memory 30.0% in use (30 of 100 by the test), and its build needs ~10 GiB; 40 GiB free on '/data'", admitted.Fact.Describe());

            var claim = Assert.Single(AdmissionKit.ReadClaims(record));
            Assert.Equal(("mine", "/data", 10 * AdmissionKit.Gibibyte), (claim.Holder.Leg, claim.Filesystem, claim.Bytes));
        }

        Assert.Empty(AdmissionKit.ReadClaims(record));
        Assert.Empty(AdmissionKit.Read(record));
    }

    /// <summary>
    /// A leg whose build would not fit beside what the other admitted legs on its filesystem claim waits for room, saying
    /// what is free, who claims what, and what it needs; it starts once a claim is given back. Their claims count whole,
    /// though some of it may be written already: it waits a little longer, rather than starting into a disk it fills.
    /// </summary>
    [Fact]
    public async Task ALegWaitsForTheRoomOtherLegsClaim_AndStartsOnceItIsGivenBack()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var room = new ScriptedRoom(harness.FileSystem, 40 * AdmissionKit.Gibibyte);
        var said = new List<string>();
        var waits = 0;

        AdmissionKit.WriteClaims(record, new RoomClaim(AdmissionKit.Holder(harness, "first"), 35 * AdmissionKit.Gibibyte, "/data"));

        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(30), new ManualClock(), fileSystem: room, onWait: () =>
        {
            if (++waits == 2)
            {
                AdmissionKit.WriteClaims(record);
            }
        });

        using var admitted = await admission.AdmitAsync(
            AdmissionKit.Request(AdmissionKit.Rule(settleMost: 0, pollSeconds: 30), said, room: AdmissionKit.Room(10)),
            TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(60, admitted.Fact.WaitedSeconds);

        var waiting = Assert.Single(said, line => line.StartsWith("holds a heavy-leg slot, and waits for room", StringComparison.Ordinal));
        Assert.StartsWith(
            "holds a heavy-leg slot, and waits for room: this leg needs ~10 GiB, as the test says; 40 GiB free on '/data', beside ~35 GiB claimed by '/src/first'",
            waiting,
            StringComparison.Ordinal);
        Assert.Equal("mine", Assert.Single(AdmissionKit.ReadClaims(record)).Holder.Leg);
    }

    /// <summary>
    /// A leg that never finds room within its machine's wait is not admitted, its line naming the room, who claimed it and
    /// where the claims are recorded, and claims nothing.
    /// </summary>
    [Fact]
    public async Task ALegThatNeverFindsRoom_IsNotAdmitted_NamingWhoClaimedIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var room = new ScriptedRoom(harness.FileSystem, 40 * AdmissionKit.Gibibyte);
        var said = new List<string>();

        AdmissionKit.WriteClaims(record, new RoomClaim(AdmissionKit.Holder(harness, "first", machine: "a-machine-named-so"), 35 * AdmissionKit.Gibibyte, "/data"));

        using var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), new ManualClock(), fileSystem: room)
            .AdmitAsync(
                AdmissionKit.Request(AdmissionKit.Rule(settleMost: 0, pollSeconds: 30, maxWaitMinutes: 2), said, room: AdmissionKit.Room(10)),
                TestContext.Current.CancellationToken);

        Assert.False(admitted.Fact.Admitted);
        Assert.StartsWith(
            "not admitted after 2m00s: it held a heavy-leg slot, and its build would not fit: this leg needs ~10 GiB, as the test says; 40 GiB free on '/data', "
                + "beside ~35 GiB claimed by '/src/first'",
            admitted.Refusal,
            StringComparison.Ordinal);
        Assert.EndsWith($"; the room each heavy leg claims is recorded in '{MachineDispatchQueue.RoomPathFor(record)}'", admitted.Refusal, StringComparison.Ordinal);
        Assert.Single(admitted.Fact.Holders ?? []);

        // Its line points at the record of the room, where the legs it names are, and says the room it last read.
        Assert.Equal(MachineDispatchQueue.RoomPathFor(record), admitted.Fact.Record);
        Assert.StartsWith("this leg needs ~10 GiB, as the test says; 40 GiB free on '/data', beside ~35 GiB claimed by '/src/first'", admitted.Fact.Room, StringComparison.Ordinal);
        Assert.Equal("first", Assert.Single(AdmissionKit.ReadClaims(record)).Holder.Leg);
        Assert.Empty(AdmissionKit.Read(record));

        // A claim's line names who claimed it as a holder's does, never its machine.
        Assert.DoesNotContain("a-machine-named-so", admitted.Refusal, StringComparison.Ordinal);
        Assert.DoesNotContain(said, line => line.Contains("a-machine-named-so", StringComparison.Ordinal));
    }

    /// <summary>
    /// What counts against a leg's room is what other live legs claim on its own filesystem: a claim on another filesystem
    /// counts nothing, and one whose command has ended is reclaimed, said to be.
    /// </summary>
    [Fact]
    public async Task OnlyLiveClaimsOnItsOwnFilesystem_CountAgainstALegsRoom()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var room = new ScriptedRoom(harness.FileSystem, 40 * AdmissionKit.Gibibyte);
        var said = new List<string>();

        AdmissionKit.WriteClaims(
            record,
            new RoomClaim(AdmissionKit.Holder(harness, "elsewhere"), 35 * AdmissionKit.Gibibyte, "/other"),
            new RoomClaim(AdmissionKit.Holder(harness, "gone", processId: 999_999), 35 * AdmissionKit.Gibibyte, "/data"));

        using var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), new ManualClock(), fileSystem: room)
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), said, room: AdmissionKit.Room(10)), TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(0, admitted.Fact.WaitedSeconds);
        Assert.Equal(["elsewhere", "mine"], AdmissionKit.ReadClaims(record).Select(claim => claim.Holder.Leg));
        Assert.Contains("a claim on this machine's room", harness.StandardError.ToString() + harness.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg placed where the room its build fills could not be measured is let start as one whose room cannot be read in
    /// its wait is, its line saying why it could not be measured as it was placed - never a reason nobody gave - its need
    /// claimed against every filesystem here; and a need names where its room is read again or why that could not be
    /// measured, one of the two, never both, never neither - checked where it is made, and set nowhere else: neither has
    /// a setter, so no copy made with another sets one past the check.
    /// </summary>
    [Fact]
    public async Task ALegPlacedWhereItsRoomWasUnmeasured_IsLetStart_SayingWhyAsItWasPlaced()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var said = new List<string>();
        var placed = new RoomNeed(35 * AdmissionKit.Gibibyte, "as the test says", null, ", where WSL keeps its disk", "wsl.exe did not say where the disk is");

        using (var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), new ManualClock())
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), said, room: placed), TestContext.Current.CancellationToken))
        {
            Assert.True(admitted.Fact.Admitted);
            Assert.Equal("its room is unread, so ~35 GiB is claimed against every filesystem here: wsl.exe did not say where the disk is", admitted.Fact.Room);
            Assert.Null(Assert.Single(AdmissionKit.ReadClaims(record)).Filesystem);
        }

        Assert.Equal(
            "A room need names where its room is read again as its leg is admitted, or why that could not be measured as the leg was placed - one of the two; this one names neither. (Parameter 'At')",
            Assert.Throws<ArgumentException>(() => new RoomNeed(AdmissionKit.Gibibyte, "as the test says", null, string.Empty)).Message);
        Assert.Equal(
            "A room need names where its room is read again as its leg is admitted, or why that could not be measured as the leg was placed - one of the two; this one names both. (Parameter 'At')",
            Assert.Throws<ArgumentException>(() => new RoomNeed(AdmissionKit.Gibibyte, "as the test says", "/src/mine/build", string.Empty, "the volume is gone")).Message);
        Assert.Equal(
            [(nameof(RoomNeed.At), false), (nameof(RoomNeed.Unmeasured), false)],
            new[] { nameof(RoomNeed.At), nameof(RoomNeed.Unmeasured) }.Select(name => (name, typeof(RoomNeed).GetProperty(name)!.SetMethod is not null)));
    }

    /// <summary>
    /// A leg whose room cannot be read in its wait is let start, its line saying why, as a leg placed where its room was
    /// unmeasured is - its need claimed against every filesystem of the machine, since nothing says which one it fills, so
    /// a leg on any of them counts it - and a leg whose build needs nothing anyone said is never asked.
    /// </summary>
    [Fact]
    public async Task ARoomThatCannotBeRead_LetsTheLegStart_ClaimedAgainstEveryFilesystem()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var unread = new ScriptedRoom(harness.FileSystem, 40 * AdmissionKit.Gibibyte) { Unreadable = "the volume is gone" };
        var elsewhere = new ScriptedRoom(harness.FileSystem, 40 * AdmissionKit.Gibibyte, filesystem: "/other");
        var said = new List<string>();

        using (var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), new ManualClock(), fileSystem: unread)
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), said, room: AdmissionKit.Room(35)), TestContext.Current.CancellationToken))
        {
            Assert.True(admitted.Fact.Admitted);
            Assert.Equal("its room is unread, so ~35 GiB is claimed against every filesystem here: the volume is gone", admitted.Fact.Room);

            var claim = Assert.Single(AdmissionKit.ReadClaims(record));
            Assert.Null(claim.Filesystem);

            // A leg on another filesystem counts it, and does not fit beside it.
            using var beside = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), new ManualClock(), fileSystem: elsewhere)
                .AdmitAsync(
                    AdmissionKit.Request(AdmissionKit.Rule(settleMost: 0, pollSeconds: 30, maxWaitMinutes: 1), said, "other", AdmissionKit.Room(10, "other")),
                    TestContext.Current.CancellationToken);

            Assert.False(beside.Fact.Admitted);
            Assert.Contains("beside ~35 GiB claimed by '/src/mine'", beside.Refusal, StringComparison.Ordinal);
        }

        Assert.Empty(AdmissionKit.ReadClaims(record));

        using (var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), new ManualClock(), fileSystem: unread)
            .AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), said), TestContext.Current.CancellationToken))
        {
            Assert.True(admitted.Fact.Admitted);
            Assert.Null(admitted.Fact.Room);
        }

        Assert.Empty(AdmissionKit.ReadClaims(record));
    }

    /// <summary>
    /// A room read in a leg's wait and not again decides nothing, as a memory reading lost does not: the leg keeps waiting,
    /// saying what it last read, and is not admitted at the end of its wait, naming that reading and why it could not read
    /// it again. Let start on the lost reading, it would have started into the very disk it waited for.
    /// </summary>
    [Fact]
    public async Task ARoomThatStopsReading_DecidesNothing_AndIsNotAdmittedNamingWhatItLastRead()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var room = new ScriptedRoom(harness.FileSystem, 40 * AdmissionKit.Gibibyte) { Unreadable = "the volume went away", ReadsBeforeUnreadable = 1 };
        var said = new List<string>();

        AdmissionKit.WriteClaims(record, new RoomClaim(AdmissionKit.Holder(harness, "first"), 35 * AdmissionKit.Gibibyte, "/data"));

        using var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), new ManualClock(), fileSystem: room)
            .AdmitAsync(
                AdmissionKit.Request(AdmissionKit.Rule(settleMost: 0, pollSeconds: 30, maxWaitMinutes: 2), said, room: AdmissionKit.Room(10)),
                TestContext.Current.CancellationToken);

        Assert.False(admitted.Fact.Admitted);
        Assert.StartsWith(
            "not admitted after 2m00s: it held a heavy-leg slot, and the room could not be read again: the volume went away; it last read: this leg needs "
                + "~10 GiB, as the test says; 40 GiB free on '/data'",
            admitted.Refusal,
            StringComparison.Ordinal);
        Assert.Single(said, line => line.StartsWith("holds a heavy-leg slot, and could not read the room again: the volume went away", StringComparison.Ordinal));
        Assert.Equal("first", Assert.Single(AdmissionKit.ReadClaims(record)).Holder.Leg);
    }

    /// <summary>
    /// A leg that waited for room settles the memory again before it starts, as one taking a slot does: another leg may
    /// have started while it waited, and a reading taken before that showed nothing of it.
    /// </summary>
    [Fact]
    public async Task ALegThatWaitedForRoom_SettlesTheMemoryAgainBeforeItStarts()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var room = new ScriptedRoom(harness.FileSystem, 40 * AdmissionKit.Gibibyte);
        var said = new List<string>();
        var clock = new ManualClock();

        // Another leg was let start before it, so its first reading is settled; and claims the room until the first poll, as
        // which a third takes a slot.
        var first = AdmissionKit.Holder(harness, "first", slots: 3);

        AdmissionKit.Write(record, first);
        AdmissionKit.WriteClaims(record, new RoomClaim(first, 35 * AdmissionKit.Gibibyte, "/data"));

        var admission = AdmissionKit.Admission(harness, record, new ScriptedGauge(30), clock, fileSystem: room, onWait: () =>
        {
            if (clock.Moved == TimeSpan.FromSeconds(35))
            {
                AdmissionKit.WriteClaims(record);
                AdmissionKit.Write(record, [.. AdmissionKit.Read(record), AdmissionKit.Holder(harness, "third", slots: 3)]);
            }
        });

        using var admitted = await admission.AdmitAsync(
            AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 3, settleMost: 5, pollSeconds: 30), said, room: AdmissionKit.Room(10)),
            TestContext.Current.CancellationToken);

        // A settle, a poll for room, and the third's start waited for: 40 seconds, where starting on the first settle would be 35.
        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(40, admitted.Fact.WaitedSeconds);
    }

    /// <summary>
    /// Two legs asking at once for the one room left never both take it: the claim is read and written under the room
    /// record's lock, so one is let start and the other waits, and is not admitted where the first holds it to the end.
    /// </summary>
    [Fact]
    public async Task TwoLegsAskingAtOnceForTheOneRoomLeft_NeverBothTakeIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var room = new ScriptedRoom(harness.FileSystem, 15 * AdmissionKit.Gibibyte);
        var rule = AdmissionKit.Rule(heavyLegs: 2, settleMost: 0, pollSeconds: 30, maxWaitMinutes: 1);

        var admissions = await Task.WhenAll(
            Task.Run(() => AdmissionKit.Admission(harness, record, new ScriptedGauge(30), new ManualClock(), fileSystem: room)
                .AdmitAsync(AdmissionKit.Request(rule, [], "a", AdmissionKit.Room(10, "a")), TestContext.Current.CancellationToken)),
            Task.Run(() => AdmissionKit.Admission(harness, record, new ScriptedGauge(30), new ManualClock(), fileSystem: room)
                .AdmitAsync(AdmissionKit.Request(rule, [], "b", AdmissionKit.Room(10, "b")), TestContext.Current.CancellationToken)));

        try
        {
            Assert.Single(admissions, admitted => admitted.Fact.Admitted);
            Assert.Contains("its build would not fit", Assert.Single(admissions, admitted => !admitted.Fact.Admitted).Refusal, StringComparison.Ordinal);
            Assert.Single(AdmissionKit.ReadClaims(record));
        }
        finally
        {
            foreach (var admitted in admissions)
            {
                admitted.Dispose();
            }
        }
    }

    /// <summary>
    /// A leg short of room, on a machine that makes room from other trees' idle builds, makes it before it waits - told
    /// what the disk itself lacks of its need, and the room as it read it - says what was removed, claims again, and
    /// starts on the room made, its line and its fact keeping what it removed.
    /// </summary>
    [Fact]
    public async Task ALegShortOfRoom_MakesItFromIdleBuildsFirst_AndStartsOnIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var room = new ScriptedRoom(harness.FileSystem, 4 * AdmissionKit.Gibibyte);
        var said = new List<string>();
        var asked = new List<(long Shortfall, string Filesystem, long Free)>();
        const string Removed = "removed ~6 GiB of other trees' idle builds on '/data' to make room: worktree o1/xa's at '/src/xa/build/x86_64-gcc-debug', "
            + "last built 2026-11-01 08:00 UTC; 4 GiB free before, 10 GiB after";

        using var admitted = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), new ManualClock(), fileSystem: room)
            .AdmitAsync(
                AdmissionKit.Request(AdmissionKit.Rule(maxWaitMinutes: 1), said, room: AdmissionKit.Room(10)) with
                {
                    MakeRoom = (shortfall, read, _) =>
                    {
                        asked.Add((shortfall, read.Filesystem, read.FreeBytes));
                        room.FreeBytes += 6 * AdmissionKit.Gibibyte;

                        return Task.FromResult<MadeRoom?>(new MadeRoom(6 * AdmissionKit.Gibibyte, Removed));
                    },
                },
                TestContext.Current.CancellationToken);

        Assert.True(admitted.Fact.Admitted);
        Assert.Equal(0, admitted.Fact.WaitedSeconds);
        Assert.Equal([(6 * AdmissionKit.Gibibyte, "/data", 4 * AdmissionKit.Gibibyte)], asked);
        Assert.Equal([Removed], admitted.Fact.Reclaimed!);
        Assert.Equal(
            $"admitted at once, memory 30.0% in use (30 of 100 by the test), and its build needs ~10 GiB; 10 GiB free on '/data'; it {Removed}",
            admitted.Fact.Describe());
        Assert.Equal([Removed, admitted.Fact.Describe()!], said);
    }

    /// <summary>
    /// A place that ended the making of a leg's room part way refuses the run, once the leg has said what went by then. Red
    /// where the place is raised alone, or passed over and the leg let start.
    /// </summary>
    [Fact]
    public async Task APlaceThatEndedTheMakingOfRoom_IsRaised_OnceWhatWentIsSaid()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var room = new ScriptedRoom(harness.FileSystem, 4 * AdmissionKit.Gibibyte);
        var said = new List<string>();
        var untold = new UntoldPathException(temp.Path, "/data/locked", "is a directory this process may not look in");

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => AdmissionKit.Admission(harness, temp.Combine("admission.json"), new ScriptedGauge(30), new ManualClock(), fileSystem: room)
            .AdmitAsync(
                AdmissionKit.Request(AdmissionKit.Rule(maxWaitMinutes: 1), said, room: AdmissionKit.Room(10)) with
                {
                    MakeRoom = (_, _, _) =>
                    {
                        room.FreeBytes += 6 * AdmissionKit.Gibibyte;
                        return Task.FromResult<MadeRoom?>(new MadeRoom(6 * AdmissionKit.Gibibyte, "removed ~6 GiB") { Untold = untold });
                    },
                },
                TestContext.Current.CancellationToken));

        Assert.Same(untold, raised);
        Assert.Equal(["removed ~6 GiB"], said);
    }

    /// <summary>
    /// Room is made only for what the disk itself lacks of the leg's need, never for what the other admitted legs claim: a
    /// claim is a leg's whole need while the disk already shows gone what its build has written, and ends with its work,
    /// leaving that build behind. A leg short only of what another leg claims removes nothing and waits; one the disk lacks 2
    /// GiB for, beside 35 another claims, is told 2, never 37.
    /// </summary>
    [Theory]
    [InlineData(20, null)]
    [InlineData(8, 2L)]
    public async Task RoomIsMadeOnlyForWhatTheDiskLacks_NeverForWhatOtherLegsClaim(long freeGibibytes, long? lacksGibibytes)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var room = new ScriptedRoom(harness.FileSystem, freeGibibytes * AdmissionKit.Gibibyte);
        var said = new List<string>();
        var asked = new List<long>();

        AdmissionKit.WriteClaims(record, new RoomClaim(AdmissionKit.Holder(harness, "first"), 35 * AdmissionKit.Gibibyte, "/data"));

        using var refused = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), new ManualClock(), fileSystem: room)
            .AdmitAsync(
                AdmissionKit.Request(AdmissionKit.Rule(settleMost: 0, maxWaitMinutes: 1), said, room: AdmissionKit.Room(10)) with
                {
                    MakeRoom = (shortfall, _, _) =>
                    {
                        asked.Add(shortfall);
                        return Task.FromResult<MadeRoom?>(null);
                    },
                },
                TestContext.Current.CancellationToken);

        Assert.False(refused.Fact.Admitted);
        long[] expected = lacksGibibytes is { } lacks ? [lacks * AdmissionKit.Gibibyte, lacks * AdmissionKit.Gibibyte, lacks * AdmissionKit.Gibibyte] : [];

        Assert.Equal(expected, asked);
        Assert.Null(refused.Fact.Reclaimed);
    }

    /// <summary>
    /// Room that could not be made - every idle build there held - is said once however often the leg looks, and the leg
    /// waits for room as it would have, its fact keeping nothing it did not remove.
    /// </summary>
    [Fact]
    public async Task RoomThatCouldNotBeMade_IsSaidOnce_AndTheLegWaitsAsItWouldHave()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var room = new ScriptedRoom(harness.FileSystem, 4 * AdmissionKit.Gibibyte);
        var said = new List<string>();
        var asked = 0;
        const string Nothing = "no other tree's idle build on '/data' could be removed to make room; worktree o1/xa's build at '/src/xa/build' was left, as a run holds it: it";

        using var refused = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), new ManualClock(), fileSystem: room)
            .AdmitAsync(
                AdmissionKit.Request(AdmissionKit.Rule(settleMost: 0, maxWaitMinutes: 1), said, room: AdmissionKit.Room(10)) with
                {
                    MakeRoom = (_, _, _) =>
                    {
                        asked++;
                        return Task.FromResult<MadeRoom?>(new MadeRoom(0, Nothing));
                    },
                },
                TestContext.Current.CancellationToken);

        Assert.False(refused.Fact.Admitted);
        Assert.Equal(3, asked);
        Assert.Single(said, line => line == Nothing);
        Assert.Null(refused.Fact.Reclaimed);
    }

    /// <summary>
    /// A room read short, made, and then not read again decides nothing: the leg waits, saying what it read before the room
    /// was made, though that was its one reading and of the same look, and is not admitted at the end of its wait.
    /// </summary>
    [Fact]
    public async Task ARoomNotReadAgainOnceItWasMade_DecidesNothing_AndTheLegWaits()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var room = new ScriptedRoom(harness.FileSystem, 4 * AdmissionKit.Gibibyte) { Unreadable = "the volume went away", ReadsBeforeUnreadable = 1 };
        var said = new List<string>();

        using var asked = await AdmissionKit.Admission(harness, temp.Combine("admission.json"), new ScriptedGauge(30), new ManualClock(), fileSystem: room)
            .AdmitAsync(
                AdmissionKit.Request(AdmissionKit.Rule(settleMost: 0, pollSeconds: 30, maxWaitMinutes: 2), said, room: AdmissionKit.Room(10)) with
                {
                    MakeRoom = (_, _, _) => Task.FromResult<MadeRoom?>(new MadeRoom(6 * AdmissionKit.Gibibyte, "removed ~6 GiB")),
                },
                TestContext.Current.CancellationToken);

        const string Last = "the volume went away; it last read: this leg needs ~10 GiB, as the test says; 4 GiB free on '/data'";

        Assert.Equal($"not admitted after 2m00s: it held a heavy-leg slot, and the room could not be read again: {Last}", asked.Refusal);
        Assert.Equal(["removed ~6 GiB", $"holds a heavy-leg slot, and could not read the room again: {Last}"], said);
        Assert.Equal(["removed ~6 GiB"], asked.Fact.Reclaimed!);
    }

    /// <summary>This process as a test's holders see it: each id it names alive until the test ends it.</summary>
    /// <param name="real">This process.</param>
    /// <param name="alive">The ids of the other commands' processes, alive until ended.</param>
    private sealed class EndingProcesses(IProcessIdentity real, params int[] alive) : IProcessIdentity
    {
        private readonly HashSet<int> _alive = [.. alive];

        public int CurrentId => real.CurrentId;

        public string CurrentMachine => real.CurrentMachine;

        public string CurrentSystem => real.CurrentSystem;

        public string? Current => real.Current;

        public bool IsAlive(int processId, string? stamp)
            => processId == real.CurrentId ? real.IsAlive(processId, stamp) : _alive.Contains(processId);

        public string? StampOf(int processId) => processId == real.CurrentId ? real.StampOf(processId) : null;

        public bool SeesInside(string system, int processId, out IReadOnlyList<int> ids) => real.SeesInside(system, processId, out ids);

        public bool IsSame(int processId, string stamp) => processId == real.CurrentId && real.IsSame(processId, stamp);

        public void End(int processId) => _alive.Remove(processId);
    }
}
