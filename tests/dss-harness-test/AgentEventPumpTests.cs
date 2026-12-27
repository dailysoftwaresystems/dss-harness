using System.Collections.Concurrent;
using System.Globalization;
using DssHarness.Core.Agents;

namespace DssHarness.Tests;

/// <summary>
/// The run's event pump under back-pressure: producers that outrun a record that holds its ground wait for room - none
/// of their events dropped, none taken out of its producer's order - and once the record moves again every event is
/// recorded, numbered in the order the pump took them.
/// </summary>
public sealed class AgentEventPumpTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Four producers post several times the pump's room each while the record is held: they wait, never finishing while
    /// it is held - for a pump that dropped, as a Drop mode would, would let them through and lose what it dropped - and
    /// once it is let go, every event of every producer is recorded once, each producer's in the order it posted them,
    /// numbered one after another from 1.
    /// </summary>
    [Fact]
    public async Task TheEventPump_WaitsAndNeverDrops()
    {
        const int Producers = 4;
        var each = AgentEventPump.Capacity * 3;
        using var gate = new ManualResetEventSlim();
        var recorded = new ConcurrentQueue<AgentEvent>();
        var record = new HeldSink(gate, recorded);
        var pump = new AgentEventPump(record, TimeProvider.System, Token);
        var posted = 0;

        var producing = Enumerable.Range(0, Producers).Select(producer => Task.Run(
            async () =>
            {
                for (var count = 0; count < each; count++)
                {
                    await pump.EmitAsync(new Notice($"{producer}:{count.ToString(CultureInfo.InvariantCulture)}"));
                    Interlocked.Increment(ref posted);
                }
            },
            Token)).ToList();

        // The record holds the first event, so the producers fill the pump's room and wait: none can finish.
        var all = Task.WhenAll(producing);
        await TestWaits.UntilAsync(() => Volatile.Read(ref posted) > AgentEventPump.Capacity, Token, seen: () => $"{Volatile.Read(ref posted)} events were posted");

        Assert.False(all.IsCompleted, "every event was posted while the record was held");
        Assert.Equal(AgentEventPump.Capacity + 1, Volatile.Read(ref posted));
        Assert.True(recorded.Count <= 1, $"{recorded.Count} events were recorded while the record was held");

        gate.Set();

        await all.WaitAsync(TestBound.Hang, Token);
        await pump.DisposeAsync();

        var events = recorded.ToList();

        Assert.Equal(Producers * each, events.Count);
        Assert.Equal(Enumerable.Range(1, Producers * each).Select(seq => (long)seq), events.Select(@event => @event.Seq));

        foreach (var producer in Enumerable.Range(0, Producers))
        {
            Assert.Equal(
                Enumerable.Range(0, each).Select(count => $"{producer}:{count.ToString(CultureInfo.InvariantCulture)}"),
                events.Cast<Notice>().Select(notice => notice.Text).Where(text => text.StartsWith($"{producer}:", StringComparison.Ordinal)));
        }

        Assert.Null(pump.RecordFailure);
    }

    /// <summary>
    /// The runner's own event waits for room however the run stopped, where a producer's wait ends at the stop: the pump's
    /// room filled and the run stopped, the producer's event is refused in the stop and the runner's is recorded once there
    /// is room. Red where the runner's own is posted as a producer's is (AgentEventPump.PostOwnAsync).
    /// </summary>
    [Fact]
    public async Task TheRunnersOwnEvent_WaitsForRoom_HoweverTheRunStopped()
    {
        using var gate = new ManualResetEventSlim();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var recorded = new ConcurrentQueue<AgentEvent>();
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pump = new AgentEventPump(new HeldSink(gate, recorded, held), TimeProvider.System, stop.Token);

        // The record holds the first, so the room is whole for what follows, and the first past it waits.
        await pump.EmitAsync(new Notice("held"));
        await held.Task.WaitAsync(TestBound.Hang, Token);

        for (var count = 0; count < AgentEventPump.Capacity; count++)
        {
            await pump.EmitAsync(new Notice("filling"));
        }

        var waiting = pump.EmitAsync(new Notice("a producer's")).AsTask();

        Assert.False(waiting.IsCompleted);

        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);

        var own = pump.PostOwnAsync(new Notice("the runner's")).AsTask();

        Assert.False(own.IsCompleted);

        gate.Set();
        await own.WaitAsync(TestBound.Hang, Token);
        await pump.DisposeAsync();

        Assert.Equal(["held", .. Enumerable.Repeat("filling", AgentEventPump.Capacity), "the runner's"], recorded.Cast<Notice>().Select(notice => notice.Text));
    }

    /// <summary>
    /// A record that holds every event until <paramref name="gate"/> is set, then keeps each it is handed, telling
    /// <paramref name="held"/>, where it is given one, that it holds the first.
    /// </summary>
    private sealed class HeldSink(ManualResetEventSlim gate, ConcurrentQueue<AgentEvent> kept, TaskCompletionSource? held = null) : IAgentEventSink
    {
        public ValueTask EmitAsync(AgentEvent @event)
        {
            held?.TrySetResult();
            gate.Wait(TestBound.Hang.Span);
            kept.Enqueue(@event);
            return ValueTask.CompletedTask;
        }
    }
}
