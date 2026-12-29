using System.Runtime.InteropServices;
using System.Text;
using DssHarness.Core.Results;

namespace DssHarness.Core.Platform;

/// <summary>Which boot this machine is on, where the system says it.</summary>
public interface IMachineBoot
{
    /// <summary>
    /// The id of the boot this machine is on: one value for as long as it runs, another once it has started again; or
    /// <see langword="null"/> where the system gives none.
    /// </summary>
    string? Current { get; }
}

/// <inheritdoc cref="IMachineBoot"/>
/// <remarks>
/// The one reading of a machine's boot. Only what the system itself gives a boot is read, never a time worked out from a
/// clock that may be set: Linux's boot id (<see cref="ProcStat.BootIdPath"/>), macOS's boot session
/// (<c>kern.bootsessionuuid</c>), and Windows' boot count - the <c>BootId</c> it keeps under <see cref="WindowsBootKey"/>,
/// raised at each boot - so a restart is told apart from a process ended some other way on each, by the same reading.
/// Where the system says none, nothing is: a restart there is not told.
/// </remarks>
/// <param name="platform">Which system this is.</param>
public sealed class MachineBoot(IHostPlatform platform) : IMachineBoot
{
    /// <summary>Where Windows keeps its boot count, under <c>HKEY_LOCAL_MACHINE</c>.</summary>
    public const string WindowsBootKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters";

    /// <summary>The value of <see cref="WindowsBootKey"/> that holds the boot count.</summary>
    public const string WindowsBootValue = "BootId";

    private readonly Lazy<string?> _current = new(() => Read(platform));

    /// <inheritdoc/>
    public string? Current => _current.Value;

    /// <summary>
    /// Linux's id of the boot this machine is on, as the kernel serves it; empty where it serves none: what a process's stamp
    /// carries (<see cref="Execution.ProcessIdentity"/>), read here alone.
    /// </summary>
    /// <exception cref="IOException">The id could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The id could not be read.</exception>
    internal static string LinuxBootId() => File.Exists(ProcStat.BootIdPath) ? File.ReadAllText(ProcStat.BootIdPath).Trim() : string.Empty;

    /// <summary>
    /// When this machine last started, by its clock now, so a file's date is held against it; <see langword="null"/> where the
    /// system does not say. Windows counts the time since, a sleep's too, and a start that takes its kernel up from the disk
    /// is none; Linux and macOS keep the instant, and move it as their clock is set.
    /// </summary>
    internal static DateTime? StartedUtc()
    {
        try
        {
            return OperatingSystem.IsWindows() ? DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64)
                : OperatingSystem.IsLinux() ? LinuxStarted(File.ReadAllText("/proc/stat"))
                : OperatingSystem.IsMacOS() ? MacStarted()
                : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>The instant <c>/proc/stat</c> says Linux started, the seconds its <c>btime</c> line holds.</summary>
    /// <param name="stat">What the file holds.</param>
    internal static DateTime? LinuxStarted(string stat)
        => stat.Split('\n').FirstOrDefault(line => line.StartsWith("btime ", StringComparison.Ordinal)) is { } line
            && long.TryParse(line.AsSpan("btime ".Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var seconds)
            ? DateTime.UnixEpoch.AddSeconds(seconds)
            : null;

    /// <summary>The instant macOS keeps of its start, the seconds of <c>kern.boottime</c>.</summary>
    private static DateTime? MacStarted()
    {
        var buffer = new byte[16];
        nint length = buffer.Length;

        return SysctlByName("kern.boottime", buffer, ref length, IntPtr.Zero, 0) == 0 && length == buffer.Length && BitConverter.ToInt64(buffer) is > 0 and var seconds
            ? DateTime.UnixEpoch.AddSeconds(seconds)
            : null;
    }

    private static string? Read(IHostPlatform platform)
    {
        try
        {
            return platform.Current switch
            {
                PlatformId.Linux => LinuxBootId() is { Length: > 0 } id ? id : null,
                PlatformId.MacOs => BootSession(),
                PlatformId.Windows => BootCount(),
                _ => null,
            };
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is System.Security.SecurityException or DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Windows' count of its boots, raised at each boot: one value for as long as this one lasts.</summary>
    private static string? BootCount()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var key = Microsoft.Win32.RegistryKey
            .OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
            .OpenSubKey(WindowsBootKey);

        return key?.GetValue(WindowsBootValue) is int count ? count.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    /// <summary>macOS's id of the boot session, which a restart makes anew.</summary>
    private static string? BootSession()
    {
        var buffer = new byte[64];
        nint length = buffer.Length;

        return SysctlByName("kern.bootsessionuuid", buffer, ref length, IntPtr.Zero, 0) == 0 && length > 1
            ? Encoding.ASCII.GetString(buffer, 0, (int)length).TrimEnd('\0').Trim() is { Length: > 0 } id ? id : null
            : null;
    }

    [DllImport("libc", EntryPoint = "sysctlbyname", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int SysctlByName([MarshalAs(UnmanagedType.LPUTF8Str)] string name, byte[] value, ref nint length, IntPtr newValue, nint newLength);
}
