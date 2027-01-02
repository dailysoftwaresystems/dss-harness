using System.Globalization;
using System.Text.Json;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>A machine's memory in use, as a test says it stands: one reading per look, the last one kept.</summary>
/// <param name="percents">Each reading in turn; <see langword="null"/> for one that cannot be read.</param>
internal sealed class ScriptedGauge(params double?[] percents) : IMemoryGauge
{
    private readonly Queue<double?> _readings = new(percents);
    private readonly Lock _reading = new();
    private double? _last;

    /// <summary>All the machine could give, in bytes, where the test says: what a leg's own memory is a share of.</summary>
    public long? Whole { get; init; }

    /// <summary>Done as the memory is read, before the reading is answered.</summary>
    public Action? OnRead { get; init; }

    /// <summary>How many times the memory was read.</summary>
    public int Reads { get; private set; }

    /// <summary>The next reading; read by legs at once, one at a time.</summary>
    public (MemoryReading? Reading, string? Unmeasured) Read()
    {
        lock (_reading)
        {
            Reads++;
            OnRead?.Invoke();

            if (_readings.Count > 0)
            {
                _last = _readings.Dequeue();
            }

            return _last is { } percent
                ? (new MemoryReading(percent, string.Create(CultureInfo.InvariantCulture, $"{percent} of 100 by the test")) { Whole = Whole }, null)
                : (null, "the test gave no reading");
        }
    }
}

/// <summary>
/// A machine whose memory is 10% in use, which notes at every reading - each a unit's, once the queue has let it start -
/// what the dispatch queue beside the slots at <paramref name="record"/> keeps of each unit: its name and its priority,
/// read under the slots' own machine-wide step, as every reader of the queue's record is.
/// </summary>
/// <param name="record">The slots' record.</param>
internal sealed class QueueNotingGauge(string record) : IMemoryGauge
{
    private readonly List<(string Unit, int Priority)> _noted = [];

    /// <summary>Each unit the queue kept at a reading, with its priority, in the order read.</summary>
    public IReadOnlyList<(string Unit, int Priority)> Noted
    {
        get
        {
            lock (_noted)
            {
                return [.. _noted];
            }
        }
    }

    public (MemoryReading? Reading, string? Unmeasured) Read()
    {
        var kept = MachineWideFile.Update(
            TestFiles.Here,
            Path.GetFullPath(record),
            MachineWideFile.Window,
            () => JsonSerializer.Deserialize<DispatchRecord>(File.ReadAllText(MachineDispatchQueue.QueuePathFor(record)), JsonStateFile.Options)!);

        lock (_noted)
        {
            _noted.AddRange(kept.Units.Select(unit => (unit.Holder.Leg, unit.Priority)));
        }

        return (new MemoryReading(10, "10 of 100 by the test"), null);
    }
}

/// <summary>WSL's page cache, whose every drop comes to what a test says, recording each repository a drop was asked for.</summary>
/// <param name="drop">What each drop comes to; nothing to drop where none is given.</param>
internal sealed class ScriptedPageCache(PageCacheDrop? drop = null) : IWslPageCache
{
    private readonly List<HarnessContext> _asked = [];

    /// <summary>Each repository a drop was asked for, in order.</summary>
    public IReadOnlyList<HarnessContext> Asked
    {
        get
        {
            lock (_asked)
            {
                return [.. _asked];
            }
        }
    }

    /// <summary>Runs as each drop is asked for, before it comes to anything: a stop asked for while the cache drops, say.</summary>
    public Action<CancellationToken>? WhileDropping { get; init; }

    public Task<PageCacheDrop?> DropAsync(HarnessContext context, CancellationToken cancellationToken)
    {
        lock (_asked)
        {
            _asked.Add(context);
        }

        WhileDropping?.Invoke(cancellationToken);
        return Task.FromResult(drop);
    }
}

/// <summary>
/// The real file system, save that every path's room is on one filesystem, holding what the test says it does now, and
/// every path whose room is asked about is remembered.
/// </summary>
/// <param name="inner">The real file system.</param>
/// <param name="freeBytes">What is free there at first.</param>
/// <param name="filesystem">The filesystem every path is on.</param>
internal sealed class ScriptedRoom(Core.FileSystem.IFileSystem inner, long freeBytes, string filesystem = "/data") : PassThroughFileSystem(inner)
{
    private readonly Lock _asking = new();

    /// <summary>What is free there now.</summary>
    public long FreeBytes { get; set; } = freeBytes;

    /// <summary>What is free beside it, asked at each reading: what something that stands there would leave; nothing where null.</summary>
    public Func<long>? FreedBesides { get; set; }

    /// <summary>Why the room cannot be read, where the test says it cannot.</summary>
    public string? Unreadable { get; set; }

