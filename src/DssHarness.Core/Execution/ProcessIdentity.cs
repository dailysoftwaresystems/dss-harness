using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// Whether the process that took something still holds it.
/// </summary>
/// <remarks>
/// Staleness is decided by liveness, never by a timeout: a timeout is a guess about how long honest
/// work takes, and it eventually breaks an honest run. A pid alone cannot answer it either, because
/// pids are recycled — on Windows a freed one was measured coming back after about a hundred
/// allocations — so something that tells one process from the next holder of its id is recorded
/// with it.
/// <para>
/// That something is never recomputed from the clock as it stands. This repository does not trust a clock to order
/// anything, for a reason it states elsewhere: one host it serves steps its clock forward by about
/// 25 seconds every few seconds. A start time that is recomputed from the current clock — which is
/// what Linux hands back, being ticks since boot added to a boot time derived from the clock as it
/// is now — moves for every live process the moment the clock steps, and every live holder then
/// reads as a recycled id at once.
/// </para>
/// </remarks>
public interface IProcessIdentity
{
    /// <summary>This process's id, recorded in whatever it takes.</summary>
    int CurrentId { get; }

    /// <summary>The machine this process runs on, recorded so a holder elsewhere is recognisable as elsewhere.</summary>
    string CurrentMachine { get; }

    /// <summary>
    /// What tells the system this process runs on from every other (<see cref="Platform.IHostPlatform.MachineId"/>, and in
    /// a WSL distribution the identifier its root file system gives itself - <see cref="SystemIdentity.Of(IHostPlatform, IFileSystem)"/>),
    /// never the machine's name: Windows and a WSL distribution of it may carry one name, two distributions imported from
    /// one export one <c>machine-id</c>, and none can ask after another's processes.
    /// Recorded beside <see cref="CurrentMachine"/> where both systems read a record, so a holder of the other is never
    /// judged by this one's process table (<see cref="ProcessHolders.IsHere(IProcessIdentity, IRecordedProcess)"/>). A process that cannot ask after those outside
    /// its isolation adds its view after a <c>~</c> (<see cref="IProcessView"/>), for its table judges no more than its own.
    /// </summary>
    /// <exception cref="HarnessException">It could not be read, in its own words (<see cref="SystemIdentity.Of(IHostPlatform, IFileSystem, WindowsMountTable?)"/>).</exception>
    string CurrentSystem { get; }

    /// <summary>
    /// What tells this process from another that inherits its id, or <see langword="null"/> when this
    /// platform would not say. Recorded beside the id. Compared exactly on Linux, whose stamp holds no
    /// clock; on Windows and macOS it is the start as the machine's local time, and a start read whole
    /// quarter hours apart, up to 26 hours, is the same start read under another time zone.
    /// </summary>
    string? Current { get; }

    /// <summary>
    /// Whether the process that recorded <paramref name="processId"/> and <paramref name="stamp"/> is
    /// still running.
    /// </summary>
    /// <param name="processId">The recorded id.</param>
    /// <param name="stamp">The recorded stamp, or <see langword="null"/> when none was recorded.</param>
    bool IsAlive(int processId, string? stamp);

    /// <summary>
    /// What tells the process now carrying <paramref name="processId"/> from another later given its id, as
    /// <see cref="Current"/> tells this one; <see langword="null"/> where nothing carries it or its stamp cannot be read.
    /// </summary>
    /// <param name="processId">The process's id.</param>
    string? StampOf(int processId);

    /// <summary>
    /// Whether the process carrying <paramref name="processId"/> now is the one recorded with <paramref name="stamp"/>:
    /// its stamp read, and the same start. Unlike <see cref="IsAlive"/>, never where its stamp cannot be read - for what
    /// acts on that process, not for what stands aside from it, taking another process for it is the worse mistake.
    /// </summary>
    /// <param name="processId">The recorded id.</param>
    /// <param name="stamp">The recorded stamp.</param>
    bool IsSame(int processId, string stamp);

    /// <summary>
    /// Whether a process recorded on <paramref name="system"/>, another than this process's, can be asked after from here all the same: one recorded inside an isolation of
    /// this very system, asked after from outside it (<see cref="IProcessView"/>).
    /// </summary>
    /// <param name="system">The system the record names.</param>
    /// <param name="processId">The recorded id, as the process inside read its own.</param>
    /// <param name="ids">The ids here of the processes it may be, told apart by their stamps; none where no such process runs, or none can be asked after.</param>
    bool SeesInside(string system, int processId, out IReadOnlyList<int> ids);
}

/// <inheritdoc cref="IProcessIdentity"/>
/// <param name="platform">
/// Which system this is, because only Linux publishes a clock-free start time, and what its system keeps to tell the machine.
/// </param>
/// <param name="fileSystem">
/// Reads this system's table of mounts, and asks its root file system its identifier, which tells a WSL distribution from
/// another (<see cref="SystemIdentity"/>);
/// <see langword="null"/> reads the disk.
/// </param>
/// <param name="view">Which processes this one can ask after; as the system says it where <see langword="null"/>.</param>
public sealed class ProcessIdentity(IHostPlatform platform, IFileSystem? fileSystem = null, IProcessView? view = null) : IProcessIdentity
{
    /// <summary>What parts a system's identity from the view of a process that sees only part of it.</summary>
    internal const char Within = '~';

    private readonly IProcessView _view = view ?? new ProcessView();
    private readonly IHostPlatform _platform = platform;
    private readonly IFileSystem _fileSystem = fileSystem ?? new PhysicalFileSystem(FilePermissionsFactory.Create());
    private string? _system;

    private string? _current;
    private bool _read;

    public int CurrentId => Environment.ProcessId;

