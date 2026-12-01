using System.Globalization;
using System.Threading.Channels;
using DssHarness.Core.Execution;
using DssHarness.Core.Platform;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// When each of a leg's shards may start: once the memory is below its machine's limit, where another of the leg's is past
/// it, then on a turn of its run's, then on a process slot - with nothing held by what waits for the memory, and one of the
/// leg's shards never held back by it.
/// </summary>
public sealed class ShardStartsTests
{
    /// <summary>
    /// The first of a leg's shards starts whatever the memory. The next waits for it, saying so once, and takes neither a
    /// turn nor a slot meanwhile; read again each poll of the machine's, the memory below the limit lets it start.
    /// </summary>
    [Fact]
    public async Task AShardBesideAnother_WaitsForTheMemory_HoldingNeitherATurnNorASlot()
    {
        var token = TestContext.Current.CancellationToken;
        using var kit = new Kit(turns: 2) { Percent = 76 };
        using var first = await kit.Starts.StartAsync("s1of2", token);
        var second = kit.Starts.StartAsync("s2of2", token);

        Assert.Equal((null, false), (first.Refusal, second.IsCompleted));
        Assert.Equal(["s1of2"], kit.Holding);

        using (var free = await kit.Turns!.TakeAsync(2, null, token))
        {
            Assert.Equal(1, free.Count);
        }

        Assert.Equal(TimeSpan.FromSeconds(30), await kit.PassAsync(second, token));
        Assert.Equal(TimeSpan.FromSeconds(30), (await kit.NextAsync(second, token)).Length);
        Assert.Equal(["s1of2"], kit.Asked);

        kit.Percent = 75.9;
        kit.End();

        using var started = await second.WaitAsync(token);

        Assert.Null(started.Refusal);
        Assert.Equal(["s1of2", "s2of2"], kit.Holding);
        Assert.Equal(["s2of2: waits for the memory 76.0% in use (76 of 100) to fall below 76%, or for its leg's others to end"], kit.Said);
        Assert.Equal([("s2of2", AdmissionStage.Memory), ("s2of2", AdmissionStage.Ended)], kit.Told);
    }

    /// <summary>
    /// While the memory stays high a leg gets on one shard at a time: as the one that runs ends, one that waits starts at
    /// once, whatever the memory, and the others wait on - each having said so once, however often another went first.
    /// </summary>
    [Fact]
    public async Task WhileTheMemoryIsHigh_OneShardRunsAtATime_AndEachOtherSaysOnceThatItWaits()
    {
        var token = TestContext.Current.CancellationToken;
        using var kit = new Kit(turns: 4) { Percent = 99 };
        var running = await kit.Starts.StartAsync("s1of4", token);
        var waiting = new[] { "s2of4", "s3of4", "s4of4" }.Select(shard => kit.Starts.StartAsync(shard, token)).ToList();

        for (var started = 1; waiting.Count > 0; started++)
        {
            Assert.Equal((started, 1), (kit.Asked.Count, kit.Holding.Count));
            Assert.DoesNotContain(waiting, shard => shard.IsCompleted);

            running.Dispose();

            var next = await Task.WhenAny(waiting).WaitAsync(token);

            waiting.Remove(next);
            running = await next;
            Assert.Null(running.Refusal);
        }

        running.Dispose();

        Assert.Empty(kit.Holding);
        Assert.Equal(TimeSpan.Zero, kit.Clock.Moved);
        Assert.Equal(
            ["s2of4", "s3of4", "s4of4"],
            kit.Said.Select(line => line.Split(": waits for the memory 99.0% in use (99 of 100) to fall below 76%")[0]));
    }

    /// <summary>
    /// Where the memory rose as a shard waited for its turn and its slot, it gives both back, unused, and waits for the
    /// memory again - read again only after a poll, for it was read just now - and then asks for both anew.
    /// </summary>
    [Fact]
    public async Task WhereTheMemoryRoseAsItWaited_AShardGivesBothBack_AndWaitsForItAgain()
    {
        var token = TestContext.Current.CancellationToken;
        using var kit = new Kit(turns: 2) { Percent = 10 };
        using var first = await kit.Starts.StartAsync("s1of2", token);

        kit.OnAdmitted = () => kit.Percent = 99;

        var second = kit.Starts.StartAsync("s2of2", token);
        var pause = await kit.NextAsync(second, token);

        // Read as it asked, and as it was to start.
        Assert.Equal((2, TimeSpan.FromSeconds(30)), (kit.Reads, pause.Length));
        Assert.Equal(["s1of2"], kit.Holding);
        Assert.Equal(["s1of2", "s2of2"], kit.Asked);

        using (var free = await kit.Turns!.TakeAsync(2, null, token))
        {
            Assert.Equal(1, free.Count);
        }

        (kit.OnAdmitted, kit.Percent) = (null, 10);
        kit.End();

        using var started = await second.WaitAsync(token);

        Assert.Null(started.Refusal);
        Assert.Equal(["s1of2", "s2of2"], kit.Holding);
        Assert.Equal(["s1of2", "s2of2", "s2of2"], kit.Asked);

        // Once more as it asked again, and once as it started.
        Assert.Equal(4, kit.Reads);
    }

