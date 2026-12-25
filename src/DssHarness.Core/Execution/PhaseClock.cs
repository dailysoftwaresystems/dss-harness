using System.Buffers.Binary;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Execution;

/// <summary>A span of time read from a phase's stamps: its seconds, or why they cannot be told - always one of the two, never a guess and never 0 for unknown.</summary>
/// <param name="Seconds">How long, in seconds of the monotonic clock; <see langword="null"/> where it cannot be told.</param>
/// <param name="Untold">Why it cannot be told; <see langword="null"/> where it is.</param>
public readonly record struct PhaseSpan(double? Seconds, string? Untold);

/// <summary>
/// The stamp record of a phase, read back: when each line of the phase's log was written, by the monotonic clock of the
/// machine that wrote it. The phase's runner writes one stamp for each write it makes to the log (<see cref="PhaseRunner"/>),
/// so how long a test that printed its start has run is known with no reading of the runner's output as it runs.
/// </summary>
/// <remarks>
/// <para>
/// A stamp is <see cref="Size"/> bytes, little-endian: where in the log the write ended, then what the machine's monotonic
/// clock said once it was made, in ticks of 100 nanoseconds (<see cref="Now"/>) - one unit whatever a machine's own clock
/// counts in, so a record is read alike on a machine other than its writer's. A line's stamp is the first whose write ended past
/// the line's first byte - the write that carried it, however many lines that write held. Kept by where a write ended, not
/// where it began, so a line past the last stamp - its own not yet written, or a record that could take no more - is told
/// from one the last stamp carried, and never given another line's time.
/// </para>
/// <para>
/// A stamp means something on the machine that took it, until that machine starts again: it is measured to now only
/// where the caller says the phase's writer still stands here (<see cref="Since"/>), and otherwise only to another stamp of
/// the same record (<see cref="Between"/>). It orders nothing.
/// </para>
/// <para>
/// Reads no more of the record than the stamps it looks at. Lines asked in the order they stand in the log are found each
/// from the one before it, so asking of every line costs no more than the record's length. Used by one thread at a time.
/// </para>
/// </remarks>
internal sealed class PhaseClock : IDisposable
{
    /// <summary>How many bytes one stamp takes.</summary>
    public const int Size = 16;

    /// <summary>Why a phase with no stamp record tells no time.</summary>
    public const string NoRecord = "the phase has no stamp record: an earlier release ran it, or its record could not be made";

    /// <summary>Why a line past the record's last stamp tells no time.</summary>
    public const string EndsBefore = "the phase's stamp record ends before this line";

    private readonly Stream? _record;
    private readonly TimeProvider _clock;

    // The stamp last found, and the place in the log it was found for: where a place further on is looked for from.
    private long _found;
    private long _foundFor;

    private PhaseClock(Stream? record, TimeProvider clock)
    {
        _record = record;
        _clock = clock;
    }

    /// <summary>Opens the stamp record <paramref name="record"/>; one that is not there answers that no time is told, and why.</summary>
    /// <param name="fileSystem">Opens it.</param>
    /// <param name="record">The record (<see cref="PhaseLogs.ClockOf"/>).</param>
    /// <param name="clock">This machine's clock, as the runner that wrote the stamps reads it.</param>
    /// <exception cref="IOException">It is there and could not be opened.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static PhaseClock Open(IFileSystem fileSystem, string record, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(record);
        ArgumentNullException.ThrowIfNull(clock);

        try
        {
            return new PhaseClock(fileSystem.OpenRead(record), clock);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new PhaseClock(null, clock);
        }
    }

    /// <summary>What <paramref name="clock"/>'s monotonic timestamp is now, from the timestamp 0: in one unit, whatever its own (<see cref="TimeProvider.TimestampFrequency"/>).</summary>
    /// <param name="clock">The machine's clock.</param>
    public static TimeSpan Now(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);

        return clock.GetElapsedTime(0, clock.GetTimestamp());
    }

    /// <summary>Writes the stamp of a write that ended at <paramref name="end"/> of the log to <paramref name="record"/>, in the file at once.</summary>
    /// <param name="record">The stamp record, open to write.</param>
    /// <param name="end">Where in the log the write ended.</param>
    /// <param name="made">What the machine's monotonic clock said once it was made (<see cref="Now"/>).</param>
    public static void Write(Stream record, long end, TimeSpan made)
    {
        ArgumentNullException.ThrowIfNull(record);

        Span<byte> stamp = stackalloc byte[Size];

        BinaryPrimitives.WriteInt64LittleEndian(stamp, end);
        BinaryPrimitives.WriteInt64LittleEndian(stamp[sizeof(long)..], made.Ticks);

        // One write, so a reader meets a stamp whole or, where its writer was killed in it, one it sets aside.
        record.Write(stamp);
        record.Flush();
    }

    /// <summary>When the log's byte <paramref name="at"/> was written, as the writer's machine counts; <see langword="null"/> where no stamp covers it.</summary>
    /// <param name="at">A place in the log: a line's first byte.</param>
    public TimeSpan? StampOf(long at)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(at);

        if (_record is null)
        {
            return null;
        }

        // Whole stamps alone: a writer killed in one leaves part of it at the end. Asked each time, for a live phase's grows.
        var count = _record.Length / Size;
        var low = at >= _foundFor ? _found : 0;
        var high = low;

        // By steps that double from the one last found, then by halves between the last two: near is found near.
        for (var step = 1L; high < count && EndOf(high) <= at; step *= 2)
        {
            low = high + 1;
            high = low + Math.Min(step, count - low);
        }

        high = Math.Min(high, count);

        while (low < high)
        {
            var middle = low + ((high - low) / 2);

            if (EndOf(middle) <= at)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        (_found, _foundFor) = (low, at);

        return low < count ? Read(low).Made : null;
    }

    /// <summary>
    /// How long ago the log's byte <paramref name="at"/> was written, by this machine's monotonic clock: told only where the
    /// phase's writer still stands on this machine, for its stamps are of this machine since it last started only then.
    /// </summary>
    /// <param name="at">A place in the log: a line's first byte.</param>
    /// <param name="notHere">Why the writer does not stand here, as the caller found it; <see langword="null"/> where it does.</param>
    public PhaseSpan Since(long at, string? notHere)
        => notHere is not null ? new PhaseSpan(null, notHere)
            : StampOf(at) is { } stamp ? new PhaseSpan((Now(_clock) - stamp).TotalSeconds, null)
            : Untold();

    /// <summary>How long passed between the writing of the log's bytes <paramref name="from"/> and <paramref name="to"/>, wherever and whenever they were written.</summary>
    /// <param name="from">The earlier place in the log.</param>
    /// <param name="to">The later.</param>
    public PhaseSpan Between(long from, long to)
        => StampOf(from) is { } began && StampOf(to) is { } ended ? new PhaseSpan((ended - began).TotalSeconds, null) : Untold();

    /// <inheritdoc/>
    public void Dispose() => _record?.Dispose();

    private PhaseSpan Untold() => new(null, _record is null ? NoRecord : EndsBefore);

    private long EndOf(long index) => Read(index).End;

    private (long End, TimeSpan Made) Read(long index)
    {
        Span<byte> stamp = stackalloc byte[Size];

        _record!.Position = index * Size;
        _record.ReadExactly(stamp);

        return (BinaryPrimitives.ReadInt64LittleEndian(stamp), TimeSpan.FromTicks(BinaryPrimitives.ReadInt64LittleEndian(stamp[sizeof(long)..])));
    }
}