    public string CurrentMachine => Environment.MachineName;

    // Read once: what this process's system is cannot change while it runs.
    public string CurrentSystem => _system ??= SystemIdentity.Of(_platform, _fileSystem) + (_view.Own is { } own ? $"{Within}{own}" : string.Empty);

    public string? Current
    {
        get
        {
            // Measured once. This process's own answer cannot change while it runs, and a later
            // reading that disagreed would be the very fault this class exists to rule out.
            if (!_read)
            {
                _current = Stamp(CurrentId);
                _read = true;
            }

            return _current;
        }
    }

    public bool IsAlive(int processId, string? stamp)
    {
        if (processId <= 0)
        {
            return false;
        }

        if (stamp is not { Length: > 0 })
        {
            // Whoever recorded this could not be told apart from a later holder of its id, so the id
            // is all there is to go on. Reported as alive when something carries it: taking what a
            // live process holds is the worse mistake of the two.
            return Carried(processId);
        }

        var now = Stamp(processId);

        if (now is not { Length: > 0 })
        {
            // Nothing carries that id, or - off Windows, where every process's start can be read - this process may
            // not ask about it. Told apart below.
            return Carried(processId);
        }

        return string.Equals(now, stamp, StringComparison.Ordinal) || ZonesApart(now, stamp);
    }

    public bool SeesInside(string system, int processId, out IReadOnlyList<int> ids)
    {
        ArgumentNullException.ThrowIfNull(system);

        // From inside one isolation neither what runs outside it nor what runs in another can be asked after.
        var inside = CurrentSystem + Within;
        var here = _view.Own is null && system.StartsWith(inside, StringComparison.OrdinalIgnoreCase) ? _view.Here(processId, system[inside.Length..]) : null;
        ids = here ?? [];

        return here is not null;
    }

    public string? StampOf(int processId) => processId > 0 ? Stamp(processId) : null;

    public bool IsSame(int processId, string stamp)
    {
        ArgumentException.ThrowIfNullOrEmpty(stamp);

        return StampOf(processId) is { Length: > 0 } now && (string.Equals(now, stamp, StringComparison.Ordinal) || ZonesApart(now, stamp));
    }

    /// <summary>The finest step between two time zones' offsets: every zone's is a whole number of them.</summary>
    private static readonly TimeSpan ZoneStep = TimeSpan.FromMinutes(15);

    /// <summary>The farthest two time zones' offsets are apart: from UTC-12 to UTC+14.</summary>
    private static readonly TimeSpan ZonesSpan = TimeSpan.FromHours(26);

    /// <summary>
    /// Whether two start-time stamps are one start read under two time zones. Windows and macOS keep a process's start
    /// once, but hand it over converted to the local time of whoever asks, so a machine whose zone changed - a laptop
    /// set by where it is - reads a live process's start apart from the one recorded by exactly the difference between
    /// the two zones' offsets: a whole number of quarter hours, no more than a day and two hours. A later process given
    /// the same id would have had to start exactly that far apart, to the tick.
    /// </summary>
    private bool ZonesApart(string now, string recorded)
    {
        if (_platform.Current == PlatformId.Linux
            || !long.TryParse(now, NumberStyles.None, CultureInfo.InvariantCulture, out var nowTicks)
            || !long.TryParse(recorded, NumberStyles.None, CultureInfo.InvariantCulture, out var recordedTicks))
        {
            return false;
        }

        var apart = Math.Abs(nowTicks - recordedTicks);

        return apart <= ZonesSpan.Ticks && apart % ZoneStep.Ticks == 0;
    }

    /// <summary>
    /// What tells one process from the next holder of its id, or <see langword="null"/> when it could
    /// not be read.
    /// </summary>
    private string? Stamp(int processId)
        => _platform.Current == PlatformId.Linux ? LinuxStamp(processId) : StartTimeStamp(processId);