    /// <summary>
    /// Nor does the memory rising keep the one shard that is past it from starting, where the others of its leg ended as it
    /// waited for its slot: it runs beside none, so nothing is read for it.
    /// </summary>
    [Fact]
    public async Task AShardBesideNoneThatRuns_StartsWhateverTheMemory()
    {
        var token = TestContext.Current.CancellationToken;
        using var kit = new Kit(turns: 2) { Percent = 10 };
        var first = await kit.Starts.StartAsync("s1of2", token);

        kit.OnAdmitted = () =>
        {
            kit.Percent = 99;
            first.Dispose();
        };

        using var second = await kit.Starts.StartAsync("s2of2", token);

        Assert.Equal((null, 1), (second.Refusal, kit.Reads));
        Assert.Equal(["s2of2"], kit.Holding);
    }

    /// <summary>
    /// One turn lets no shard run beside another, so none waits for the memory, nor is it read; and where no machine's
    /// memory holds a shard back, each starts as it asks.
    /// </summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(null, false)]
    public async Task WhereNothingCanRunBesideAnother_OrNoMemoryHoldsItBack_NoneIsRead(int? turns, bool weighs)
    {
        var token = TestContext.Current.CancellationToken;
        using var kit = new Kit(turns, weighs) { Percent = 99 };
        var first = await kit.Starts.StartAsync("s1of2", token);
        var second = kit.Starts.StartAsync("s2of2", token);

        Assert.Equal(turns is null, second.IsCompleted);

        first.Dispose();
        using var started = await second.WaitAsync(token);

        Assert.Equal((null, 0), (started.Refusal, kit.Reads));

        // What waits beside its leg's own shard, which runs, says nothing.
        Assert.Empty(kit.Said);
    }

    /// <summary>
    /// A leg none of whose shards runs, or is about to, says that it waits for its turn: the run's other legs run as many
    /// shards as it lets run, and nothing else would be said of the leg until one ends.
    /// </summary>
    [Fact]
    public async Task ALegThatWaitsForItsFirstTurn_SaysSo()
    {
        var token = TestContext.Current.CancellationToken;
        using var kit = new Kit(turns: 2) { Percent = 10 };
        var theirs = await kit.Turns!.TakeAsync(2, null, token);
        var shard = kit.Starts.StartAsync("s1of2", token);
        var next = kit.Starts.StartAsync("s2of2", token);

        Assert.Equal(["waits for its turn: the run's other legs run all 2 shard(s) it lets run at once"], kit.Said);
        Assert.Empty(kit.Asked);

        theirs.Dispose();

        using var one = await shard.WaitAsync(token);
        using var two = await next.WaitAsync(token);

        Assert.Equal((null, null), (one.Refusal, two.Refusal));
    }

    /// <summary>
    /// A shard its machine does not take holds nothing, and counts for nothing: the next one is the leg's first again, and
    /// starts whatever the memory.
    /// </summary>
    [Fact]
    public async Task AShardTheMachineDoesNotTake_GivesItsTurnBack_AndHoldsBackNoOther()
    {
        var token = TestContext.Current.CancellationToken;
        using var kit = new Kit(turns: 2, processes: 1) { Percent = 99 };
        var theirs = kit.Queue.Ask("run-theirs", "test", "theirs/s1of1", "local", "/src/theirs", null, 9, null, "/src/theirs", @class: DispatchClassName.Process);

        Assert.True(kit.Queue.Look(theirs).Holding);
        kit.Waits = false;

        using (var refused = await kit.Starts.StartAsync("s1of2", token))
        {
            Assert.StartsWith("not admitted without a wait for one of this machine's 1 process slot(s), held by ", refused.Refusal, StringComparison.Ordinal);
            Assert.Null(refused.Record);
        }

        using (var free = await kit.Turns!.TakeAsync(2, null, token))
        {
            Assert.Equal(2, free.Count);
        }

        theirs.Dispose();

        using var second = await kit.Starts.StartAsync("s2of2", token);

        Assert.Equal((null, MachineDispatchQueue.ProcessPathFor(kit.Record), 0), (second.Refusal, second.Record, kit.Reads));
    }

