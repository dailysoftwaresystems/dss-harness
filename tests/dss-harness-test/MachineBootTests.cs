using System.Globalization;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// Which boot a machine is on, read the same way on every system this tool runs on: what tells a host restarted under a
/// held run - whose leg's build directory is then cleared before the run starts again - from one whose keeper alone was
/// stopped, a Windows host among them.
/// </summary>
public sealed class MachineBootTests
{
    /// <summary>
    /// This machine's boot is what its system keeps for the boot it is on - Windows' boot count, Linux's boot id, and on
    /// macOS its boot session - and reads the same each time it is read.
    /// </summary>
    [Fact]
    public void ThisMachinesBoot_IsWhatItsSystemKeepsForTheBootItIsOn()
    {
        var boot = new MachineBoot(new HostPlatform()).Current;

        Assert.NotNull(boot);
        Assert.Equal(boot, new MachineBoot(new HostPlatform()).Current);

        if (OperatingSystem.IsWindows())
        {
            using var key = Microsoft.Win32.RegistryKey
                .OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
                .OpenSubKey(MachineBoot.WindowsBootKey);

            Assert.Equal(Assert.IsType<int>(key?.GetValue(MachineBoot.WindowsBootValue)).ToString(CultureInfo.InvariantCulture), boot);
        }
        else if (OperatingSystem.IsLinux())
        {
            Assert.Equal(File.ReadAllText(ProcStat.BootIdPath).Trim(), boot);
        }
    }

    /// <summary>
    /// When this machine started is told on Linux and macOS - Windows' own start by what it wrote down (<see cref="WindowsHostTests"/>) -, before this process began and the same at each
    /// read to the second or so its clock is counted in; and Linux's own line says none where it is not there or holds no number.
    /// </summary>
    [Fact]
    public void ThisMachinesStart_IsToldAsAnInstantBeforeThisProcess()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Null(MachineBoot.StartedUtc());
        }
        else
        {
            var started = Assert.NotNull(MachineBoot.StartedUtc());

            Assert.InRange(started, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc), System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime());
            Assert.InRange((MachineBoot.StartedUtc()!.Value - started).Duration(), TimeSpan.Zero, TimeSpan.FromSeconds(2));
        }

        Assert.Equal(DateTime.UnixEpoch.AddSeconds(1_766_962_000), MachineBoot.LinuxStarted("cpu  1 2 3\nbtime 1766962000\nprocesses 7\n"));
        Assert.Null(MachineBoot.LinuxStarted("cpu  1 2 3\nprocesses 7\n"));
        Assert.Null(MachineBoot.LinuxStarted("btime soon\n"));
    }
}
