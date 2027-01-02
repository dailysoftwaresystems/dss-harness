using System.Runtime.CompilerServices;

namespace DssHarness.Tests;

/// <summary>
/// What a watched heap counts: what is still held, and never what was dropped and only waits to be collected - which is
/// as much as the collector's budget lets gather, and nothing the code under test decides.
/// </summary>
[Collection(MemoryMeasured.Name)]
public sealed class HeapWatchTests
{
    /// <summary>How much is dropped, and then how much is held.</summary>
    private const int Much = 64 * 1024 * 1024;

    /// <summary>
    /// What was allocated and dropped is no growth, even where the collector would have let all of it gather - as it does
    /// here, told to collect nothing of its own while this much is allocated; what is held is growth, and all of it is in
    /// what a reading counts.
    /// </summary>
    [Fact]
    public void WhatWasDropped_IsNoGrowth_AndWhatIsHeld_IsAllOfIt()
    {
        using (var watch = new HeapWatch(Much / 4))
        {
            // The collector's own budget, made larger than what is dropped: a machine whose caches, or whose settings, let
            // that much gather before a collection of its own.
            Assert.True(GC.TryStartNoGCRegion(Much + (Much / 4)), "This machine could not set aside the memory the measure needs.");

            try
            {
                for (var dropped = 0; dropped < Much; dropped += 64 * 1024)
                {
                    GC.KeepAlive(new byte[64 * 1024]);
                }

                AwaitAReading(watch);
            }
            finally
            {
                try
                {
                    GC.EndNoGCRegion();
                }
                catch (InvalidOperationException)
                {
                    // Already ended, by the collection a reading is taken after.
                }
            }

            Assert.True(watch.Growth <= Much / 4, $"what was dropped grew the heap by {watch.Growth:N0} bytes: {watch.Where}");
        }

        // What is held is measured from the heap as the dropping left it: the room set aside for it, and the pressure it
        // made, let the process let go of what it kept beside the test - its caches, its pooled buffers, some 8 MB of
        // large objects on a CI machine - which a baseline taken before the dropping would count against what is held.
        // What it lets go of later still, by the clock, is why the watch is asked for most of it alone.
        var (with, withParts) = Holding();
        var (without, withoutParts) = HeapWatch.Collected();

        // All of it, by the same measure read with it and then without it: what the process lets go of between the two
        // can only add to the difference.
        Assert.True(
            with - without >= Much - (Much / 16),
            $"{Much:N0} bytes held were {with - without:N0} of the heap: with them {withParts}; without them {withoutParts}");
    }

    /// <summary>
    /// The heap is collected only where the bound could be passed: never while all that was allocated is less than it, and once
    /// it is more, so that nothing held past the bound goes unseen and a heap grown by the tests before is not walked for nothing.
    /// </summary>
    [Fact]
    public void ALookCollects_OnlyOnceMoreWasAllocatedThanTheBound()
    {
        using var watch = new HeapWatch(Much);

        Drop(Much / 4);
        AwaitAReading(watch);

        Assert.Equal(0, watch.Collections);
        Assert.InRange(watch.Growth, Much / 4, Much);

        Drop(Much);
        AwaitAReading(watch);

        Assert.True(watch.Collections > 0, "more was allocated than the bound, and no look collected");
        Assert.True(watch.Growth <= Much, $"what was dropped grew the heap by {watch.Growth:N0} bytes: {watch.Where}");

        static void Drop(int bytes)
        {
            for (var dropped = 0; dropped < bytes; dropped += 64 * 1024)
            {
                GC.KeepAlive(new byte[64 * 1024]);
            }
        }
    }

    /// <summary>
    /// Holds as much as is measured and reads the heap with it, the watch asked for its growth too. A method of its own,
    /// so that nothing of its caller's still leads to what was held.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (long Held, string Parts) Holding()
    {
        using var holding = new HeapWatch(Much / 4);
        var held = new byte[Much];

        AwaitAReading(holding);

        Assert.True(holding.Growth >= Much / 2, $"{Much:N0} bytes held grew the heap by {holding.Growth:N0}: {holding.Where}");

        var with = HeapWatch.Collected();
        GC.KeepAlive(held);

        return with;
    }

    /// <summary>Waits for a reading taken wholly after this was called: the one under way may have begun before it.</summary>
    private static void AwaitAReading(HeapWatch watch)
    {
        var seen = watch.Readings;

        TestWaits.Until(() => watch.Readings >= seen + 2, () => "The watch stopped reading the heap.");
    }
}
