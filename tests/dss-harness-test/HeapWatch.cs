namespace DssHarness.Tests;

/// <summary>
/// Watches how far this process's managed heap grows while something runs, and says the most it grew by.
/// </summary>
/// <remarks>
/// <para>
/// The heap is looked at every few tens of milliseconds on a thread of its own, above the priority of the work it watches,
/// from a baseline taken once everything collectable was collected - and what it is said to hold past the bound is only
/// what a collection found still held. So a reader that drops what it reads shows no growth past the bound, however much garbage
/// the collector lets gather before it collects on its own - which is the collector's budget, as large as the machine's
/// caches and its settings make it, and nothing the code under test decides.
/// </para>
/// <para>
/// A look collects only where the bound could be passed: what the last collection found held, and every byte allocated
/// since, together past it. Short of that no more than the bound can be held, whatever of it is garbage, so nothing a
/// collection would find is missed. A collection walks all the process holds, what every test before left included, and
/// one at every look made a row's time that of the rows run before it.
/// </para>
/// <para>
/// What a reading counts is what that collection found live, part by part, as it reports it - never
/// <see cref="GC.GetTotalMemory(bool)"/>, an estimate the runtime makes apart from the collection: on macOS it strayed
/// some 7 MB either way of what the collection itself found live, failing bounds the live heap kept.
/// </para>
/// <para>
/// The heap is the process's, so what the rest of a test run allocates at the same time is counted too: a test watched by
/// this runs in <see cref="MemoryMeasured"/>, which runs alone.
/// </para>
/// </remarks>
internal sealed class HeapWatch : IDisposable
{
    /// <summary>How often the heap is looked at.</summary>
    private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(25);

    /// <summary>The parts of the heap a collection reports on, in the order it reports them.</summary>
    private static readonly string[] PartNames = ["generation 0", "generation 1", "generation 2", "large objects", "pinned objects"];

    private readonly ManualResetEventSlim _stop = new();
    private readonly TestThread _reader;
    private readonly long _bound;
    private readonly long _baseline;
    private readonly string _baselineParts;
    private long _peak;
    private string _peakParts;
    private long _readings;
    private long _collections;

    /// <summary>What the last collection found held, and what the process had allocated as it began: the reading thread's alone.</summary>
    private (long Held, long Allocated) _last;

    /// <summary>Watches the heap from what it holds now.</summary>
    /// <param name="bound">How far the heap may grow, in bytes: what <see cref="Growth"/> is held to.</param>
    public HeapWatch(long bound)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bound);

        var allocated = GC.GetTotalAllocatedBytes(precise: true);
        _bound = bound;
        (_baseline, _baselineParts) = Collected();
        _last = (_baseline, allocated);
        _peak = _baseline;
        _peakParts = _baselineParts;

        _reader = TestThread.Start(Read, name: "heap watch", background: true, priority: ThreadPriority.AboveNormal);
    }

    /// <summary>
    /// The most the heap can have grown by over its baseline, in bytes, so far: past the bound, what a collection found held;
    /// short of it, no less than was held, for what was allocated since the last collection counts whole.
    /// </summary>
    public long Growth => Interlocked.Read(ref _peak) - _baseline;

    /// <summary>How many times the heap has been looked at so far.</summary>
    public long Readings => Interlocked.Read(ref _readings);

    /// <summary>How many looks collected so far: those at which the bound could have been passed.</summary>
    public long Collections => Interlocked.Read(ref _collections);

    /// <summary>
    /// Where the heap held what it held at its most, part by part, against where it held its baseline: for a bound's
    /// failure to say what grew.
    /// </summary>
    public string Where => $"at its most {Volatile.Read(ref _peakParts)}; at its baseline {_baselineParts}";

    /// <summary>
    /// What this process's managed heap holds once everything collectable is collected - its finalizers run, and what they
    /// let go collected too - in bytes, and part by part: the measure a watch reads.
    /// </summary>
    public static (long Held, string Parts) Collected()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        return LastCollection();
    }

    /// <summary>
    /// What the last full collection found live: every part's live objects summed, and each part's - each generation's,
    /// and the large and the pinned objects' - with how many objects it found pinned, and left to finalize.
    /// </summary>
    private static (long Held, string Parts) LastCollection()
    {
        var collection = GC.GetGCMemoryInfo(GCKind.FullBlocking);
        var generations = collection.GenerationInfo;
        var held = 0L;
        var parts = new List<string>();

        for (var at = 0; at < generations.Length; at++)
        {
            var live = generations[at].SizeAfterBytes - generations[at].FragmentationAfterBytes;
            held += live;
            parts.Add($"{(at < PartNames.Length ? PartNames[at] : $"part {at}")} {live:N0}");
        }

        parts.Add($"{collection.PinnedObjectsCount:N0} object(s) pinned");
        parts.Add($"{collection.FinalizationPendingCount:N0} awaiting finalization");

        return (held, string.Join(", ", parts));
    }

    public void Dispose()
    {
        _stop.Set();

        try
        {
            _reader.Join();
        }
        finally
        {
            _stop.Dispose();
        }
    }

    private void Read()
    {
        do
        {
            // Taken before the collection, so what is allocated while it runs counts at the next look.
            var allocated = GC.GetTotalAllocatedBytes(precise: true);
            var now = _last.Held + (allocated - _last.Allocated);
            var parts = $"no more than {now:N0}, {_last.Held:N0} of it found held by the last collection";

            if (now - _baseline > _bound)
            {
                // Collected first: what remains is held by something, and garbage is not.
                GC.Collect();
                (now, parts) = LastCollection();
                _last = (now, allocated);
                Interlocked.Increment(ref _collections);
            }

            if (now > Interlocked.Read(ref _peak))
            {
                Interlocked.Exchange(ref _peak, now);
                Volatile.Write(ref _peakParts, parts);
            }

            Interlocked.Increment(ref _readings);
        }
        while (!_stop.Wait(Every));
    }
}

/// <summary>The tests that measure this process's memory, run alone so that nothing else's allocations are counted as theirs.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MemoryMeasured
{
    /// <summary>The collection's name.</summary>
    public const string Name = "memory measured";
}