    /// <summary>
    /// A wait that is stopped - for the memory, or for a turn - leaves nothing held and nothing counted: once the leg's
    /// other shard ends, the next is its first, and starts whatever the memory.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWaitThatIsStopped_LeavesNothingHeldOrCounted(bool forTheMemory)
    {
        var token = TestContext.Current.CancellationToken;
        using var kit = new Kit(turns: 2) { Percent = forTheMemory ? 99 : 10 };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var first = await kit.Starts.StartAsync("s1of3", token);
        var theirs = await kit.Turns!.TakeAsync(1, null, token);
        var stopped = kit.Starts.StartAsync("s2of3", stop.Token);

        Assert.False(stopped.IsCompleted);
        Assert.Equal(["s1of3"], kit.Asked);

        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped);

        first.Dispose();
        theirs.Dispose();
        kit.Percent = 99;

        using (var free = await kit.Turns!.TakeAsync(2, null, token))
        {
            Assert.Equal(2, free.Count);
        }

        using var third = await kit.Starts.StartAsync("s3of3", token);

        Assert.Null(third.Refusal);
        Assert.Equal(["s3of3"], kit.Holding);

        (string, AdmissionStage)[] told = forTheMemory ? [("s2of3", AdmissionStage.Memory), ("s2of3", AdmissionStage.Ended)] : [];

