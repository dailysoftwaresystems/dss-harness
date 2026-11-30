using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// The process class of a machine's dispatch queue: each shard of a leg's tests takes one of its slots while its runner
/// works, across every command this user runs on the machine, by the rules the heavy class's units are admitted by, in
/// records of its own - and holds nothing another unit could wait on for ever.
/// </summary>
public sealed class ProcessAdmissionTests
{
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

        var admitted = await AdmissionKit.Admission(machine.Queue, gauge, machine.Clock, onWait: held.Dispose)
            .AdmitAsync(
                AdmissionKit.Request(AdmissionKit.Rule(), said, room: AdmissionKit.Room(1_000_000)) with { Class = DispatchClassName.Process, Told = told.Add },
                TestContext.Current.CancellationToken);

        Assert.Equal(
            new AdmissionFact(true, AdmissionSettings.DefaultPollSeconds, Record: MachineDispatchQueue.ProcessPathFor(machine.Record)),
            admitted.Fact);
        Assert.Equal(0, gauge.Reads);
        Assert.Empty(AdmissionKit.ReadClaims(machine.Record));
        Assert.Equal(
            [
                $"waits for one of this machine's 1 process slot(s) as tenant 'local/src/mine', 1 unit(s) ahead; held by {held.Entry.Describe()}",
                "admitted after 30s",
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
            Assert.EndsWith("; this command was started by a shard of a test, whose process slot they could be waiting for, so it waits for none of them", refused.Refusal, StringComparison.Ordinal);
        }
        else
        {
            Assert.StartsWith("not admitted after 2m00s waiting for ", refused.Refusal, StringComparison.Ordinal);
        }

        Assert.Equal(["mine"], AdmissionKit.Read(machine.Record).Select(entry => entry.Leg));
    }

    /// <summary>
    /// Under a process slot a leg still waits behind its own command's legs, which ask for no process slot and so end -
    /// until another command's is ahead of it, when it is not admitted.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnderAProcessSlot_ALegWaitsBehindItsOwnCommandsLegsAlone(bool another)
    {
        using var machine = new Machine(heavy: 1, processes: 1);
        var held = machine.Ask("first", DispatchClassName.Heavy, run: "run-mine");
        SlotPlace? theirs = null;
        var waits = 0;
        var admission = AdmissionKit.Admission(
            machine.Queue,
            new ScriptedGauge(10),
            machine.Clock,
            under: MachineDispatchQueue.ProcessPathFor(machine.Record),
            onWait: () =>
            {
                // Seen waiting twice: another command's leg then takes the slot, or it is free.
                if (++waits == 2)
                {
                    theirs = another ? machine.Ask("theirs", DispatchClassName.Heavy, repository: "/src/theirs", run: "run-theirs") : null;
                    held.Dispose();
                    _ = theirs is null || machine.Queue.Look(theirs).Holding;
                }
            });

        Assert.True(machine.Queue.Look(held).Holding);

        using var second = await admission.AdmitAsync(AdmissionKit.Request(AdmissionKit.Rule(), []) with { Leg = "second" }, TestContext.Current.CancellationToken);

        Assert.Equal((!another, 2), (second.Fact.Admitted, waits));
        theirs?.Dispose();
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
    /// holds and who waits; and no capacity where no section declares admission.
    /// </summary>
    [Fact]
    public void TheQueue_ShowsTheProcessClass_WithItsOwnCapacityHoldersAndWaitingUnits()
    {
        using var declared = new Machine(heavy: 1, processes: 1);
        using var undeclared = new Machine(heavy: 1, processes: null);

        Assert.Equal(
            new int?[] { 12, Environment.ProcessorCount, null },
            new[] { AdmissionKit.Rule() with { Processes = 12 }, AdmissionKit.Rule(), null }.Select(rule => undeclared.Queue.Queue(rule)[1].Capacity));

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

    /// <summary>A machine of a test's own, with its own counts of each class where it declares them, and a clock the test moves.</summary>
    private sealed class Machine : IDisposable
    {
        private readonly TempDirectory _temp = new();
        private readonly Func<IProcessIdentity, MachineDispatchQueue> _queue;

        public Machine(int? heavy, int? processes)
        {
            Record = _temp.Combine("admission.json");
            _queue = identity => new MachineDispatchQueue(Harness.FileSystem, Harness.Output, identity, Record, () => heavy, clock: Clock, machineProcesses: () => processes);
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

        public string? Current => null;

        public bool IsAlive(int id, string? stamp) => !ended.Contains(id);

        public string? StampOf(int id) => null;

        public bool IsSame(int id, string stamp) => false;
    }
}