    /// <summary>
    /// The boot this machine is on and the tick within it that the process started. Neither moves
    /// when the clock does, so two readings of a live process always agree exactly.
    /// </summary>
    /// <remarks>
    /// The boot id is carried because ticks-since-boot start again at every boot, and a lock written
    /// before a restart would otherwise match a process started the same distance into the next one.
    /// </remarks>
    private static string? LinuxStamp(int processId)
    {
        try
        {
            var stat = File.ReadAllText($"/proc/{processId.ToString(CultureInfo.InvariantCulture)}/stat");

            return ProcStat.Stamp(stat, MachineBoot.LinuxBootId());
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The start time Windows and macOS record once, when the process is created, and never work out
    /// again, as its ticks. The runtime hands it over in the local time of the machine's zone as it is
    /// now, so a zone that changed moves it by whole quarter hours: <see cref="ZonesApart"/> reads that
    /// as the same start. Kept in that form, rather than turned back into an instant, so a stamp an
    /// earlier build recorded is still this build's, and one this build records is still an earlier one's.
    /// </summary>
    /// <remarks>
    /// On macOS it is read from the kernel's own record of the process (<see cref="ProcessGoing.MacStarted"/>), which the
    /// runtime's start is read from too, turned into ticks exactly as the runtime turns it: that record is read through the
    /// process's exit and while it is a zombie, as Linux's is, where the runtime's own reading refuses a process once it has
    /// entered its exit - while it is still closing what it held - and a process a stop ended would be taken for gone then.
    /// </remarks>
    private string? StartTimeStamp(int processId)
    {
        if (_platform.Current == PlatformId.MacOs)
        {
            // The runtime's own conversion (Process.StartTime on macOS), to the tick, so a stamp it gave is this one.
            return ProcessGoing.MacStarted(processId) is var (seconds, microseconds)
                ? (DateTime.UnixEpoch + TimeSpan.FromSeconds(seconds + (microseconds / (double)ProcessGoing.MicrosecondsInASecond))).ToLocalTime().Ticks.ToString(CultureInfo.InvariantCulture)
                : null;
        }

        try
        {
            using var process = Process.GetProcessById(processId);

            return process.StartTime.Ticks.ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // No process carries that id, so whoever recorded it has gone.
            return null;
        }
        catch (Exception ex) when (ex is Win32Exception or NotSupportedException)
        {
            // This user may not open it: a service's process, or one started elevated. Its start is read from the list
            // Windows keeps of every process instead, so an id a dead holder left, taken since by such a process, is never
            // read as that holder.
            return SystemProcessList.StartTicks(processId)?.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Whether anything at all carries <paramref name="processId"/>, for when it cannot be told apart
    /// from a later holder of the same id.
    /// </summary>
    private static bool Carried(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (Exception ex) when (ex is Win32Exception or NotSupportedException)
        {
            // It exists and this user may not ask it anything. Reported as alive: an unreadable
            // answer is never read as "it has gone", which would take what it holds.
            return true;
        }
    }
}

/// <summary>
/// What tells a system from every other, as a holder records it (<see cref="IProcessIdentity.CurrentSystem"/>): the one rule
/// of it.
/// </summary>
public static class SystemIdentity
{
    /// <summary>
    /// The identity of the system this process runs on, its table of mounts read here
    /// (<see cref="Of(IHostPlatform, IFileSystem, WindowsMountTable?)"/>).
    /// </summary>
    /// <param name="platform">The system's platform, and what it keeps to tell the machine.</param>
    /// <param name="fileSystem">Looks for WSL's marks and reads the table of mounts.</param>
    /// <exception cref="HarnessException">As <see cref="Of(IHostPlatform, IFileSystem, WindowsMountTable?)"/> says.</exception>
    public static string Of(IHostPlatform platform, IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(platform);

        // Only Linux keeps the table: elsewhere nothing is read, as nothing would be there.
        return Of(platform, fileSystem, platform.Current == PlatformId.Linux ? WindowsDriveMounts.Table(fileSystem) : null);
    }

    /// <summary>
    /// The identity of the system this process runs on: its machine's identifier (<see cref="IHostPlatform.MachineId"/>),
    /// and in a WSL distribution - as WSL's own marks say (<see cref="WslKernel.Says(PlatformId, IFileSystem, WindowsMountTable?)"/>) -
    /// the identifier its root file system gives itself after a slash (<see cref="IFileSystem.FileSystemIdOf"/> of <c>/</c>):
    /// what every process of the distribution reads alike, whatever started it - WSL, its <c>sshd</c>, <c>sudo</c>,
    /// <c>cron</c> or a service - through every restart and whatever order WSL attaches its disks in, and what a
    /// distribution installed, or imported from an archive, has of its own, so two imported from one export, sharing one
    /// <c>machine-id</c>, are two systems, each judging only its own processes. Never a variable of the environment, which
    /// a process WSL did not start never carries, nor the device the root is mounted from, which WSL 2 names by the order
    /// the distributions started in.
    /// </summary>
    /// <remarks>
    /// Two distributions imported from byte copies of one disk image carry one file system's identifier, as they carry
    /// one <c>machine-id</c>: they are one system, nothing on either telling them apart. WSL 1's root file system is not
    /// claimed to tell its distributions apart: what it gives as its identifier is unmeasured.
    /// </remarks>
    /// <param name="platform">The system's platform, and what it keeps to tell the machine.</param>
    /// <param name="fileSystem">Looks for WSL's marks, and asks the root file system its identifier.</param>
    /// <param name="mounts">This system's table of mounts as it was read once (<see cref="WindowsDriveMounts.Table"/>); <see langword="null"/> where it could not be.</param>
    /// <exception cref="HarnessException">
    /// A WSL distribution's root file system would not give its identifier - what was asked named, the system's words of
    /// why after it - or a Linux system none of WSL's other marks names could not read its table of mounts, the last that
    /// would: a file failure the harness met (<see cref="HarnessExit.FileFailed"/>), the end of every run
    /// (<see cref="KnownCauses.InAFileEveryRunDecidesBy"/>), never the machine's identifier alone, which would read a
    /// distribution's records as another's and another's as its own. Raised in these words of its own and in no shape a
    /// file failure's catch takes, so no reader of a record that asks this system's identity says it as that record's
    /// failure.
    /// </exception>
    public static string Of(IHostPlatform platform, IFileSystem fileSystem, WindowsMountTable? mounts)
    {
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(fileSystem);

        var machine = platform.MachineId.Id;

        if (WslKernel.Says(platform.Current, fileSystem, mounts))
        {
            string root;

            try
            {
                root = fileSystem.FileSystemIdOf("/");
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw KnownCauses.InAFileEveryRunDecidesBy(ex, why => $"{Untold} the identifier of its root file system ('/') could not be read: {why}");
            }

            return $"{machine}/{root}";
        }

        return platform.Current == PlatformId.Linux && mounts is null
            ? throw KnownCauses.InAFileEveryRunDecidesBy(
                new IOException($"What is mounted here could not be read from '{WindowsDriveMounts.MountsFile}', and none of WSL's other marks is here."),
                _ => $"{Untold} what is mounted here could not be read from '{WindowsDriveMounts.MountsFile}', and none of WSL's other marks is here, so whether it is a WSL distribution cannot be told.")
            : machine;
    }

    /// <summary>What every failure to read this system's identity begins with.</summary>
    private const string Untold = "This system's identity - which tells it from the other systems of its machine - cannot be told:";
}

/// <summary>
/// A process a record names as what took something, asked for something or holds something: what tells whether it still
/// stands, and how a line names it (<see cref="ProcessHolders"/>). Every record of such a process carries all four, so
/// none can be judged without the system it was recorded on - Windows and its WSL, one name and two systems, both read a
/// record kept in a tree either reaches, or in Windows' user state.
/// </summary>
public interface IRecordedProcess
{
    /// <summary>The machine it runs on, by its name (<see cref="IProcessIdentity.CurrentMachine"/>).</summary>
    string Machine { get; }

    /// <summary>Its process id.</summary>
    int ProcessId { get; }

    /// <summary>What tells it from another that inherits its id; <see langword="null"/> where it carries none.</summary>
    string? ProcessStamp { get; }

    /// <summary>
    /// The system it runs on (<see cref="IProcessIdentity.CurrentSystem"/>); <see langword="null"/> where a build before
    /// systems were recorded wrote the record, which is told by its machine's name.
    /// </summary>
    string? System { get; }
}

/// <summary>What a process a record names is, as this process can ask after it (<see cref="ProcessHolders.Find(IProcessIdentity, IRecordedProcess)"/>).</summary>
/// <param name="Known">Whether it can be asked after from here; where it cannot, it is never taken for ended.</param>
/// <param name="Id">Its id here, where it still runs; <see langword="null"/> where it has ended, or is not known.</param>
public readonly record struct ProcessFound(bool Known, int? Id);

/// <summary>
/// What a record of the process that took something says of it, as this machine can tell: whether it still stands,
/// how a refusal names it, and what is said when it is reclaimed or taken.
/// </summary>
/// <remarks>
/// One place for what the run lock and a log directory's owner decide the same way - a holder on this machine stands
/// while its process runs, and one naming another machine until <c>--force-lock</c> takes it - so neither can come to
/// disagree with the other about which holder is gone. A machine's heavy-leg slots and the set-ups its legs hold are
/// told by <see cref="IProcessIdentity.IsAlive"/> alone, every entry of their records being this machine's whatever
/// name it carries; they name their holders, and say what was reclaimed, as the other two do.
/// <para>
/// Every record a reader of another's may judge (<see cref="IRecordedProcess"/>) is judged whole, through the overloads
/// that take it, so the system it was recorded on decides wherever it is recorded - a log directory's owner, a history
/// pack's, a stop's asker, a flow's or a child session's owner, git's work records, a host's asker, the run lock's holder
/// and the claim on the record of holds alike - and none is judged by the machine's name alone where its system is known.
/// </para>
/// </remarks>
public static class ProcessHolders
{
    /// <summary>Whether what <paramref name="process"/> took still stands (<see cref="Stands(IProcessIdentity, string, int, string?, string?)"/>), by the system it was recorded on where it was.</summary>
    /// <param name="identity">This process, and how the liveness of another is told.</param>
    /// <param name="process">The process a record names.</param>
    public static bool Stands(this IProcessIdentity identity, IRecordedProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);

        return identity.Stands(process.Machine, process.ProcessId, process.ProcessStamp, process.System);
    }

    /// <summary>Whether <paramref name="process"/> runs on this system (<see cref="IsHere(IProcessIdentity, string, string?)"/>).</summary>
    /// <param name="identity">This process.</param>
    /// <param name="process">The process a record names.</param>
    public static bool IsHere(this IProcessIdentity identity, IRecordedProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);

        return identity.IsHere(process.Machine, process.System);
    }

    /// <summary>
    /// Whether <paramref name="process"/> is this very process: on this system (<see cref="IsHere(IProcessIdentity, IRecordedProcess)"/>),
    /// and this process by its id and stamp (<see cref="IsThisProcess(IProcessIdentity, int, string?)"/>). The one rule a
    /// record is read as this process's own by - a claim's holder, git's work records, a flow's owner and the session a
    /// request was handed to, a log directory's or a worker's owner - every reader that means this very process asking it.
    /// A reader that decides by the id alone says why where it does: one that never ends this process's id, whoever
    /// recorded it, and one that tells this process's own by a name of its own.
    /// </summary>
    /// <param name="identity">This process.</param>
    /// <param name="process">The process a record names.</param>
    public static bool IsThisProcess(this IProcessIdentity identity, IRecordedProcess process)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(process);

        return identity.IsHere(process) && identity.IsThisProcess(process.ProcessId, process.ProcessStamp);
    }

    /// <summary>
    /// Whether the process a record of this system alone names by <paramref name="processId"/> and <paramref name="stamp"/> is
    /// this very process: its id, with this process's own stamp - never another that inherited its id, where the system gives
    /// a stamp (<see cref="IProcessIdentity.Current"/>); where it gives none, the id alone tells it. The rule
    /// <see cref="IsThisProcess(IProcessIdentity, IRecordedProcess)"/> asks once the record is of this system, and asked
    /// itself by a record kept in this system's own user state, every entry that system's - the set-ups its legs hold, the
    /// web search's paces.
    /// </summary>
    /// <param name="identity">This process.</param>
    /// <param name="processId">The process id the record names.</param>
    /// <param name="stamp">The stamp it names that process by; <see langword="null"/> where it names none.</param>
    public static bool IsThisProcess(this IProcessIdentity identity, int processId, string? stamp)
    {
        ArgumentNullException.ThrowIfNull(identity);

        return processId == identity.CurrentId && string.Equals(stamp, identity.Current, StringComparison.Ordinal);
    }

    /// <summary><paramref name="process"/> as a line names it (<see cref="Name(IProcessIdentity, string, int, string?)"/>).</summary>
    /// <param name="identity">This process.</param>
    /// <param name="process">The process a record names.</param>
    public static string Name(this IProcessIdentity identity, IRecordedProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);

        return identity.Name(process.Machine, process.ProcessId, process.System);
    }

