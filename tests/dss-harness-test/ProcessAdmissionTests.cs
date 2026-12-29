using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// The process class of a machine's dispatch queue: each shard of a leg's tests takes one of its slots while its runner
/// works, across every command this user runs on the machine, by the rules the heavy class's units are admitted by, in
/// records of its own - and holds nothing another unit could wait on for ever.
/// </summary>
public sealed class ProcessAdmissionTests
{
    /// <summary>How every refusal under a process slot ends: why the leg did not wait on, where another would.</summary>
    private const string ForItsSlot = "; a shard of a test started this command, and what holds it back could be waiting for that shard's "
        + "process slot, so it waits for its own command's legs alone";

    /// <summary>
    /// A shard's unit is kept in the process class's own record, never among the heavy legs, where a build from before the
    /// class would count it as one of them: a machine of one heavy leg and one process unit holds one of each at once, and
    /// each class counts only its own.
    /// </summary>
    [Fact]
    public void AProcessUnit_StandsInItsClassesOwnRecord_AndNeverCountsAsAHeavyLeg()
    {
        using var machine = new Machine(heavy: 1, processes: 1);
        var leg = machine.Ask("linux", DispatchClassName.Heavy);
        var shard = machine.Ask("linux/s1of2", DispatchClassName.Process);
        var next = machine.Ask("linux/s2of2", DispatchClassName.Process);

        Assert.Equal((true, true, false), (machine.Queue.Look(leg).Holding, machine.Queue.Look(shard).Holding, machine.Queue.Look(next).Holding));
        Assert.Equal(["linux"], AdmissionKit.Read(machine.Record).Select(entry => entry.Leg));
        Assert.Equal(["linux/s1of2", "linux/s2of2"], AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(machine.Record)).Select(entry => entry.Leg));

        leg.Dispose();
        Assert.False(machine.Queue.Look(next).Holding);

