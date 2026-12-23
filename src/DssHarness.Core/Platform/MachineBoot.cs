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