    /// <summary>What a name of <paramref name="process"/> adds where it is another system's or machine's (<see cref="Elsewhere(IProcessIdentity, string, string?)"/>).</summary>
    /// <param name="identity">This process.</param>
    /// <param name="process">The process a record names.</param>
    public static string Elsewhere(this IProcessIdentity identity, IRecordedProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);

        return identity.Elsewhere(process.Machine, process.System);
    }

    /// <summary>What a refusal adds where <paramref name="process"/> cannot be asked after from here (<see cref="ElsewhereNote(IProcessIdentity, string, string?, WayOut)"/>).</summary>
    /// <param name="identity">This process.</param>
    /// <param name="process">The process a record names.</param>
    /// <param name="wayOut">The way out the asking command has.</param>
    public static string ElsewhereNote(this IProcessIdentity identity, IRecordedProcess process, WayOut wayOut)
    {
        ArgumentNullException.ThrowIfNull(process);

        return identity.ElsewhereNote(process.Machine, process.System, wayOut);
    }

    /// <summary>
    /// Whether two records name processes of one system: by the systems both record, where both do - Windows and its WSL,
    /// one name, are two - and by the machines' names where either records none, as a build before systems were recorded
    /// wrote.
    /// </summary>
    /// <param name="one">The process one record names.</param>
    /// <param name="other">The process the other names.</param>
    public static bool SameSystem(IRecordedProcess one, IRecordedProcess other)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(other);

        return one.System is { } system && other.System is { } its
            ? string.Equals(system, its, StringComparison.OrdinalIgnoreCase)
            : SameMachine(one.Machine, other.Machine);
    }

    /// <summary>
    /// Ends <paramref name="process"/> where it stands (<see cref="EndWhereItStandsAsync(IProcessIdentity, string, int, string?, TimeSpan, CancellationToken)"/>),
    /// one of another system - Windows' read from its WSL, or the other way round - never ended, as another machine's is not.
    /// </summary>
    /// <param name="identity">This process, and how another is told.</param>
    /// <param name="process">The process a record names.</param>
    /// <param name="wait">How long the process is given to go once it is ended.</param>
    /// <param name="cancellationToken">Stops the waiting: the caller's own interrupt, thrown as one, never read as the wait spent.</param>
    public static Task<ProcessEnding> EndWhereItStandsAsync(
        this IProcessIdentity identity,
        IRecordedProcess process,
        TimeSpan wait,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(process);

        return identity.EndWhereItStandsWithAsync(process.Machine, process.ProcessId, process.ProcessStamp, process.System, wait, KillAndWaitAsync, cancellationToken);
    }

    /// <summary>
    /// Whether what the process <paramref name="processId"/> on <paramref name="machine"/> took still stands: on this
    /// machine, while that process runs; on another, until somebody takes it over, since nothing here can ask that
    /// machine whether it still runs. So does one recorded outside the isolation this process runs in, or inside another, which it cannot see
    /// (<see cref="IProcessView"/>): never taken for ended, which would take what a live process holds. One recorded inside an isolation is told from outside it.
    /// </summary>
    /// <param name="identity">This process, and how the liveness of another is told.</param>
    /// <param name="machine">The machine the record names.</param>
    /// <param name="processId">The process id it names.</param>
    /// <param name="stamp">The stamp it names, or <see langword="null"/> where it carries none.</param>
    /// <param name="system">The system the record names (<see cref="IProcessIdentity.CurrentSystem"/>), or <see langword="null"/> where it names none.</param>
    public static bool Stands(this IProcessIdentity identity, string machine, int processId, string? stamp, string? system = null)
    {
        ArgumentNullException.ThrowIfNull(identity);

        var found = identity.Find(machine, processId, stamp, system);

        return !found.Known || found.Id is not null;
    }

    /// <summary>
    /// The process a record names, as this one can ask after it: the one owner of whether it can, and by which id. Of this system, by its own id; recorded inside an isolation
    /// of this system and asked after from outside, by the id it has here, which on Linux is another (<see cref="IProcessIdentity.SeesInside"/>); and any other not known.
    /// </summary>
    /// <param name="identity">This process, and how the liveness of another is told.</param>
    /// <param name="machine">The machine the record names.</param>
    /// <param name="processId">The process id it names.</param>
    /// <param name="stamp">The stamp it names, or <see langword="null"/> where it carries none.</param>
    /// <param name="system">The system the record names (<see cref="IProcessIdentity.CurrentSystem"/>), or <see langword="null"/> where it names none.</param>
    public static ProcessFound Find(this IProcessIdentity identity, string machine, int processId, string? stamp, string? system = null)
    {
        ArgumentNullException.ThrowIfNull(identity);

        return identity.IsHere(machine, system) ? new ProcessFound(true, identity.IsAlive(processId, stamp) ? processId : null)
            : system is not null && identity.SeesInside(system, processId, out var ids) ? new ProcessFound(true, ids.Where(id => identity.IsAlive(id, stamp)).Select(id => (int?)id).FirstOrDefault())
            : default;
    }

    /// <summary><see cref="Find(IProcessIdentity, string, int, string?, string?)"/> for the process <paramref name="process"/> names.</summary>
    /// <param name="identity">This process, and how the liveness of another is told.</param>
    /// <param name="process">The process a record names.</param>
    public static ProcessFound Find(this IProcessIdentity identity, IRecordedProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);

        return identity.Find(process.Machine, process.ProcessId, process.ProcessStamp, process.System);
    }

    /// <summary>
    /// Whether the process a record names runs on the system this process runs on, so this system's process table tells
    /// whether it still runs: by the system the record names where it names one (<see cref="IProcessIdentity.CurrentSystem"/>),
    /// whatever the machine's name - Windows and its WSL carry one name and are two systems, neither asking after the
    /// other's processes - and by the machine's name where it names none, as a build before systems were recorded wrote.
    /// </summary>
    /// <param name="identity">This process.</param>
    /// <param name="machine">The machine a record names.</param>
    /// <param name="system">The system it names, or <see langword="null"/> where it names none.</param>
    public static bool IsHere(this IProcessIdentity identity, string machine, string? system = null)
    {
        ArgumentNullException.ThrowIfNull(identity);

        return system is null ? SameMachine(machine, identity.CurrentMachine) : string.Equals(system, identity.CurrentSystem, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether a record naming <paramref name="machine"/> and <paramref name="system"/> names another system under this
    /// machine's name - Windows' process read from its WSL, or the other way round - which a line says as such.
    /// </summary>
    private static bool AnotherSystemOfTheName(IProcessIdentity identity, string machine, string? system)
        => system is not null && !identity.IsHere(machine, system) && SameMachine(machine, identity.CurrentMachine);

    /// <summary>Whether two records name the same machine: its name, which a machine's own records keep, whatever its case.</summary>
    /// <param name="one">The machine one record names.</param>
    /// <param name="other">The machine the other names.</param>
    public static bool SameMachine(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A holder as a line names it: <c>pid 12, run R, since 2026-09-30 16:32:14Z</c> - never by the name of the machine it
    /// runs on, which its record alone keeps: a host's lines are read on the machine that sent it work, and wherever that
    /// machine's output goes.
    /// </summary>
    /// <param name="processId">Its process id.</param>
    /// <param name="runId">Its run.</param>
    /// <param name="since">When it took what it holds, or asked for it.</param>
    public static string Describe(int processId, string runId, DateTimeOffset since)
        => string.Create(CultureInfo.InvariantCulture, $"{Pid(processId)}, {RunLine.Message(runId)}, since {since:u}");

    /// <summary>
    /// A process a record names, as a line names it: <c>pid 12</c> where the record names this machine, and
    /// <c>pid 12 on another machine</c> where it names another - never naming that machine, which its record alone keeps.
    /// </summary>
    /// <param name="identity">This process.</param>
    /// <param name="machine">The machine the record names.</param>
    /// <param name="processId">Its process id.</param>
    /// <param name="system">The system the record names, or <see langword="null"/> where it names none.</param>
    public static string Name(this IProcessIdentity identity, string machine, int processId, string? system = null)
        => $"{Pid(processId)}{identity.Elsewhere(machine, system)}";

    /// <summary>
    /// What a process's name adds where its record names another machine - <c> on another machine</c> - and nothing where
    /// it names this one: the one way every line says a process is another machine's, never naming that machine. One of this very system on the
    /// other side of an isolation is said to be there (<see cref="AcrossIsolation"/>).
    /// </summary>
    /// <param name="identity">This process.</param>
    /// <param name="machine">The machine the record names.</param>
    /// <param name="system">The system the record names, or <see langword="null"/> where it names none.</param>
    public static string Elsewhere(this IProcessIdentity identity, string machine, string? system = null)
        => identity.IsHere(machine, system) ? string.Empty
            : AcrossIsolation(identity, system) is { } inside ? inside ? " outside this isolation" : " inside an isolation"
            : AnotherSystemOfTheName(identity, machine, system) ? " in another system" : " on another machine";

    /// <summary>
    /// Whether this process is the one inside an isolation where <paramref name="system"/> is this very system seen from the other side of one, or from inside another
    /// (<see cref="IProcessIdentity.CurrentSystem"/>); <see langword="null"/> where it is another system.
    /// </summary>
    internal static bool? AcrossIsolation(IProcessIdentity identity, string? system)
    {
        if (system is null)
        {
            return null;
        }

        var own = identity.CurrentSystem.Split(ProcessIdentity.Within);

        return string.Equals(own[0], system.Split(ProcessIdentity.Within)[0], StringComparison.OrdinalIgnoreCase) ? own.Length > 1 : null;
    }

    /// <summary>A process of this machine by its id, as every line names one.</summary>
    private static string Pid(int processId) => string.Create(CultureInfo.InvariantCulture, $"pid {processId}");

    /// <summary>
    /// A holder whose record names <paramref name="machine"/>, as a line names it: as
    /// <see cref="Describe(int, string, DateTimeOffset)"/> does one on this machine, and one recorded on another said to be,
    /// without naming it: <c>pid 12 on another machine, run R, since 2026-09-30 16:32:14Z</c>.
    /// </summary>
    /// <param name="identity">This process.</param>
    /// <param name="machine">The machine the record names.</param>
    /// <param name="processId">Its process id.</param>
    /// <param name="runId">Its run.</param>
    /// <param name="since">When it took what it holds, or asked for it.</param>
    /// <param name="system">The system the record names, or <see langword="null"/> where it names none.</param>
    public static string Describe(this IProcessIdentity identity, string machine, int processId, string runId, DateTimeOffset since, string? system = null)
        => string.Create(CultureInfo.InvariantCulture, $"{identity.Name(machine, processId, system)}, {RunLine.Message(runId)}, since {since:u}");

    /// <summary>What is said when a dead holder's <paramref name="what"/> is taken back.</summary>
    /// <param name="what">What it held, as a line names it.</param>
    /// <param name="holder">The holder, as <see cref="Describe(IProcessIdentity, string, int, string, DateTimeOffset, string?)"/> names it.</param>
    public static string Reclaimed(string what, string holder) => $"Reclaimed {what} from {holder}, which is no longer running.";

    /// <summary>What is said when <c>--force-lock</c> takes <paramref name="what"/> from a holder that may still run.</summary>
    /// <param name="what">What it held, as a line names it.</param>
    /// <param name="holder">The holder, as <see cref="Describe(IProcessIdentity, string, int, string, DateTimeOffset, string?)"/> names it.</param>
    public static string TakenByForce(string what, string holder) => $"Taking {what} from {holder} because --force-lock was given.";

    /// <summary>
    /// What a refusal or a wait adds for a holder recorded on a machine by another name, or on the other system of this
    /// one: nothing here can ask it whether it still runs - nor tell a machine from this one renamed since, as a Mac is by
    /// each network it joins - so the reader is told the way out the asking command has once it does not
    /// (<paramref name="wayOut"/>), rather than waiting for ever: <c>--force-lock</c> only where that command has it.
    /// </summary>
    /// <param name="identity">This process.</param>
    /// <param name="machine">The machine the record names.</param>
    /// <param name="system">The system the record names, or <see langword="null"/> where it names none.</param>
    /// <param name="wayOut">The way out the asking command has.</param>
    public static string ElsewhereNote(this IProcessIdentity identity, string machine, string? system, WayOut wayOut)
    {
        ArgumentNullException.ThrowIfNull(wayOut);

        return identity.IsHere(machine, system) || AcrossIsolation(identity, system) is false ? string.Empty
            : AcrossIsolation(identity, system) is true
                ? $" (it runs outside the isolation this runs in, from where it cannot be asked whether it still runs; {wayOut.Said})"
            : AnotherSystemOfTheName(identity, machine, system)
                ? $" (that system - Windows, or a WSL distribution of it - cannot be asked from this one whether it still runs; {wayOut.Said})"
                : $" (that machine - or this one, under an earlier name - cannot be asked whether it still runs; {wayOut.Said})";
    }

    /// <summary>
    /// What a holder's description ends with where the record carries no stamp - the time its process started, which a
    /// system that gives a process none leaves out as an older build did, so which of the two wrote it is never said.
    /// Such a record is kept while anything at all carries its id, so it can outlive its run once that id comes back
    /// around to something else; saying so tells the reader the way out the asking command has rather than waiting.
    /// </summary>
    /// <param name="stamp">The record's stamp.</param>
    /// <param name="wayOut">The way out the asking command has.</param>
    public static string UnstampedNote(string? stamp, WayOut wayOut)
    {
        ArgumentNullException.ThrowIfNull(wayOut);

        return stamp is { Length: > 0 }
            ? string.Empty
            : $" (recorded without the time its process started, so a reused id cannot be told from it; {wayOut.Said})";
    }

    /// <summary>
    /// Ends the process a record names where it stands, with all it started, without asking it - a stop's <c>--now</c>,
    /// for a process that no longer answers: only one of this machine's, never this one nor one whose tree holds this one -
    /// that is said not ended, as the walk refuses it (<see cref="Containment.EndTree"/>) - and only the process the record
    /// names by its start - then waits for it to go, at most <paramref name="wait"/>. One place for what every such stop
    /// decides, so no two can come to end a process the other would leave.
    /// </summary>
    /// <param name="identity">This process, and how another is told.</param>
    /// <param name="machine">The machine the record names.</param>
    /// <param name="processId">The process id it names.</param>
    /// <param name="stamp">The stamp it names, or <see langword="null"/> where it carries none.</param>
    /// <param name="wait">How long the process is given to go once it is ended.</param>
    /// <param name="cancellationToken">Stops the waiting: the caller's own interrupt, thrown as one, never read as the wait spent.</param>
    public static Task<ProcessEnding> EndWhereItStandsAsync(
        this IProcessIdentity identity,
        string machine,
        int processId,
        string? stamp,
        TimeSpan wait,
        CancellationToken cancellationToken = default)
        => identity.EndWhereItStandsWithAsync(machine, processId, stamp, wait, KillAndWaitAsync, cancellationToken);

    /// <summary>
    /// <see cref="EndWhereItStandsAsync(IProcessIdentity, string, int, string?, TimeSpan, CancellationToken)"/>, ending the
    /// process by <paramref name="killAndWait"/> - which ends it with its tree and waits for it to go until the token it is
    /// given is cancelled - a test's where it stands in for the machine's own.
    /// </summary>
    internal static Task<ProcessEnding> EndWhereItStandsWithAsync(
        this IProcessIdentity identity,
        string machine,
        int processId,
        string? stamp,
        TimeSpan wait,
        Func<int, CancellationToken, Task> killAndWait,
        CancellationToken cancellationToken)
        => identity.EndWhereItStandsWithAsync(machine, processId, stamp, system: null, wait, killAndWait, cancellationToken);

    /// <summary>
    /// <see cref="EndWhereItStandsWithAsync(IProcessIdentity, string, int, string?, TimeSpan, Func{int, CancellationToken, Task}, CancellationToken)"/>
    /// for a process recorded on <paramref name="system"/>, ended only where it can be asked after from here
    /// (<see cref="Find(IProcessIdentity, string, int, string?, string?)"/>).
    /// </summary>
    internal static async Task<ProcessEnding> EndWhereItStandsWithAsync(
        this IProcessIdentity identity,
        string machine,
        int processId,
        string? stamp,
        string? system,
        TimeSpan wait,
        Func<int, CancellationToken, Task> killAndWait,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(killAndWait);

        if (!identity.IsHere(machine, system))
        {
            switch (identity.Find(machine, processId, stamp, system))
            {
                case { Known: false }:
                    return new ProcessEnding(ProcessEnded.Elsewhere);

                case { Id: { } here }:
                    // Inside an isolation of this system: ended by the id it has here.
                    processId = here;
                    break;

                default:
                    return new ProcessEnding(ProcessEnded.AlreadyGone);
            }
        }

        // By the id alone, never this very process's rule (IsThisProcess): whatever stamp the record names, a process of this
        // id on this system is this one now, and is never ended here.
        if (processId == identity.CurrentId)
        {
            return new ProcessEnding(ProcessEnded.Itself);
        }

        if (stamp is not { } recorded || !identity.IsSame(processId, recorded))
        {
            return new ProcessEnding(identity.IsAlive(processId, stamp) ? ProcessEnded.CannotTell : ProcessEnded.AlreadyGone);
        }

        // A caller that has given up already ends nothing.
        cancellationToken.ThrowIfCancellationRequested();

        using var bound = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        try
        {
            bound.CancelAfter(wait);
            await killAndWait(processId, bound.Token).ConfigureAwait(false);
        }
        catch (ArgumentException)
        {
            // It ended meanwhile.
        }
        catch (OperationCanceledException) when (bound.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return new ProcessEnding(ProcessEnded.NotGone);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException or AggregateException)
        {
            return new ProcessEnding(ProcessEnded.CouldNotEnd, ex.Message.TrimEnd('.'));
        }

        return new ProcessEnding(ProcessEnded.Ended);
    }

    /// <summary>
    /// The machine's own end of a process: it and its whole tree, ended through the one walk that ends a tree
    /// (<see cref="Containment.EndTree"/>), then the process alone waited for until <paramref name="bound"/> is cancelled -
    /// what else of its tree the walk ended is let go of as this returns, never waited for.
    /// </summary>
    private static async Task KillAndWaitAsync(int processId, CancellationToken bound)
    {
        using var process = System.Diagnostics.Process.GetProcessById(processId);
        using var ended = new EndedProcesses(ProcessEnds.Machine);

        Containment.EndTree(process, group: false, ended);
        await process.WaitForExitAsync(bound).ConfigureAwait(false);
    }

    /// <summary>
    /// What a stop's <c>--now</c> answers where ending its process left it nothing more to do
    /// (<see cref="EndWhereItStandsAsync(IProcessIdentity, IRecordedProcess, TimeSpan, CancellationToken)"/>): nothing was done - the process is another machine's, this very one, or
    /// cannot be told to be the one recorded - or it was not ended, or did not go, and its record is kept. Null where it
    /// was ended or had already gone, which each stop goes on from in its own way. One wording for every such stop.
    /// </summary>
    /// <param name="ending">How ending it went.</param>
    /// <param name="holder">The process by its part, as a line names it: <c>run 20261022-035935-e6571255's dispatcher</c>.</param>
    /// <param name="name">The process as a line names it.</param>
    /// <param name="record">What records it as the holder, and is kept where it was not ended: <c>owner file</c>.</param>
    /// <param name="ask">The command that asks it to stop instead, without <c>--now</c>.</param>
    /// <param name="wait">How long it was given to go.</param>
    public static CommandOutcome? NothingMoreToDo(this ProcessEnding ending, string holder, string name, string record, string ask, TimeSpan wait)
    {
        ArgumentNullException.ThrowIfNull(ending);

        return ending.How switch
        {
            ProcessEnded.Elsewhere => CommandOutcome.Refused(
                $"{holder} runs on another machine ({name}); --now ends only a process of this machine. {ask} without --now asks it to stop, or end it on its own machine. Nothing was changed."),
            ProcessEnded.Itself => CommandOutcome.Refused($"{holder} is this very process; --now ends another process. Nothing was changed."),
            ProcessEnded.CannotTell => CommandOutcome.Refused(
                $"{name} cannot be told to be {holder} - its start cannot be read beside the one its {record} recorded - so it was not ended. Nothing was changed."),
            ProcessEnded.NotGone => CommandOutcome.Failed(
                HarnessExit.CommandFailed,
                $"{name}, {holder}, was ended and had not gone within {wait.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s; its {record} is kept"),
            ProcessEnded.CouldNotEnd => CommandOutcome.Failed(HarnessExit.CommandFailed, $"{name}, {holder}, could not be ended: {ReportText.Clause(ending.Why)}; its {record} is kept"),
            _ => null,
        };
    }
}

/// <summary>How ending a recorded process where it stood went (<see cref="ProcessHolders.EndWhereItStandsAsync(IProcessIdentity, IRecordedProcess, TimeSpan, CancellationToken)"/>).</summary>
public enum ProcessEnded
{
    /// <summary>It was ended, and has gone.</summary>
    Ended,

    /// <summary>The record names another machine: nothing was done.</summary>
    Elsewhere,

    /// <summary>The record names this very process: nothing was done.</summary>
    Itself,

    /// <summary>The process the record names had already ended: nothing was done.</summary>
    AlreadyGone,

    /// <summary>A process carries the id, and cannot be told to be the one recorded - its start unreadable beside the record's: nothing was done.</summary>
    CannotTell,

    /// <summary>It was ended, and had not gone within the wait.</summary>
    NotGone,

    /// <summary>It could not be ended (<see cref="ProcessEnding.Why"/> says why).</summary>
    CouldNotEnd,
}

/// <summary>How ending a recorded process where it stood went, and why where it could not be ended.</summary>
/// <param name="How">How it went.</param>
/// <param name="Why">Why it could not be ended, where it could not; null otherwise.</param>
public sealed record ProcessEnding(ProcessEnded How, string? Why = null);
