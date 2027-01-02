using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// What a power cut left of a record of what processes hold - a run lock, the holds on hosts' copies, a machine's queue, a
/// directory's owner: zeros in place of what was written, or no byte (<see cref="ZerosException"/>), which a release before records were
/// put on the disk leaves (<see cref="WholeFiles.WriteOnDisk"/>). Who it named cannot be read, and need not be: the cut ended
/// every process of the machine, so where the machine has started since the record was written nothing in it still holds
/// anything, and it is read as holding nothing, which the next write of it replaces.
/// </summary>
/// <remarks>
/// A WSL distribution starts again by itself while Windows, whose processes write there too, goes on: its own start tells nothing,
/// and Windows' start, which ends the processes of both, is asked of Windows itself (<see cref="IWindowsHost.StartAsync"/>), for a record on the
/// distribution's own disk and on one of Windows' alike. Nothing is told on a file system that is no disk of this machine's, a share or a
/// folder its host lends it, which another machine writes, nor where Windows cannot be asked. There the record is refused as any that
/// does not read is, saying why, for a person to judge.
/// </remarks>
internal static class PowerCuts
{
    /// <summary>The running operation's teller, with the records it was told of (<see cref="TellingTo"/>).</summary>
    private static readonly AsyncLocal<Telling?> Teller = new();

    /// <summary>
    /// Makes <paramref name="tell"/> what the running operation is told by of each record read as holding nothing, once for
    /// each, until the answer is disposed: the reads are deep below every caller that could say it.
    /// </summary>
    /// <param name="tell">Says a line.</param>
    /// <param name="windows">Asks Windows when it started, on Windows and in a WSL distribution of it; the outer operation's, else nobody, where null.</param>
    public static IDisposable TellingTo(Action<string> tell, Func<CancellationToken, Task<WindowsStartTold>>? windows = null)
    {
        ArgumentNullException.ThrowIfNull(tell);

        return Teller.Value = new Telling(tell, windows ?? Teller.Value?.Windows, Teller.Value);
    }

    /// <summary>
    /// Whether <paramref name="path"/>, a record of what processes hold that did not read for <paramref name="unread"/>, holds
    /// zeros and was written before this machine last started: it then holds nothing, which the running operation is told.
    /// </summary>
    /// <param name="fileSystem">Dates the record.</param>
    /// <param name="path">The record.</param>
    /// <param name="unread">Why it did not read.</param>
    /// <param name="stands">Why one of zeros is not judged so, whole sentences; null for any other record.</param>
    public static bool Ended(IFileSystem fileSystem, string path, Exception unread, out string? stands)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        stands = null;

        if (unread is not ZerosException zeros)
        {
            return false;
        }

        try
        {
            var (started, untold) = StartOf(fileSystem, path);

            if (started is null)
            {
                stands = Untold(untold!);
                return false;
            }

            if (fileSystem.LastWriteTimeUtc(path) >= started)
            {
                stands = Since;
                return false;
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // When it was written, or where it lies, is not told: refused, as one written since the start is.
            stands = Untold(ex.Message);
            return false;
        }

        Teller.Value?.Say(path, zeros.Empty);
        return true;
    }

    /// <summary>What is said of a record read as holding nothing.</summary>
    /// <param name="path">The record.</param>
    /// <param name="empty">Whether it holds no byte at all, never its length in zeros.</param>
    internal static string Said(string path, bool empty = false)
        => $"'{path}' {(empty ? "is empty" : "holds nothing but zeros")}, as a power cut left it: who it named cannot be read, but this machine has started since it was written, so nothing it named still runs on this machine. It is read as holding nothing, and its next change writes it anew.";

    /// <summary>
    /// What is said of a record not seen to be older than the machine's start. Windows' fast start-up, and a sleep or a hibernation, take the
    /// kernel up as it was, so a person is told what is a start: to shut down and start again could go on in vain.
    /// </summary>
    internal static string Since { get; } = "It is not seen to be older than this machine's last start, so what it named may still run. Once the machine has restarted it is read as holding nothing"
        + (OperatingSystem.IsMacOS() ? "." : "; on Windows, and in its WSL, by Restart: to shut down and start again with fast start-up on, to sleep or to hibernate is no start.");

    private static string Untold(string why) => $"Whether what it named has ended is not told: {why.TrimEnd().TrimEnd('.')}.";

