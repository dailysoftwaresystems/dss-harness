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
}