        Assert.Equal(told, kit.Told);
    }

    /// <summary>
    /// A reading that cannot be taken changes nothing: memory never read holds no shard back, and one read high and not
    /// again still does, saying what it last read, until it is read below the limit.
    /// </summary>
    [Fact]
    public async Task AMemoryThatCannotBeRead_IsAsItWasLastRead_AndHoldsNothingBackWhereItNeverWas()
    {
        var token = TestContext.Current.CancellationToken;
        using var kit = new Kit(turns: 3) { Percent = null };
        using var first = await kit.Starts.StartAsync("s1of3", token);
        using var second = await kit.Starts.StartAsync("s2of3", token);

        Assert.Equal((null, null), (first.Refusal, second.Refusal));

        kit.Percent = 80;

        var third = kit.Starts.StartAsync("s3of3", token);

        kit.Percent = null;
        await kit.PassAsync(third, token);
        await kit.NextAsync(third, token);

        Assert.False(third.IsCompleted);

        kit.Percent = 10;
        kit.End();

        using var started = await third.WaitAsync(token);

        Assert.Null(started.Refusal);
    }

    /// <summary>
    /// A wait for the memory is said again, as it reads then and with how long it has lasted, once as long has passed as a
    /// wait may go without a word - and never waits past that moment, though the machine's poll is longer.
    /// </summary>
    [Fact]
    public async Task ALongWaitForTheMemory_SaysAgainWhereItStands()
    {
        var token = TestContext.Current.CancellationToken;
        using var kit = new Kit(turns: 2, pollSeconds: 200) { Percent = 99 };
        using var first = await kit.Starts.StartAsync("s1of2", token);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var second = kit.Starts.StartAsync("s2of2", stop.Token);

        Assert.Equal(TimeSpan.FromSeconds(200), await kit.PassAsync(second, token));

        var (left, _) = await kit.NextAsync(second, token);

        Assert.Equal(LegAdmission.SaidAgainEvery - TimeSpan.FromSeconds(200), left);

        kit.Percent = 88;
        kit.Clock.Advance(left);
        kit.End();

        Assert.Equal(TimeSpan.FromSeconds(200), (await kit.NextAsync(second, token)).Length);
        Assert.Equal(
            [
                "s2of2: waits for the memory 99.0% in use (99 of 100) to fall below 76%, or for its leg's others to end",
                "s2of2: still waits for the memory 88.0% in use (88 of 100) to fall below 76%, or for its leg's others to end, after 5m00s",
            ],
            kit.Said);

        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
    }

    /// <summary>
    /// One leg's shards on a machine of a test's own: its process class, its memory as the test says it stands, the turns
    /// of a run, and each pause of a wait for the memory, which ends as the test says.
    /// </summary>
    private sealed class Kit : IMemoryGauge, IDisposable
    {
        private readonly TempDirectory _temp = new();
        private readonly HarnessFactory _harness = new();
        private readonly Channel<(TimeSpan Length, TaskCompletionSource Ends)> _pauses = Channel.CreateUnbounded<(TimeSpan, TaskCompletionSource)>();
        private TaskCompletionSource? _pause;

        public Kit(int? turns, bool weighs = true, int processes = 9, int pollSeconds = 30)
        {
            var rule = AdmissionKit.Rule(maxMemoryPercent: 76, pollSeconds: pollSeconds);

            Record = _temp.Combine("admission.json");
            Queue = new MachineDispatchQueue(_harness.FileSystem, _harness.Output, _harness.Identity, Record, () => 1, clock: Clock, machineProcesses: () => processes);
            Turns = turns is { } most ? new ShardTurns(most) : null;

            var admission = AdmissionKit.Admission(Queue, new ScriptedGauge(99), Clock);
            var memory = new UnitMemory(this, Clock, PauseAsync, rule, unit => (line => Said.Add($"{unit}: {line}"), told => Told.Add((unit, told.Stage))));

            Starts = new ShardStarts(
                Turns,
                async (unit, token) =>
                {
                    // Two shards let past the memory at once ask at once.
                    lock (Asked)
                    {
                        Asked.Add(unit.Unit);
                    }

                    var admitted = await admission.AdmitAsync(
                        AdmissionKit.Request(rule, []) with { Leg = unit.Unit, Class = unit.Class, Waits = Waits },
                        token);

                    OnAdmitted?.Invoke();
                    return admitted;
                },
                weighs ? memory : null,
                Said.Add);
        }

        public ShardStarts Starts { get; }

        public ShardTurns? Turns { get; }

        public MachineDispatchQueue Queue { get; }

        public string Record { get; }

        public ManualClock Clock { get; } = new();

        /// <summary>The memory in use; null where it cannot be read.</summary>
        public double? Percent { get; set; }

        /// <summary>How many times the memory was read.</summary>
        public int Reads { get; private set; }

        /// <summary>Whether a shard waits for a process slot.</summary>
        public bool Waits { get; set; } = true;

        /// <summary>Runs as a shard has been given its slot, before it starts.</summary>
        public Action? OnAdmitted { get; set; }

        /// <summary>Each shard a process slot was asked for, in order, as often as it was.</summary>
        public List<string> Asked { get; } = [];

        public List<string> Said { get; } = [];

        public List<(string Unit, AdmissionStage Stage)> Told { get; } = [];

        /// <summary>The shards that hold a process slot now.</summary>
        public IReadOnlyList<string> Holding => [.. AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(Record)).Select(entry => entry.Leg)];

        public (MemoryReading? Reading, string? Unmeasured) Read()
        {
            Reads++;

            return Percent is { } percent
                ? (new MemoryReading(percent, string.Create(CultureInfo.InvariantCulture, $"{percent} of 100")), null)
                : (null, "the test gave no reading");
        }

        /// <summary>Waits for the next pause of the wait for the memory of <paramref name="shard"/>, which must not end instead, and answers its length.</summary>
        public async Task<(TimeSpan Length, TaskCompletionSource Ends)> NextAsync(Task<ShardStart> shard, CancellationToken token)
        {
            var began = _pauses.Reader.ReadAsync(token).AsTask();

            Assert.True(await Task.WhenAny(began, shard) == began, "The shard did not wait for the memory.");

            var pause = await began;

            _pause = pause.Ends;
            return pause;
        }

        /// <summary>Ends the pause that began last, of those waited for.</summary>
        public void End() => _pause!.SetResult();

        /// <summary>Waits for the next pause of <paramref name="shard"/> to begin, and has it pass whole: answers its length.</summary>
        public async Task<TimeSpan> PassAsync(Task<ShardStart> shard, CancellationToken token)
        {
            var (length, _) = await NextAsync(shard, token);

            Clock.Advance(length);
            End();
            return length;
        }

        public void Dispose() => _temp.Dispose();

        private Task PauseAsync(TimeSpan length, CancellationToken token)
        {
            var ends = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            token.Register(() => ends.TrySetCanceled(token));
            _pauses.Writer.TryWrite((length, ends));
            return ends.Task;
        }
    }
}