    /// <summary>When every process that could have written <paramref name="path"/> before had ended; or why that is not told.</summary>
    private static (DateTime? At, string? Why) StartOf(IFileSystem fileSystem, string path)
    {
        var opened = fileSystem.OpensAt(Path.GetFullPath(path)) ?? path;

        if (OperatingSystem.IsLinux() && WindowsDriveMounts.Table(fileSystem) is var mounts && WslKernel.Says(PlatformId.Linux, fileSystem, mounts))
        {
            return InADistribution(opened, mounts, OnADiskOfThisMachine, WindowsStart);
        }

        if (!OnADiskOfThisMachine(opened))
        {
            return (null, NoDisk);
        }

        if (OperatingSystem.IsWindows())
        {
            var told = WindowsStart();

            return told.NoneBeforeUtc is null ? (null, told.Why) : (told.NoneBeforeUtc, null);
        }

        return MachineBoot.StartedUtc() is { } started ? (started, null) : (null, "this system does not say when it started");
    }

    /// <summary>
    /// The start that ended whoever wrote <paramref name="opened"/>, a file of a WSL distribution, before: Windows', for one on the distribution's own disk
    /// and for one on a disk of Windows' own; or why it is not told. Windows is asked only of a file on one of the two.
    /// </summary>
    /// <param name="opened">The file, no link on its way.</param>
    /// <param name="mounts">What is mounted here; null where that could not be read.</param>
    /// <param name="onOwnDisk">Whether a path of the distribution's own lies on a disk.</param>
    /// <param name="windows">Asks Windows.</param>
    internal static (DateTime? At, string? Why) InADistribution(string opened, WindowsMountTable? mounts, Func<string, bool> onOwnDisk, Func<WindowsStartTold> windows)
    {
        if (mounts is null)
        {
            return (null, $"'{WindowsDriveMounts.MountsFile}' could not be read, so where it lies cannot be told");
        }

        var there = mounts.OnWindows(opened);

        if (there is { Place: null })
        {
            return (null, there.Why);
        }

        if (there is null ? !onOwnDisk(opened) : !PlatformPaths.NamesADrive(there.Place!))
        {
            return (null, NoDisk);
        }

        var told = windows();

        return told.NoneBeforeUtc is not { } started ? (null, $"Windows, whose start ends the processes of both systems, could not be asked when it was: {told.Why}")
            : there is not null && !told.FixedDrives.Contains(there.Place![0], StringComparison.OrdinalIgnoreCase) ? (null, NoDisk)
            : (started, null);
    }

    private const string NoDisk = "it lies on no disk of this machine's own, so another machine may have written it";

    /// <summary>What the operation's asker says of Windows' start, waited for until the operation's own stop: no caller of a read hands one here.</summary>
    private static WindowsStartTold WindowsStart()
        => Teller.Value?.Windows is { } ask ? ask(FileHolds.StopOf(CancellationToken.None)).GetAwaiter().GetResult() : NobodyAsks;

    /// <summary>What is told of Windows' start where nothing here can ask it.</summary>
    internal static WindowsStartTold NobodyAsks { get; } = WindowsStartTold.Not("nothing here asks it");

    /// <summary>Whether <paramref name="path"/>, where no link of its way leads on, lies on a disk of this machine's own, as its system says; not told where the system does not say.</summary>
    private static bool OnADiskOfThisMachine(string path)
    {
        var whole = Path.GetFullPath(path);

        return OperatingSystem.IsWindows()
            ? PlatformPaths.NamesADrive(whole) && new DriveInfo(whole[..1]).DriveType is DriveType.Fixed
            : new DriveInfo(whole).DriveType is DriveType.Fixed;
    }

    /// <summary>One operation's teller: a record is told once, however often it is read.</summary>
    private sealed class Telling(Action<string> tell, Func<CancellationToken, Task<WindowsStartTold>>? windows, Telling? before) : IDisposable
    {
        /// <summary>Asks Windows when it started; null where nobody can.</summary>
        public Func<CancellationToken, Task<WindowsStartTold>>? Windows { get; } = windows;

        private readonly HashSet<string> _told = new(StringComparer.Ordinal);

        public void Say(string path, bool empty)
        {
            lock (_told)
            {
                if (!_told.Add(Path.GetFullPath(path)))
                {
                    return;
                }
            }

            tell(Said(path, empty));
        }

        public void Dispose() => Teller.Value = before;
    }
}
