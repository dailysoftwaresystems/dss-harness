using System.Runtime.InteropServices;
using DssHarness.Core.Results;

namespace DssHarness.Core.Platform;

/// <inheritdoc cref="IHostPlatform"/>
public sealed class HostPlatform : IHostPlatform
{
    /// <summary>Windows refuses most paths beyond this length.</summary>
    public const int WindowsMaxPath = 260;

    public HostPlatform()
        : this(ReadAccountHome)
    {
    }

    /// <summary>This machine, the home the system keeps for its account read by <paramref name="readAccountHome"/>: the system's own call, or a test's in its place.</summary>
    /// <param name="readAccountHome">Reads the account's home, once, when it is first asked for.</param>
    internal HostPlatform(Func<string?> readAccountHome)
    {
        ArgumentNullException.ThrowIfNull(readAccountHome);

        Current = ResolveCurrent();
        _accountHome = new(() => AccountHomeOf(readAccountHome));
    }

    public PlatformId Current { get; }

    public string PlatformKey => Current switch
    {
        PlatformId.Windows => PlatformNames.Windows,
        PlatformId.Linux => PlatformNames.Linux,
        PlatformId.MacOs => PlatformNames.MacOs,
        _ => throw new InvalidOperationException($"Unmapped platform '{Current}'."),
    };

    public string Processor { get; } = PlatformNames.ForArchitecture(RuntimeInformation.OSArchitecture);

    public string HomeDirectory => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <inheritdoc />
    public string? AccountHome => _accountHome.Value;

    private readonly Lazy<string?> _accountHome;

