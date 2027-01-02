using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>When a record of holds a power cut left as zeros is read as holding nothing in a WSL distribution, and what is said where it is not (<see cref="PowerCuts"/>).</summary>
public sealed class PowerCutsTests
{
    private const string Mounted = "25 1 8:32 / / rw,relatime - ext4 /dev/sdc rw\n"
        + "50 25 0:50 / /mnt/c rw,noatime - 9p C:\\134 rw,aname=drvfs;path=C:\\;uid=1000\n"
        + "51 25 0:51 / /mnt/z rw,noatime - 9p Z:\\134 rw,aname=drvfs;path=Z:\\;uid=1000\n";

    private static readonly DateTime Began = new(2026, 12, 28, 8, 0, 0, DateTimeKind.Utc);

    /// <summary>Windows as a row of a record of zeros has it answer, on Windows and in a distribution: started in 2025, every drive its own.</summary>
    internal static Task<WindowsStartTold> WindowsStarted(CancellationToken cancellationToken)
        => Task.FromResult(new WindowsStartTold(new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "ABCDEFGHIJKLMNOPQRSTUVWXYZ", null));

    /// <summary>
    /// In a WSL distribution Windows' start is what ended whoever wrote a record, on the distribution's own disk and on a fixed drive of
    /// Windows' alike. It tells nothing of one on a drive mapped to a share, or on no disk, of which Windows is not even asked where the
    /// distribution can tell. Red where a mapped drive is taken for a disk: a record a live run of another machine keeps would be dropped.
    /// </summary>
    [Theory]
    [InlineData("/home/u/repo/lock.json", true)]
    [InlineData("/mnt/c/repo/lock.json", true)]
    [InlineData("/mnt/z/repo/lock.json", false)]
    [InlineData("/net/repo/lock.json", false, 0)]
    public void WindowsStart_JudgesForADistribution_OnTheDisksOfTheMachineAlone(string file, bool told, int asks = 1)
    {
        var asked = 0;

        var (at, why) = PowerCuts.InADistribution(
            file,
            WindowsMountTable.Read(Mounted),
            path => path.StartsWith("/home/", StringComparison.Ordinal),
            () =>
            {
                asked++;
                return new WindowsStartTold(Began, "CD", null);
            });

        Assert.Equal(told ? (Began, null) : ((DateTime?)null, "it lies on no disk of this machine's own, so another machine may have written it"), (at, why));
        Assert.Equal(asks, asked);
    }

    /// <summary>Windows that could not be asked judges nothing, and the reason is carried on; so does a table of mounts that could not be read, of which nothing is asked.</summary>
    [Fact]
    public void AWindowsThatDoesNotAnswer_JudgesNothing_SayingWhy()
    {
        Assert.Equal(
            ((DateTime?)null, "Windows, whose start ends the processes of both systems, could not be asked when it was: interop is off"),
            PowerCuts.InADistribution("/home/u/lock.json", WindowsMountTable.Read(Mounted), _ => true, () => WindowsStartTold.Not("interop is off")));
        Assert.Equal(
            ((DateTime?)null, "'/proc/self/mountinfo' could not be read, so where it lies cannot be told"),
            PowerCuts.InADistribution("/home/u/lock.json", null, _ => true, () => throw new InvalidOperationException("asked")));
    }

    /// <summary>
    /// A lock of zeros on Windows and in a WSL distribution, Windows asked in earnest: refused while nobody asks it, saying so; taken where it is asked and
    /// started since the lock was written, told once; and refused where the lock is newer, saying what a start is. Red where the start is worked out from this system's clock and run, which nobody need ask.
    /// </summary>
    [Fact]
    public async Task ALockOfZeros_HoldsNothing_OnceWindowsSaysItStartedSince()
    {
        // On the disk the suite was built on: a temporary directory a system keeps in its memory is no disk a cut leaves zeros on.
        using var temp = new TempDirectory(AppContext.BaseDirectory, "power-cut-");
        var factory = new HarnessFactory();
        Assert.SkipUnless(OperatingSystem.IsWindows() || (OperatingSystem.IsLinux() && WslKernel.Says(PlatformId.Linux, factory.FileSystem)), "Only Windows and a WSL distribution ask Windows; the rule is held on every system above.");
        var windows = new WindowsHost(factory.ProcessRunner);
        var start = await windows.StartAsync(TestContext.Current.CancellationToken);
        WindowsHostTests.SkipWhereItsLogLacksIt(start);
        Assert.Null(start.Why);

        var path = temp.WriteFile("lock.json", new string('\0', 64));
        File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        Assert.Contains("Whether what it named has ended is not told: ", Refused(), StringComparison.Ordinal);

        var told = new List<string>();

        using (PowerCuts.TellingTo(told.Add, windows.StartAsync))
        {
            Assert.Null(Read());
            Assert.Null(Read());
            Assert.Equal([PowerCuts.Said(path)], told);

            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            Assert.Contains(PowerCuts.Since, Refused(), StringComparison.Ordinal);
        }

        List<string>? Read() => MachineWideFile.ReadHolds<List<string>>(factory.FileSystem, path, why => $"It could not be read: {why.Message}.", "Remove it.");

        string Refused() => Assert.Throws<HarnessException>(Read).Message;
    }
}