        shard.Dispose();
        Assert.True(machine.Queue.Look(next).Holding);
        Assert.Empty(AdmissionKit.Read(machine.Record));
    }

    /// <summary>
    /// The process class takes as many units at once as its own count says, never the heavy legs': the machine's own count
    /// where its settings file declares one, whatever each command's rule allows, and else the fewest any holder or the unit
    /// itself allows.
    /// </summary>
    [Theory]
    [InlineData(2, 5, 2)]
    [InlineData(null, 3, 3)]
    public void AsManyProcessUnitsRunAtOnce_AsTheMachineDeclares_ElseAsTheirRuleAllows(int? machines, int allowed, int together)
    {
        using var machine = new Machine(heavy: 1, processes: machines);
        var places = Enumerable.Range(1, 6).Select(shard => machine.Ask($"linux/s{shard}of6", DispatchClassName.Process, allowed)).ToList();

        Assert.Equal(together, places.Count(place => machine.Queue.Look(place).Holding));
    }

    /// <summary>
    /// Where the machine's settings file declares no count, a process unit asks by its rule's processes, never by its heavy
    /// legs: a machine that takes one leg at once and two processes takes two of that leg's shards.
    /// </summary>
    [Fact]
    public async Task AProcessUnit_AsksByItsRulesProcesses_NeverByItsHeavyLegs()
    {
        using var machine = new Machine(heavy: null, processes: null);
        var admission = AdmissionKit.Admission(machine.Queue, new ScriptedGauge(10), machine.Clock);
        var request = AdmissionKit.Request(AdmissionKit.Rule(heavyLegs: 1) with { Processes = 2 }, []) with { Class = DispatchClassName.Process, Waits = false };

        using var first = await admission.AdmitAsync(request with { Leg = "linux/s1of3" }, TestContext.Current.CancellationToken);
        using var second = await admission.AdmitAsync(request with { Leg = "linux/s2of3" }, TestContext.Current.CancellationToken);
        using var third = await admission.AdmitAsync(request with { Leg = "linux/s3of3" }, TestContext.Current.CancellationToken);

        Assert.Equal((true, true, false), (first.Fact.Admitted, second.Fact.Admitted, third.Fact.Admitted));
    }

    /// <summary>
    /// Process units are served by the fair order heavy legs are, each tenant charged for its own: a tenant whose shard
    /// holds the one slot waits with its second behind another tenant's first, which asked after it.
    /// </summary>
    [Fact]
    public void ProcessUnits_AreServedByTheFairOrder_NotByWhoAskedFirst()
    {
        using var machine = new Machine(heavy: 1, processes: 1);
        var first = machine.Ask("a/s1of2", DispatchClassName.Process, repository: "/src/a");

        Assert.True(machine.Queue.Look(first).Holding);

        var second = machine.Ask("a/s2of2", DispatchClassName.Process, repository: "/src/a");
        var theirs = machine.Ask("b/s1of2", DispatchClassName.Process, repository: "/src/b");

        first.Dispose();

        var standing = machine.Queue.Look(second);

        Assert.False(standing.Holding);
        Assert.Equal(new QueueAhead(DispatchClassName.Process, ["local/src/b"]), standing.TenantsAhead);
        Assert.True(machine.Queue.Look(theirs).Holding);
    }

    /// <summary>
    /// What a process unit costs is read from how long units of its name held their process slots, kept beside that class's
    /// record, and never from a heavy leg's of the same name.
    /// </summary>
    [Fact]
    public void AProcessUnitsCost_IsItsOwnClassesHistory()
    {
        using var machine = new Machine(heavy: 1, processes: 1);
        var leg = machine.Ask("unit", DispatchClassName.Heavy);

        Assert.True(machine.Queue.Look(leg).Holding);
        leg.Ran(TimeSpan.FromMinutes(40));

        var shard = machine.Ask("unit", DispatchClassName.Process);

        Assert.True(machine.Queue.Look(shard).Holding);
        shard.Ran(TimeSpan.FromMinutes(7));

        Assert.Equal((40, 7), (machine.Ask("unit", DispatchClassName.Heavy).Unit.Cost, machine.Ask("unit", DispatchClassName.Process).Unit.Cost));
    }

    /// <summary>
    /// A process unit whose command crashed keeps no slot: its entry is reclaimed by the next unit that looks, which takes
    /// the slot, and says whose it was.
    /// </summary>
    [Fact]
    public void AProcessUnitWhoseProcessEnded_IsReclaimedByTheNextLook()
    {
        using var machine = new Machine(heavy: 1, processes: 1);
        var process = MachineDispatchQueue.ProcessPathFor(machine.Record);
        var mine = machine.Ask("linux/s1of1", DispatchClassName.Process);

        AdmissionKit.Write(process, [AdmissionKit.Holder(machine.Harness, "crashed/s1of4", processId: int.MaxValue - 3), .. AdmissionKit.Read(process)]);

        Assert.True(machine.Queue.Look(mine).Holding);
        Assert.Equal(["linux/s1of1"], AdmissionKit.Read(process).Select(entry => entry.Leg));
        Assert.Contains("Reclaimed a process slot from '/src/crashed/s1of4'", machine.Harness.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A process unit takes its slot and nothing more: the machine's memory and room, which its leg's heavy slot was taken
    /// by, are not weighed again for each of its shards - a machine at 99% runs them - and what is said of it is its slot.
    /// </summary>
    [Fact]
    public async Task AProcessUnit_TakesItsSlotWithoutWeighingTheMemoryOrTheRoomAgain()
    {
        using var machine = new Machine(heavy: 1, processes: 1);
        var gauge = new ScriptedGauge(99);
        var said = new List<string>();
        var told = new List<AdmissionTold>();
        var held = machine.Ask("other/s1of1", DispatchClassName.Process, repository: "/src/other", run: "run-other");

        Assert.True(machine.Queue.Look(held).Holding);

        var admitted = await AdmissionKit.Admission(machine.Queue, gauge, machine.Clock, onWait: () =>
            {
                held.Dispose();
                AdmissionKit.Dated(MachineDispatchQueue.ProcessPathFor(machine.Record));
            })
            .AdmitAsync(
                AdmissionKit.Request(AdmissionKit.Rule(), said, room: AdmissionKit.Room(1_000_000)) with { Class = DispatchClassName.Process, Told = told.Add },
                TestContext.Current.CancellationToken);

        Assert.Equal(
            new AdmissionFact(true, 1, Record: MachineDispatchQueue.ProcessPathFor(machine.Record)),
            admitted.Fact);
        Assert.Equal(0, gauge.Reads);
        Assert.Empty(AdmissionKit.ReadClaims(machine.Record));
        Assert.Equal(
            [
                $"waits for one of this machine's 1 process slot(s) as tenant 'local/src/mine', 1 unit(s) ahead; held by {held.Entry.Describe()}",
                "admitted after 1s",
            ],
            said);

        admitted.Dispose();

        Assert.Equal(
            [
                new AdmissionTold(AdmissionStage.Queue, new QueueAhead(DispatchClassName.Process, ["local/src/other"])),
                new AdmissionTold(AdmissionStage.Taken),
                new AdmissionTold(AdmissionStage.Ended),
            ],
            told);
        Assert.Empty(AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(machine.Record)));
    }

    /// <summary>
    /// A process unit waits as long as the machine allows behind another command's units, and is then refused with what
    /// held the slots and the record they are in - but a wait behind its own run's alone never counts, as certain to end:
    /// one behind them past that time is admitted once they end.
    /// </summary>
    [Theory]
    [InlineData("run-other", false)]
    [InlineData("run-mine", true)]
    public async Task AProcessUnitsWait_IsBoundedBehindAnotherCommand_AndNeverBehindItsOwnRun(string holdersRun, bool admitted)
    {
        using var machine = new Machine(heavy: 1, processes: 1);
        var held = machine.Ask("other/s1of1", DispatchClassName.Process, run: holdersRun);

        Assert.True(machine.Queue.Look(held).Holding);

        using var asked = await AdmissionKit.Admission(machine.Queue, new ScriptedGauge(10), machine.Clock, onWait: () =>
            {
                if (machine.Clock.Moved > TimeSpan.FromMinutes(10))
                {
                    held.Dispose();
                }
            })
            .AdmitAsync(
                AdmissionKit.Request(AdmissionKit.Rule(maxWaitMinutes: 2), []) with { Class = DispatchClassName.Process },
                TestContext.Current.CancellationToken);

        Assert.Equal(admitted, asked.Fact.Admitted);
        Assert.Equal(
            admitted
                ? null
                : $"not admitted after 2m00s waiting for one of this machine's 1 process slot(s), held by {held.Entry.Describe()}; "
                    + $"the machine's process units are recorded in '{MachineDispatchQueue.ProcessPathFor(machine.Record)}'",
            asked.Refusal);
    }

    /// <summary>
    /// A heavy program's unit that says why it is heavy by its name (AdmissionRequest.Why) says it after each line its
    /// admission says - its wait, its admission after one - and after its refusal, which a leg's or a command's --json detail
    /// gives; taken at once, it says no line, of it or of anything else. Red where a line or the refusal is said without it
    /// (LegAdmission's Say, Take and Refuse; AdmissionRequest.Said).
    /// </summary>
    [Fact]
    public async Task AUnitsWhy_IsSaidAfterEachLineOfItsAdmission_AndAfterItsRefusal_NeverAtOnce()
    {
        const string Why = "'npm' is heavy by its name, for '/src/mine/package.json' is there but does not read: no JSON";
        using var machine = new Machine(heavy: 1, processes: 1);
        var said = new List<string>();
        var request = AdmissionKit.Request(AdmissionKit.Rule(maxWaitMinutes: 2), said) with
        {
            Class = DispatchClassName.Process,
            SaysAdmittedAtOnce = false,
            Why = Why,
        };

        using (var atOnce = await AdmissionKit.Admission(machine.Queue, new ScriptedGauge(10), machine.Clock).AdmitAsync(request, TestContext.Current.CancellationToken))
        {
            Assert.True(atOnce.Fact.Admitted);
        }

        Assert.Empty(said);

        var held = machine.Ask("other/s1of1", DispatchClassName.Process, repository: "/src/other", run: "run-other");

        Assert.True(machine.Queue.Look(held).Holding);

        using (var waited = await AdmissionKit.Admission(machine.Queue, new ScriptedGauge(10), machine.Clock, onWait: () =>
            {
                held.Dispose();
                AdmissionKit.Dated(MachineDispatchQueue.ProcessPathFor(machine.Record));
            })
            .AdmitAsync(request, TestContext.Current.CancellationToken))
        {
            Assert.True(waited.Fact.Admitted);
        }

        Assert.Equal(
            [
                $"waits for one of this machine's 1 process slot(s) as tenant 'local/src/mine', 1 unit(s) ahead; held by {held.Entry.Describe()}; {Why}",
                $"admitted after 1s; {Why}",
            ],
            said);

        said.Clear();

        var holding = machine.Ask("other/s1of1", DispatchClassName.Process, repository: "/src/other", run: "run-other");

        Assert.True(machine.Queue.Look(holding).Holding);

        using var refused = await AdmissionKit.Admission(machine.Queue, new ScriptedGauge(10), machine.Clock).AdmitAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(
            $"not admitted after 2m00s waiting for one of this machine's 1 process slot(s), held by {holding.Entry.Describe()}; "
                + $"the machine's process units are recorded in '{MachineDispatchQueue.ProcessPathFor(machine.Record)}'; {Why}",
            refused.Refusal);
        Assert.NotEmpty(said);
        Assert.All(said, line => Assert.EndsWith($"; {Why}", line, StringComparison.Ordinal));
    }

    /// <summary>
    /// A unit asked not to wait - one more slot beside the one its caller holds - is answered by its first look: refused
    /// where none is free, even behind its own run's units, having waited nothing and leaving its place; and taken where one is.
    /// </summary>
    [Fact]
    public async Task AUnitThatDoesNotWait_IsAnsweredByItsFirstLook()
    {
        using var machine = new Machine(heavy: 1, processes: 2);
        var held = machine.Ask("mine/s1of3", DispatchClassName.Process, run: "run-mine");
        var admission = AdmissionKit.Admission(machine.Queue, new ScriptedGauge(10), machine.Clock);
        var request = AdmissionKit.Request(AdmissionKit.Rule(), []) with { Class = DispatchClassName.Process, Waits = false };

        Assert.True(machine.Queue.Look(held).Holding);

        using var taken = await admission.AdmitAsync(request, TestContext.Current.CancellationToken);
        using var refused = await admission.AdmitAsync(request with { Leg = "mine/s3of3" }, TestContext.Current.CancellationToken);

        Assert.Equal((true, false), (taken.Fact.Admitted, refused.Fact.Admitted));
        Assert.StartsWith("not admitted without a wait for one of this machine's 2 process slot(s), held by ", refused.Refusal, StringComparison.Ordinal);
        Assert.Equal(TimeSpan.Zero, machine.Clock.Moved);
        Assert.Equal(["mine/s1of3", "mine"], AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(machine.Record)).Select(entry => entry.Leg));
    }

    /// <summary>
    /// What runs under a process slot of this machine - a command a test of a shard started - never waits for a heavy one
    /// another command holds, which could be keeping it while its own shards wait for that process slot: a free one is
    /// taken, and where none is the first look answers, saying why. Under a slot of another machine's record, or under none,
    /// it waits.
    /// </summary>
    [Theory]
    [InlineData("own", true)]
    [InlineData("another's", false)]
    [InlineData(null, false)]
    public async Task UnderAProcessSlot_NothingWaitsForAHeavyOne(string? slot, bool under)
    {
        using var machine = new Machine(heavy: 1, processes: 1);
        var admission = AdmissionKit.Admission(
            machine.Queue,
            new ScriptedGauge(10),
            machine.Clock,
            under: slot == "own" ? MachineDispatchQueue.ProcessPathFor(machine.Record) : slot);
        var request = AdmissionKit.Request(AdmissionKit.Rule(maxWaitMinutes: 2), []);

        using var taken = await admission.AdmitAsync(request, TestContext.Current.CancellationToken);
        using var refused = await admission.AdmitAsync(request with { RunId = "run-nested", Leg = "nested" }, TestContext.Current.CancellationToken);

        Assert.Equal(under, admission.UnderAProcessSlot);
        Assert.Equal((true, false), (taken.Fact.Admitted, refused.Fact.Admitted));
        Assert.Equal(under ? TimeSpan.Zero : TimeSpan.FromMinutes(2), machine.Clock.Moved);

        if (under)
        {
            Assert.StartsWith("not admitted without a wait for one of this machine's 1 heavy-leg slot(s), held by ", refused.Refusal, StringComparison.Ordinal);
            Assert.EndsWith(ForItsSlot, refused.Refusal, StringComparison.Ordinal);
        }
        else
        {
            Assert.StartsWith("not admitted after 2m00s waiting for ", refused.Refusal, StringComparison.Ordinal);
        }

        Assert.Equal(["mine"], AdmissionKit.Read(machine.Record).Select(entry => entry.Leg));
    }

    /// <summary>
    /// Under a process slot a leg still waits for its own command's legs, which ask for no process slot and so end, though
    /// the leg whose shard started the command holds a heavy slot all the while - and only until another command's takes
    /// the slot they give back, or is ahead of it in line for one: then it is not admitted.
    /// </summary>
    [Theory]
    [InlineData(Another.None)]
    [InlineData(Another.TakesTheSlot)]
    [InlineData(Another.IsAhead)]
    public async Task UnderAProcessSlot_ALegWaitsForItsOwnCommandsLegsAlone(Another another)
    {
        using var machine = new Machine(heavy: 2, processes: 1);
        var outer = machine.Ask("outer", DispatchClassName.Heavy, repository: "/src/outer", run: "run-outer");
        var held = machine.Ask("first", DispatchClassName.Heavy, run: "run-mine");
        SlotPlace? theirs = null;
        var said = new List<string>();
        var waits = 0;
        var admission = AdmissionKit.Admission(
            machine.Queue,
            new ScriptedGauge(10),
            machine.Clock,
            under: MachineDispatchQueue.ProcessPathFor(machine.Record),
            onWait: () =>
            {
                // Seen waiting twice: its own command's slot is then free, another command's leg takes it, or one is served
                // first for it though it is not free yet.
                if (++waits == 2)
                {
                    theirs = another == Another.None ? null : machine.Ask("theirs", DispatchClassName.Heavy, repository: "/src/theirs", run: "run-theirs");

                    if (another != Another.IsAhead)
                    {
                        held.Dispose();
                    }

                    Assert.Equal(another == Another.TakesTheSlot, theirs is not null && machine.Queue.Look(theirs).Holding);
                    AdmissionKit.Dated(machine.Record);
                }
            });

        Assert.True(machine.Queue.Look(outer).Holding);
        Assert.True(machine.Queue.Look(held).Holding);

        using var second = await admission.AdmitAsync(
            AdmissionKit.Request(AdmissionKit.Rule(pollSeconds: 30, maxWaitMinutes: 90), said) with { Leg = "second" },
            TestContext.Current.CancellationToken);

        Assert.Equal((another == Another.None, 2, TimeSpan.FromSeconds(2)), (second.Fact.Admitted, waits, machine.Clock.Moved));
        Assert.StartsWith(
            "waits for one of this machine's 2 heavy-leg slot(s) as tenant 'local/src/mine', 2 leg(s) ahead, and it waits for its own command's alone, "
                + "which does not count against the 1h30m it may wait; held by ",
            said[0],
            StringComparison.Ordinal);

        if (another != Another.None)
        {
            Assert.StartsWith(
                "not admitted after 2s (2s of it behind its own command's legs, which does not count) waiting for one of this machine's 2 heavy-leg slot(s), held by ",
                second.Refusal,
                StringComparison.Ordinal);
            Assert.EndsWith(ForItsSlot, second.Refusal, StringComparison.Ordinal);
        }
    }

    /// <summary>What another command's leg does as a leg under a process slot waits for its own command's.</summary>
    public enum Another
    {
        /// <summary>There is none.</summary>
        None,

        /// <summary>It takes the slot they give back.</summary>
        TakesTheSlot,

        /// <summary>It is served before the one that waits, once one is given back.</summary>
        IsAhead,
    }

    /// <summary>
    /// Under a process slot the memory is decided as it is first read: what fills it could be waiting for that slot. High, it
    /// refuses the leg at once, with nothing dropped for it and its heavy slot given back; low, the leg starts on that one
    /// reading, though another holds a slot, for a settle is a wait too.
    /// </summary>
    [Theory]
    [InlineData(99, false)]
    [InlineData(10, true)]
    public async Task UnderAProcessSlot_TheMemoryIsDecidedAsItIsFirstRead(double percent, bool admitted)
    {
        using var machine = new Machine(heavy: 2, processes: 1);
        var outer = machine.Ask("outer", DispatchClassName.Heavy, repository: "/src/outer", run: "run-outer");
        var gauge = new ScriptedGauge(percent);
        var drops = 0;

        Assert.True(machine.Queue.Look(outer).Holding);

        using var asked = await AdmissionKit.Admission(machine.Queue, gauge, machine.Clock, under: MachineDispatchQueue.ProcessPathFor(machine.Record))
            .AdmitAsync(
                AdmissionKit.Request(AdmissionKit.Rule(maxMemoryPercent: 76), []) with
                {
                    DropPageCache = _ =>
                    {
                        drops++;
                        return Task.FromResult<PageCacheDrop?>(null);
                    },
                },
                TestContext.Current.CancellationToken);

        Assert.Equal((admitted, 1, 0, TimeSpan.Zero), (asked.Fact.Admitted, gauge.Reads, drops, machine.Clock.Moved));
        Assert.Equal(
            admitted ? null : $"not admitted without a wait: it held a heavy-leg slot, and the memory 99.0% in use (99 of 100 by the test) was not below 76%{ForItsSlot}",
            asked.Refusal);

        string[] holding = admitted ? ["outer", "mine"] : ["outer"];

        Assert.Equal(holding, AdmissionKit.Read(machine.Record).Select(entry => entry.Leg));
    }

    /// <summary>
    /// Under a process slot the room is decided as it is first read, once room was made where the machine says so: short for
    /// what another leg claims, short of the disk while another leg makes room, and read short and made, then not read again,
    /// it refuses the leg at once, saying which, with no room claimed and its heavy slot given back.
    /// </summary>
    [Theory]
    [InlineData(Short.OfWhatAnotherClaims)]
    [InlineData(Short.WhileAnotherMakesRoom)]
    [InlineData(Short.ThenNotReadAgain)]
    public async Task UnderAProcessSlot_TheRoomIsDecidedAsItIsFirstRead(Short shortOf)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        var clock = new ManualClock();
        var other = AdmissionKit.Holder(harness, "first");
        var claimed = shortOf == Short.OfWhatAnotherClaims;
        var room = new ScriptedRoom(harness.FileSystem, (claimed ? 40 : 4) * AdmissionKit.Gibibyte)
        {
            Unreadable = shortOf == Short.ThenNotReadAgain ? "the volume went away" : null,
            ReadsBeforeUnreadable = 1,
        };
        var making = 0;

        if (claimed)
        {
            AdmissionKit.WriteClaims(record, new RoomClaim(other, 35 * AdmissionKit.Gibibyte, "/data"));
        }

        using var asked = await AdmissionKit.Admission(harness, record, new ScriptedGauge(30), clock, fileSystem: room, under: MachineDispatchQueue.ProcessPathFor(record))
            .AdmitAsync(
                AdmissionKit.Request(AdmissionKit.Rule(), [], room: AdmissionKit.Room(10)) with
                {
                    MakeRoom = (_, _, _) =>
                    {
                        making++;
                        return Task.FromResult<MadeRoom?>(
                            shortOf == Short.WhileAnotherMakesRoom
                                ? new MadeRoom(0, "another leg makes room there") { Behind = true }
                                : new MadeRoom(6 * AdmissionKit.Gibibyte, "removed ~6 GiB"));
                    },
                },
                TestContext.Current.CancellationToken);

        const string Needs = "this leg needs ~10 GiB, as the test says; ";
        var where = MachineDispatchQueue.RoomPathFor(record);
        var why = shortOf switch
        {
            Short.OfWhatAnotherClaims => $"its build would not fit: {Needs}40 GiB free on '/data', beside ~35 GiB claimed by {other.Describe()}; the room each heavy leg claims is recorded in '{where}'",
            Short.WhileAnotherMakesRoom => $"its build would not fit: {Needs}4 GiB free on '/data'; the room each heavy leg claims is recorded in '{where}'",
            _ => $"the room could not be read again: the volume went away; it last read: {Needs}4 GiB free on '/data'",
        };

        Assert.Equal($"not admitted without a wait: it held a heavy-leg slot, and {why}{ForItsSlot}", asked.Refusal);
        Assert.Equal((claimed ? 0 : 1, TimeSpan.Zero), (making, clock.Moved));

        string[] claims = claimed ? ["first"] : [];

        Assert.Equal(claims, AdmissionKit.ReadClaims(record).Select(claim => claim.Holder.Leg));
        Assert.Empty(AdmissionKit.Read(record));
    }

    /// <summary>How the room of a leg under a process slot is short.</summary>
    public enum Short
    {
        /// <summary>The disk has it, and another leg claims it.</summary>
        OfWhatAnotherClaims,

        /// <summary>The disk lacks it, and another leg is making room there.</summary>
        WhileAnotherMakesRoom,

        /// <summary>The disk lacked it, room was made, and it could not be read after that.</summary>
        ThenNotReadAgain,
    }

    /// <summary>
    /// A shard let in and then held back by the memory never worked under its slot, so what it gives back says nothing of
    /// how long the next one will hold its own: its cost stays that of one never timed, and its caller is told it ended.
    /// </summary>
    [Fact]
    public async Task ASlotGivenBackUnused_LeavesNoTimeBehind()
    {
        using var machine = new Machine(heavy: 1, processes: 1);
        var told = new List<AdmissionTold>();
        var admission = AdmissionKit.Admission(machine.Queue, new ScriptedGauge(10), machine.Clock);
        var request = AdmissionKit.Request(AdmissionKit.Rule(), []) with { Command = "test", Leg = "unit", Class = DispatchClassName.Process, Told = told.Add };

        using (var unused = await admission.AdmitAsync(request, TestContext.Current.CancellationToken))
        {
            machine.Clock.Advance(TimeSpan.FromMinutes(40));
            unused.GiveBackUnused();

            Assert.Empty(AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(machine.Record)));
        }

        Assert.Equal([new AdmissionTold(AdmissionStage.Taken), new AdmissionTold(AdmissionStage.Ended)], told);

        using (await admission.AdmitAsync(request, TestContext.Current.CancellationToken))
        {
            machine.Clock.Advance(TimeSpan.FromMinutes(7));
        }

        Assert.Equal(7, machine.Ask("unit", DispatchClassName.Process).Unit.Cost);
    }

    /// <summary>
    /// A process unit asks once its leg's work has begun, so a settings file put wrong as that work runs never ends the leg:
    /// the unit is weighed by the count of processes the file declared as the work began, which the queue says once.
    /// </summary>
    [Fact]
    public async Task ASettingsFilePutWrongAsTheLegRuns_WeighsAShardByTheProcessesItDeclared()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("admission.json");
        const string Unread = "This machine's settings file could not be read.";
        var queue = new MachineDispatchQueue(harness.FileSystem, harness.Output, harness.Identity, record, () => throw new ConfigException("not asked of a shard"), machineProcesses: () => throw new ConfigException(Unread));
        var begun = new AdmissionReading(null, new AdmissionSettings { HeavyLegs = 9, Processes = 2 }, null);
        var admission = AdmissionKit.Admission(queue, new ScriptedGauge(10), new ManualClock());
        var asked = new List<bool>();

        foreach (var shard in new[] { "s1of3", "s2of3", "s3of3" })
        {
            var unit = await admission.AdmitAsync(
                AdmissionKit.Request(AdmissionKit.Rule(), [], leg: $"mine/{shard}") with { Class = DispatchClassName.Process, Waits = false, WorkBegunBy = begun },
                TestContext.Current.CancellationToken);

            asked.Add(unit.Fact.Admitted);
        }

        Assert.Equal([true, true, false], asked);
        Assert.Equal(
            [
                $"admission: WARN - {Unread} The units of a leg whose work had begun - the shards of a test - are still admitted, each by the "
                    + "count the file declared as that work began.",
            ],
            harness.StandardError.ToString().Split(Environment.NewLine).Where(line => line.Contains("WARN", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The queue shows the process class as it shows the heavy one: its own capacity - the machine's count, else the fewest
    /// a holder or the next unit allows, else the rule's, and its logical processors where the rule declares none - with who
    /// holds and who waits. Its shards take slots where no section declares admission too, so its capacity stands there,
    /// and the heavy class's does not.
    /// </summary>
    [Fact]
    public void TheQueue_ShowsTheProcessClass_WithItsOwnCapacityHoldersAndWaitingUnits()
    {
        using var declared = new Machine(heavy: 1, processes: 1);
        using var undeclared = new Machine(heavy: null, processes: null);

        Assert.Equal(
            new int?[] { 12, Environment.ProcessorCount, Environment.ProcessorCount },
            new[] { AdmissionKit.Rule() with { Processes = 12 }, AdmissionKit.Rule(), null }.Select(rule => undeclared.Queue.Queue(rule)[1].Capacity));
        Assert.Null(undeclared.Queue.Queue(null)[0].Capacity);

        Assert.True(undeclared.Queue.Look(undeclared.Ask("wide", DispatchClassName.Process, slots: 5)).Holding);
        undeclared.Ask("narrow", DispatchClassName.Process, slots: 3, repository: "/src/narrow");
        Assert.Equal(3, undeclared.Queue.Queue(AdmissionKit.Rule())[1].Capacity);

        Assert.True(declared.Queue.Look(declared.Ask("linux/s1of2", DispatchClassName.Process)).Holding);
        declared.Ask("linux/s2of2", DispatchClassName.Process);

        var classes = declared.Queue.Queue(AdmissionKit.Rule() with { Processes = 12 });
        var process = classes[1];

        Assert.Equal((DispatchClassName.Process, 1, true), (process.Class, process.Capacity ?? -1, process.Asked));
        Assert.Equal(["linux/s1of2"], process.Holders.Select(unit => unit.Entry.Leg));
        Assert.Equal(["linux/s2of2"], process.Waiting.Select(unit => unit.Entry.Leg));
        Assert.Empty(classes[0].Holders.Concat(classes[0].Waiting));
    }

    /// <summary>
    /// No two commands wait on each other, whatever the counts and whoever is looked at first: four commands of three
    /// repositories, each with three legs that take a heavy slot, run four shards at once - each taking a process slot while
    /// it runs - and give the heavy slot back once all have ended, always reach the end. Each pass looks at every leg and
    /// shard of every command once, in an order of its own; a pass after which none has moved is a deadlock, and never
    /// more of a class hold than its count allows. A command that crashes half-way, its slots never given back, stops none
    /// of the others.
    /// </summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(1, 3)]
    [InlineData(3, 2)]
    public void NoCommandsLegsAndShards_EverWaitOnEachOther_WhateverTheCounts(int heavy, int processes)
    {
        foreach (var seed in Enumerable.Range(1, 4))
        {
            using var machine = new Machine(heavy, processes);
            var ended = new HashSet<int>();
            var random = new Random(seed);
            var commands = Enumerable.Range(1, 4).Select(command => new Command(machine, command, ended)).ToList();
            var legs = commands.SelectMany(command => command.Legs).ToList();
            var passes = 0;

            while (legs.Any(leg => !leg.Ended))
            {
                var moved = false;

                foreach (var leg in legs.OrderBy(_ => random.Next()).ToList())
                {
                    moved |= leg.Step(random);

                    Assert.InRange(legs.Count(one => one.HoldsHeavy && !ended.Contains(one.Process)), 0, heavy);
                    Assert.InRange(legs.Where(one => !ended.Contains(one.Process)).Sum(one => one.Running), 0, processes);
                }

                Assert.True(moved, $"seed {seed}: nothing moved in a pass, with {legs.Count(leg => !leg.Ended)} leg(s) left");

                // The second command crashes once the passes have begun to hand slots around, holding what it holds.
                if (++passes == 6)
                {
                    ended.Add(commands[1].Process);
                    legs.RemoveAll(leg => leg.Process == commands[1].Process);
                }
            }

            Assert.Equal(3 * 3 * 4, commands.Where(command => !ended.Contains(command.Process)).SelectMany(command => command.Legs).Sum(leg => leg.Ran));
        }
    }

    /// <summary>
    /// Nothing waits for ever on a machine whose legs and shards fill its memory and claim its room, whoever asks first:
    /// each command has a leg here, whose shards start as a run's do, and one in a WSL distribution, whose turns and slots
    /// are held for it; and the first shard here starts a command of its own, with two legs, under its process slot. Each
    /// command asks at once for all its legs, and each leg for all its shards. Every leg of the commands that are under no
    /// slot is taken, one under a slot is taken or refused, and all end: with never more heavy legs or process slots held
    /// than the machine has, nor more shards of one run at once than it lets run, and nothing left held or claimed. The
    /// first two have one or few slots of each class; in the third the memory of two legs is past the limit, and in the last
    /// the room takes two, while a heavy slot stays free for the command under a slot, whose legs would else wait for what
    /// the other legs hold as their shards wait for that slot. The time limit is what a deadlock is found by alone.
    /// </summary>
    [Theory]
    [InlineData(1, 1, 1, 3, 5, 1)]
    [InlineData(2, 3, 2, 3, 30, 1)]
    [InlineData(5, 1, 2, 2, 40, 1)]
    [InlineData(5, 1, 2, 2, 5, 6)]
    public async Task CommandsThatAskAtOnce_AllEnd_WhateverFillsTheMachine(int heavy, int processes, int turns, int commands, int percentALeg, int gibibytesALeg)
    {
        using var machine = new Machine(heavy, processes, freeGibibytes: 14);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var busy = new Busy(machine, turns, percentALeg, gibibytesALeg);
        var all = Task.WhenAll(Enumerable.Range(0, commands).Select(_ => busy.CommandAsync(under: null, stop.Token)));

        try
        {
            await all.WaitAsync(TestBound.Hang, stop.Token);
        }
        finally
        {
            await stop.CancelAsync();
            await Task.WhenAny(all);
        }

        Assert.Equal((2 * commands, commands), (busy.Taken, busy.Nested));
        Assert.InRange(busy.Heavy.Most, 1, heavy);
        Assert.InRange(busy.Processes.Most, 1, processes);
        Assert.Equal((0, 0), (busy.Heavy.Now, busy.Processes.Now));
        Assert.Empty(AdmissionKit.Read(machine.Record));
        Assert.Empty(AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(machine.Record)));
        Assert.Empty(AdmissionKit.ReadClaims(machine.Record));
    }

    /// <summary>
    /// A step is held while its leg's shards all wait for process slots, though the leg holds its own heavy slot meanwhile:
    /// that slot runs nothing, so the wait is the machine's and not the step's run. A shard let start runs the leg again,
    /// and so does its own slot while no shard asks - as it builds.
    /// </summary>
    [Fact]
    public void AStepIsHeld_WhileEveryShardOfItsLegsWaits_ThoughTheLegHoldsItsHeavySlot()
    {
        var hold = new LegStepRunner.StepHold();
        var ahead = new QueueAhead(DispatchClassName.Process, ["local/src/them"]);

        hold.Placed(["linux"]);
        hold.Admitting("linux", "linux", new AdmissionTold(AdmissionStage.Taken));
        Assert.Empty(hold.Held().On);

        hold.Admitting("linux", "linux/s1of2", new AdmissionTold(AdmissionStage.Queue, ahead));
        hold.Admitting("linux", "linux/s2of2", new AdmissionTold(AdmissionStage.Queue, ahead));
        Assert.Equal([FlowWaits.MachineQueue], hold.Held().On);
        Assert.Equal([ahead], hold.Held().Ahead);

        hold.Admitting("linux", "linux/s1of2", new AdmissionTold(AdmissionStage.Taken));
        Assert.Empty(hold.Held().On);

        hold.Admitting("linux", "linux/s1of2", new AdmissionTold(AdmissionStage.Ended));
        Assert.Equal([FlowWaits.MachineQueue], hold.Held().On);

        hold.Admitting("linux", "linux/s2of2", new AdmissionTold(AdmissionStage.Ended));
        Assert.Empty(hold.Held().On);
    }

    /// <summary>One command of the machine's: a process of its own, whose queue reads the same records, with three legs.</summary>
    private sealed class Command
    {
        public Command(Machine machine, int number, HashSet<int> ended)
        {
            Process = 70_000 + number;

            var queue = machine.As(new OneOfProcesses(machine.Harness.Identity, Process, ended));

            Legs = [.. Enumerable.Range(1, 3).Select(leg => new Leg(queue, Process, $"run-{number}", $"leg{leg}", $"/src/{number % 3}"))];
        }

        public int Process { get; }

        public IReadOnlyList<Leg> Legs { get; }
    }

    /// <summary>One leg as its command runs it: its heavy slot asked for and held, its four shards run beside each other, the slot given back.</summary>
    private sealed class Leg(MachineDispatchQueue queue, int process, string run, string name, string repository)
    {
        private readonly List<(SlotPlace Place, bool Running)> _shards = [];
        private SlotPlace? _heavy;

        public int Process => process;

        public bool HoldsHeavy { get; private set; }

        public bool Ended { get; private set; }

        public int Ran { get; private set; }

        public int Running => _shards.Count(shard => shard.Running);

        /// <summary>One look at what the leg, or one of its shards, waits for, or the end of one that runs: whether anything moved.</summary>
        public bool Step(Random random)
        {
            if (Ended)
            {
                return false;
            }

            if (_heavy is null)
            {
                _heavy = Ask(name, DispatchClassName.Heavy);
                return true;
            }

            if (!HoldsHeavy)
            {
                if (!queue.Look(_heavy).Holding)
                {
                    return false;
                }

                HoldsHeavy = true;
                _shards.AddRange(Enumerable.Range(1, 4).Select(shard => (Ask($"{name}/s{shard}of4", DispatchClassName.Process), false)));
                return true;
            }

            var moved = false;

            foreach (var at in Enumerable.Range(0, _shards.Count).OrderBy(_ => random.Next()).ToList())
            {
                var (place, running) = _shards[at];

                if (running)
                {
                    place.Ran(TimeSpan.FromMinutes(1));
                    _shards.RemoveAt(at);
                    Ran++;

                    if (_shards.Count == 0)
                    {
                        _heavy.Ran(TimeSpan.FromMinutes(5));
                        (HoldsHeavy, Ended) = (false, true);
                    }

                    return true;
                }

                if (queue.Look(place).Holding)
                {
                    _shards[at] = (place, true);
                    moved = true;
                }
            }

            return moved;
        }

        private SlotPlace Ask(string leg, DispatchClassName @class)
            => queue.Ask(run, "test", leg, "local", repository, null, 9, null, repository, @class: @class);
    }

    /// <summary>How many of something are held now, and the most that ever were at once.</summary>
    private sealed class Count
    {
        private readonly Lock _counting = new();

        public int Now { get; private set; }

        public int Most { get; private set; }

        public void Add(int more)
        {
            lock (_counting)
            {
                Now += more;
                Most = Math.Max(Most, Now);
            }
        }
    }

    /// <summary>
    /// Commands at work on <paramref name="machine"/>, each a process of its own that asks for what its legs and their
    /// shards hold as a run of legs does, by the same owners of each. Its memory is what they fill: so much for each heavy
    /// leg at work, and a little for each process slot held.
    /// </summary>
    private sealed class Busy(Machine machine, int turns, int percentALeg, int gibibytesALeg) : IMemoryGauge
    {
        private const int Shards = 3;

        private static readonly AdmissionRule Rule = AdmissionKit.Rule(maxMemoryPercent: 76, settleMost: 0);

        private int _commands;
        private int _taken;
        private int _nested;

        public Count Heavy { get; } = new();

        public Count Processes { get; } = new();

        /// <summary>How many legs of commands under no slot were taken, and ended.</summary>
        public int Taken => _taken;

        /// <summary>How many commands under a slot ended.</summary>
        public int Nested => _nested;

        public (MemoryReading? Reading, string? Unmeasured) Read()
            => (new MemoryReading(Math.Min(100, (Heavy.Now * percentALeg) + (Processes.Now * 5)), "by the test"), null);

        /// <summary>One command, with a leg here and one in a distribution: under the process slot kept in <paramref name="under"/>, or under none.</summary>
        public async Task CommandAsync(string? under, CancellationToken cancellationToken)
        {
            var number = Interlocked.Increment(ref _commands);
            var queue = machine.As(new OneOfProcesses(machine.Harness.Identity, 80_000 + number, []));
            var admission = new LegAdmission(
                queue,
                this,
                machine.Clock,
                (_, stopped) => Task.Delay(1, stopped),
                name => name == LegAdmission.ProcessSlotVariable ? under : null);
            var shares = ShardShares.Of(under is null ? turns : 1, legs: 2);
            var running = new Count();

            Assert.Equal(under is not null, admission.UnderAProcessSlot);

            await Task.WhenAll(new[] { false, true }.Select(async wsl =>
            {
                var request = AdmissionKit.Request(Rule, [], $"{number}-{wsl}", AdmissionKit.Room(gibibytesALeg), $"/src/{number % 3}")
                    with { RunId = $"run-{number}", Progress = _ => { } };

                await Task.Yield();

                using var leg = await admission.AdmitAsync(request, cancellationToken);

                if (leg.Refusal is not null)
                {
                    Assert.True(admission.UnderAProcessSlot, leg.Refusal);
                    return;
                }

                Heavy.Add(1);
                await (wsl ? InADistributionAsync(admission, request, shares, running, cancellationToken) : HereAsync(admission, request, shares, running, cancellationToken));
                Heavy.Add(-1);
                Interlocked.Add(ref _taken, under is null ? 1 : 0);
            }));

            Assert.Equal(0, running.Now);
            Assert.InRange(running.Most, 0, shares.Turns.Most);
            Interlocked.Add(ref _nested, under is null ? 0 : 1);
        }

        /// <summary>A leg's shards as this process runs them, the first of which starts a command of its own where it holds a slot.</summary>
        private Task HereAsync(LegAdmission admission, AdmissionRequest leg, ShardShares shares, Count running, CancellationToken cancellationToken)
        {
            var starts = new ShardStarts(
                shares.Turns,
                async (unit, stopped) => admission.UnderAProcessSlot ? null : await admission.AdmitAsync(OfAShard(leg, unit), stopped),
                admission.MemoryFor(Rule, _ => (_ => { }, null)),
                _ => { });

            return Task.WhenAll(Enumerable.Range(1, Shards).Select(async shard =>
            {
                await Task.Yield();

                using var start = await starts.StartAsync($"s{shard}of{Shards}", cancellationToken);

                Assert.Null(start.Refusal);
                Assert.Equal(admission.UnderAProcessSlot, start.Record is null);

                running.Add(1);
                Processes.Add(start.Record is null ? 0 : 1);

                await (shard == 1 && start.Record is { } record ? CommandAsync(record, cancellationToken) : Task.Delay(1, cancellationToken));

                Processes.Add(start.Record is null ? 0 : -1);
                running.Add(-1);
            }));
        }

        /// <summary>
        /// A leg's shards in a distribution, whose process asks this one how many may run once they are ready to, and says
        /// once none does.
        /// </summary>
        private async Task InADistributionAsync(LegAdmission admission, AdmissionRequest leg, ShardShares shares, Count running, CancellationToken cancellationToken)
        {
            var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var dispatched = new DispatchedShards((asked, stopped) => HoldAsync(admission, leg, shares, asked, stopped), agentEnded: null, cancellationToken);

            dispatched.Told(new ShardsNote("ask", Shards, new HostProcess(1)).Write(), (_, said) => answer.TrySetResult(said));

            var said = await answer.Task.WaitAsync(cancellationToken);

            dispatched.ThrowIfFailed();

            var shards = ShardsLet.Read(said).Shards!.Value;
            var slots = admission.UnderAProcessSlot ? 0 : shards;

            running.Add(shards);
            Processes.Add(slots);

            await Task.Delay(1, cancellationToken);

            Processes.Add(-slots);
            running.Add(-shards);

            dispatched.Told(new ShardsNote("ask").Write(), (_, _) => { });
            await dispatched.EndedAsync();
            dispatched.ThrowIfFailed();
        }

        /// <summary>The turns and the slots this process holds for a leg's shards in a distribution.</summary>
        private static async Task<ShardsHeld> HoldAsync(LegAdmission admission, AdmissionRequest leg, ShardShares shares, int asked, CancellationToken cancellationToken)
        {
            var most = Math.Min(asked, shares.Each);
            var memory = admission.MemoryFor(Rule, _ => (_ => { }, null));
            var held = new ShardsHeld(most);

            try
            {
                held.Turns = await shares.Turns.TakeAsync(most, null, cancellationToken);

                for (var shard = 1; shard <= held.Turns.Count && !admission.UnderAProcessSlot && (shard == 1 || memory.High() is null); shard++)
                {
                    var unit = new UnitAdmission($"shards.{shard}") { Class = DispatchClassName.Process, Waits = shard == 1 };

                    if (!held.Took(await admission.AdmitAsync(OfAShard(leg, unit), cancellationToken)))
                    {
                        break;
                    }
                }

                Assert.Null(held.Refusal);
                held.GiveBackSpareTurns();

                return held;
            }
            catch
            {
                held.Dispose();
                throw;
            }
        }

        private static AdmissionRequest OfAShard(AdmissionRequest leg, UnitAdmission unit)
            => leg with { Leg = $"{leg.Leg}/{unit.Unit}", Room = null, Class = unit.Class, Waits = unit.Waits };
    }

    /// <summary>
    /// A machine of a test's own, with its own counts of each class where it declares them, a clock the test moves, and -
    /// where it says - so much room free on its one filesystem.
    /// </summary>
    private sealed class Machine : IDisposable
    {
        private readonly TempDirectory _temp = new();
        private readonly Func<IProcessIdentity, MachineDispatchQueue> _queue;

        public Machine(int? heavy, int? processes, long? freeGibibytes = null)
        {
            IFileSystem fileSystem = freeGibibytes is { } free ? new ScriptedRoom(Harness.FileSystem, free * AdmissionKit.Gibibyte) : Harness.FileSystem;

            Record = _temp.Combine("admission.json");
            _queue = identity => new MachineDispatchQueue(fileSystem, Harness.Output, identity, Record, () => heavy, clock: Clock, machineProcesses: () => processes);
            Queue = As(Harness.Identity);
        }

        public HarnessFactory Harness { get; } = new();

        public ManualClock Clock { get; } = new(new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero));

        public string Record { get; }

        public MachineDispatchQueue Queue { get; }

        /// <summary>This machine's queue as the process <paramref name="identity"/> is reads it.</summary>
        public MachineDispatchQueue As(IProcessIdentity identity) => _queue(identity);

        public SlotPlace Ask(string leg, DispatchClassName @class, int slots = 9, string repository = "/src/mine", string run = "run-mine")
            => Queue.Ask(run, "test", leg, "local", repository, null, slots, null, repository, @class: @class);

        public void Dispose() => _temp.Dispose();
    }

    /// <summary>One of several processes of this machine, each alive until the test says it has ended.</summary>
    private sealed class OneOfProcesses(IProcessIdentity real, int processId, HashSet<int> ended) : IProcessIdentity
    {
        public int CurrentId => processId;

        public string CurrentMachine => real.CurrentMachine;

        public string CurrentSystem => real.CurrentSystem;

        public string? Current => null;

        public bool IsAlive(int id, string? stamp) => !ended.Contains(id);

        public string? StampOf(int id) => null;

        public bool SeesInside(string system, int processId, out IReadOnlyList<int> ids) => real.SeesInside(system, processId, out ids);

        public bool IsSame(int id, string stamp) => false;
    }
}