    /// <inheritdoc />
    /// <remarks>The runtime asks <c>SHGetKnownFolderPath</c> for <c>FOLDERID_RoamingAppData</c>, never the variable.</remarks>
    public string? RoamingApplicationData
        => Current == PlatformId.Windows
            && Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify) is { Length: > 0 } folder
                ? folder
                : null;

    /// <inheritdoc />
    public WindowsRegistryValue? RegistryValue(RegistryRoot root, string key, string name)
        => OperatingSystem.IsWindows() ? WindowsRegistry.Read(root, key, name) : null;

    /// <inheritdoc />
    public AnsiCodePage? AnsiCodePage => OperatingSystem.IsWindows() ? WindowsAnsiCodePage.Instance : null;

    /// <inheritdoc />
    public bool IsPrivilegedProcess => Environment.IsPrivilegedProcess;

    /// <inheritdoc />
    public StringComparison PathComparison => FileSystem.PathCase.Compared;

    public int? MaxPathLength => Current == PlatformId.Windows ? WindowsMaxPath : null;

    public MachineIdentity MachineId => _machineId ??= ReadMachineId();

    /// <inheritdoc />
    public MachineNames OwnNames => MachineNames.OfThisMachine();

    private MachineIdentity? _machineId;

    /// <summary>
    /// The files a Linux system keeps its <c>machine-id</c> in, in the order they are read: systemd's first, then D-Bus's,
    /// which a system without systemd keeps - the first there that holds one is the system's identifier. The one list of
    /// them, read here of this system (<see cref="ReadMachineId"/>) and of a WSL distribution through <c>wsl.exe</c>
    /// (<see cref="Hosts.WslHost"/>), so both read a system as the harness there does.
    /// </summary>
    internal static readonly IReadOnlyList<string> LinuxMachineIdFiles = ["/etc/machine-id", "/var/lib/dbus/machine-id"];

    /// <summary>Why a Linux system none of whose <see cref="LinuxMachineIdFiles"/> holds a <c>machine-id</c> is told by its name.</summary>
    internal static string NoLinuxMachineId => $"neither {string.Join(" nor ", LinuxMachineIdFiles)} holds one";

    /// <summary>The identifier this machine's system keeps for it; where it gives none, the machine's name and why.</summary>
    private static MachineIdentity ReadMachineId()
    {
        string byName;

        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var cryptography = Microsoft.Win32.RegistryKey
                    .OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
                    .OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");

                if ((cryptography?.GetValue("MachineGuid") as string)?.Trim() is { Length: > 0 } guid)
                {
                    return new(guid, null);
                }

                byName = @"the registry holds no MachineGuid under HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography";
            }
            else if (OperatingSystem.IsMacOS())
            {
                var uuid = new byte[16];
                var wait = new Timespec { Seconds = 5 };

                if (GetHostUuid(uuid, ref wait) == 0)
                {
                    return new(Convert.ToHexString(uuid), null);
                }

                byName = $"gethostuuid failed with error {Marshal.GetLastPInvokeError()}";
            }
            else
            {
                if (LinuxMachineIdFiles.Where(File.Exists).Select(path => File.ReadAllText(path).Trim()).FirstOrDefault(id => id.Length > 0) is { } id)
                {
                    return new(id, null);
                }

                byName = NoLinuxMachineId;
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is System.Security.SecurityException or DllNotFoundException or EntryPointNotFoundException)
        {
            byName = ex.Message.TrimEnd('.');
        }

        return new(Environment.MachineName, byName);
    }

    /// <summary>
    /// The account's home <paramref name="read"/> gives; none where the system's call cannot be made - a native library or
    /// an entry point the runtime does not carry, as <see cref="ReadMachineId"/> beside it takes them - for such a machine
    /// is one the system keeps no home for here: an isolation alone answers it, refusing under "required"
    /// (<c>AgentIsolation.AccountUnnamed</c>), and no other command that builds the records fails on it, nor on a failure
    /// kept and thrown again at every ask.
    /// </summary>
    /// <param name="read">The system's own read of the account's home.</param>
    internal static string? AccountHomeOf(Func<string?> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// The home the system keeps for the account this process runs as: on Windows the profile folder, which .NET asks
    /// <c>SHGetKnownFolderPath</c> for by <c>FOLDERID_Profile</c> - the very call <see cref="HomeDirectory"/> makes, so on
    /// Windows the account's home and the process's are one; elsewhere the passwd entry's of the process's effective user
    /// (<see cref="PasswdHomeOf"/>), where .NET's own home reads <c>HOME</c> first - and only where it stands
    /// (<see cref="Standing"/>).
    /// </summary>
    private static string? ReadAccountHome()
    {
        if (OperatingSystem.IsWindows())
        {
            return Standing(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify));
        }

        return Standing(PasswdHomeOf(GetEffectiveUserId()));
    }

    /// <summary>
    /// The home <paramref name="named"/>, where it is a directory that stands; <see langword="null"/> where none is named, or
    /// the one named is not there - an account made with no home, one whose home was removed or is not mounted - so nothing
    /// is kept below a home that is not there, nor the home made by the tool: such an account is one the system keeps no
    /// home for.
    /// </summary>
    /// <param name="named">The home the system names; null or empty where it names none.</param>
    internal static string? Standing(string? named) => named is { Length: > 0 } && Directory.Exists(named) ? named : null;

    /// <summary>
    /// The home the passwd entry of the account <paramref name="account"/> names, as <c>getpwuid_r</c> reads it from the
    /// system's database, never from the environment; <see langword="null"/> where the system keeps no entry for the
    /// account, names no home in it, or would not read it. The buffer it is read into grows until the entry fits.
    /// </summary>
    /// <param name="account">The account's user id.</param>
    internal static string? PasswdHomeOf(uint account)
    {
        for (var length = 1024; ; length *= 2)
        {
            var buffer = Marshal.AllocHGlobal(length);

            try
            {
                var error = GetPasswdEntry(account, out var entry, buffer, length);

                if (error == UnixErrors.TooShort)
                {
                    continue;
                }

                return error == 0 && entry.HomeDirectory != IntPtr.Zero && Marshal.PtrToStringUTF8(entry.HomeDirectory) is { Length: > 0 } home
                    ? home
                    : null;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    /// <summary>
    /// System.Native's <c>Passwd</c>, as <c>pal_uid.h</c> of the runtime lays it out alike on every Unix (the runtime's
    /// managed <c>Interop.Sys.Passwd</c>): each text the address of where the entry keeps it, in the buffer it was read into.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PasswdEntry
    {
        public IntPtr Name;
        public IntPtr Password;
        public uint UserId;
        public uint GroupId;
        public IntPtr UserInfo;
        public IntPtr HomeDirectory;
        public IntPtr Shell;
    }

    /// <summary>
    /// SystemNative_GetPwUidR: <c>getpwuid_r</c> of <paramref name="account"/> into <paramref name="entry"/>, its texts
    /// kept in <paramref name="buffer"/>, its EINTR retried - 0 with the entry, -1 where the system keeps none, else the
    /// system's error number (<see cref="UnixErrors.TooShort"/> where the buffer is too short).
    /// </summary>
    [DllImport("libSystem.Native", EntryPoint = "SystemNative_GetPwUidR", SetLastError = false)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int GetPasswdEntry(uint account, out PasswdEntry entry, IntPtr buffer, int length);

    /// <summary>SystemNative_GetEUid: <c>geteuid</c>, the effective user id this process runs as.</summary>
    [DllImport("libSystem.Native", EntryPoint = "SystemNative_GetEUid", SetLastError = false)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern uint GetEffectiveUserId();

    [StructLayout(LayoutKind.Sequential)]
    private struct Timespec
    {
        public nint Seconds;
        public nint Nanoseconds;
    }

    [DllImport("libc", EntryPoint = "gethostuuid", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int GetHostUuid(byte[] uuid, ref Timespec wait);

    private static PlatformId ResolveCurrent()
    {
        if (OperatingSystem.IsWindows())
        {
            return PlatformId.Windows;
        }

        if (OperatingSystem.IsMacOS())
        {
            return PlatformId.MacOs;
        }

        if (OperatingSystem.IsLinux())
        {
            return PlatformId.Linux;
        }

        throw new PlatformNotSupportedException(
            "DssHarness supports Windows, Linux and macOS only.");
    }
}