    /// <summary>How many readings succeed before every later one fails as <see cref="Unreadable"/> says; all, where null.</summary>
    public int? ReadsBeforeUnreadable { get; set; }

    /// <summary>Every path whose room was asked about, in order.</summary>
    public List<string> Asked { get; } = [];

    public override DiskSpace SpaceAt(string path)
    {
        lock (_asking)
        {
            Asked.Add(path);

            var unreadable = Unreadable is not null && (ReadsBeforeUnreadable is not { } reads || Asked.Count > reads);

            return unreadable
                ? throw new IOException(Unreadable)
                : new DiskSpace(FreeBytes + (FreedBesides?.Invoke() ?? 0), 100 * AdmissionKit.Gibibyte, filesystem);
        }
    }
}

/// <summary>Builds what a test of heavy-leg admission needs: slots kept in a file of its own, a clock it moves, and waits that pass at once.</summary>
internal static class AdmissionKit
{
    /// <summary>
    /// An admission over the slots kept at <paramref name="record"/>, on <paramref name="fileSystem"/> or the real one;
    /// see <see cref="Admission(MachineDispatchQueue, IMemoryGauge, ManualClock, Action?, string?, string?)"/>.
    /// </summary>
    public static LegAdmission Admission(
        HarnessFactory harness,
        string record,
        IMemoryGauge gauge,
        ManualClock clock,
        Action? onWait = null,
        IFileSystem? fileSystem = null,
        string? under = null,
        string? within = null)
        => Admission(Slots(harness, record, fileSystem), gauge, clock, onWait, under, within);

    /// <summary>
    /// An admission over <paramref name="slots"/>, whose every wait moves <paramref name="clock"/> by what it waits and
    /// then does <paramref name="onWait"/>. A wait that runs past any a machine allows, or turns without end, fails the test rather than hang it.
    /// Its process runs under the process slot kept in the record <paramref name="under"/> names, and within the heavy leg
    /// <paramref name="within"/> tells of (<see cref="HeavyLegTold"/>), or under and within none.
    /// </summary>
    public static LegAdmission Admission(
        MachineDispatchQueue slots,
        IMemoryGauge gauge,
        ManualClock clock,
        Action? onWait = null,
        string? under = null,
        string? within = null)
    {
        var turns = 0;

        return new(
            slots,
            gauge,
            clock,
            (delay, token) =>
            {
                token.ThrowIfCancellationRequested();

                if (clock.Moved > Endless || ++turns > MostTurns)
                {
                    throw new TimeoutException($"the wait never ended: {turns} turns, {clock.Moved} on the clock");
                }

                clock.Advance(delay);
                onWait?.Invoke();
                return Task.CompletedTask;
            },
            name => name == LegAdmission.ProcessSlotVariable ? under : name == LegAdmission.HeavyLegVariable ? within : null);
    }

    /// <summary>Longer than any machine lets a leg wait: a test's wait past it would never have ended.</summary>
    private static readonly TimeSpan Endless = TimeSpan.FromMinutes(AdmissionSettings.MostWaitMinutes) + TimeSpan.FromDays(1);

    /// <summary>More turns than any test's wait takes: one past it is looking again without end.</summary>
    private const int MostTurns = 100_000;

    /// <summary>The slots kept at <paramref name="record"/>, on <paramref name="fileSystem"/> or the real one.</summary>
    public static MachineDispatchQueue Slots(HarnessFactory harness, string record, IFileSystem? fileSystem = null)
        => new(fileSystem ?? harness.FileSystem, harness.Output, harness.Identity, record);

    /// <summary>
    /// What takes a process slot for a program this tool starts outside any leg's work - a typed up or down's line - over the
    /// slots kept at <paramref name="record"/>, by the built-in values, its every wait passing at once; charged to no repository.
    /// </summary>
    public static CommandSlots ForCommands(HarnessFactory harness, string record)
        => new(Admission(harness, record, new ScriptedGauge(10), new ManualClock()), (_, _) => Task.FromResult((Rule(), (string?)null)), harness.FileSystem, harness.Platform);

    /// <summary>A rule with the numbers a test gives, the rest the built-in values a section left out takes.</summary>
    public static AdmissionRule Rule(
        int heavyLegs = AdmissionSettings.DefaultHeavyLegs,
        double maxMemoryPercent = AdmissionSettings.DefaultMaxMemoryPercent,
        int settleMost = AdmissionSettings.DefaultSettleMostSeconds,
        int pollSeconds = AdmissionSettings.DefaultPollSeconds,
        double maxWaitMinutes = AdmissionSettings.DefaultMaxWaitMinutes,
        double minFreeGiB = AdmissionSettings.DefaultMinFreeGiB)
        => new(
            heavyLegs,
            maxMemoryPercent,
            TimeSpan.FromSeconds(settleMost),
            TimeSpan.FromSeconds(pollSeconds),
            TimeSpan.FromMinutes(maxWaitMinutes),
            (long)(minFreeGiB * Gibibyte));

    /// <summary>
    /// A leg asking by <paramref name="rule"/>, whose every line of progress goes to <paramref name="said"/>, and whose
    /// build needs <paramref name="room"/> where it says: its tree, <c>/src/&lt;leg&gt;</c>, a repository of its own and so
    /// its tenant, unless <paramref name="repository"/> names another, and its run's priority <paramref name="priority"/>.
    /// </summary>
    public static AdmissionRequest Request(AdmissionRule rule, List<string> said, string leg = "mine", RoomNeed? room = null, string? repository = null, int priority = 1)
        => new(rule, $"run-{leg}", "build", leg, "local", $"/src/{leg}", "x86_64-gcc-debug", said.Add, room, priority, repository ?? $"/src/{leg}") { MemoryCounted = true };

    /// <summary>What a test's leg's build needs: <paramref name="gibibytes"/> on the filesystem of its build directory.</summary>
    public static RoomNeed Room(double gibibytes, string leg = "mine")
        => new((long)(gibibytes * Gibibyte), "as the test says", $"/src/{leg}/build", string.Empty);

    /// <summary>Writes <paramref name="claims"/> as the room's record beside the slots' at <paramref name="record"/>.</summary>
    public static void WriteClaims(string record, params RoomClaim[] claims)
    {
        var path = MachineDispatchQueue.RoomPathFor(record);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(claims, JsonStateFile.Options));
    }

    /// <summary>What the room's record beside the slots' at <paramref name="record"/> holds now.</summary>
    public static IReadOnlyList<RoomClaim> ReadClaims(string record)
        => File.Exists(MachineDispatchQueue.RoomPathFor(record))
            ? JsonSerializer.Deserialize<List<RoomClaim>>(File.ReadAllText(MachineDispatchQueue.RoomPathFor(record)), JsonStateFile.Options) ?? []
            : [];

    /// <summary>A gibibyte, as a test counts room.</summary>
    public const long Gibibyte = 1L << 30;

    /// <summary>
    /// A leg of another command holding a slot, or waiting for one, whose command allows <paramref name="slots"/> at once:
    /// this process stands for that command, so the entry stands for as long as the test runs, whatever machine name it
    /// carries, unless it names a process that has gone.
    /// </summary>
    public static SlotEntry Holder(HarnessFactory harness, string leg, string? machine = null, int? processId = null, int slots = AdmissionSettings.DefaultHeavyLegs, string? run = null)
        => new(
            machine ?? harness.Identity.CurrentMachine,
            processId ?? harness.Identity.CurrentId,
            run ?? $"run-{leg}",
            new DateTimeOffset(2026, 9, 30, 16, 29, 42, TimeSpan.Zero),
            "test",
            leg,
            "local",
            $"/src/{leg}",
            slots,
            processId is null ? harness.Identity.Current : "a-process-that-has-gone",
            "x86_64-gcc-release");

    /// <summary>Writes <paramref name="entries"/> as the slots' record, as another command would have left it.</summary>
    public static void Write(string record, params SlotEntry[] entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        File.WriteAllText(record, JsonSerializer.Serialize(entries, JsonStateFile.Options));
    }

    /// <summary>
    /// Dates the slots' record a second on: a test changes it within the tick of the file system's clock it was looked at in,
    /// where two changes are seconds apart on a machine.
    /// </summary>
    public static void Dated(string record) => File.SetLastWriteTimeUtc(record, File.GetLastWriteTimeUtc(record).AddSeconds(1));

    /// <summary>What the slots' record holds now.</summary>
    public static IReadOnlyList<SlotEntry> Read(string record)
        => File.Exists(record) ? JsonSerializer.Deserialize<List<SlotEntry>>(File.ReadAllText(record), JsonStateFile.Options) ?? [] : [];

    /// <summary>
    /// What the slots' record holds now, and the room's beside it, read while legs are asking: each under its record's
    /// own machine-wide step, as every reader of one is. Read past it, a read that meets the write of a unit taken or
    /// given back fails - or fails that write.
    /// </summary>
    public static (IReadOnlyList<SlotEntry> Slots, IReadOnlyList<RoomClaim> Claims) ReadWhileAsked(string record)
        => (MachineWideFile.Update(TestFiles.Here, Path.GetFullPath(record), MachineWideFile.Window, () => Read(record)),
            MachineWideFile.Update(TestFiles.Here, Path.GetFullPath(MachineDispatchQueue.RoomPathFor(record)), MachineWideFile.Window, () => ReadClaims(record)));
}
