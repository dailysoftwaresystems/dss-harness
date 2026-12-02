using DssHarness.Core.Execution;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>An isolation held for the phases a flow starts, and one refused because a place of its own is on a device the tool cannot tell.</summary>
public sealed class PhaseIsolationTests
{
    /// <summary>
    /// The isolation is not held where a place of its own - a tree, a root it lets work write, a place the child reads as it
    /// stands, its temporary directory - stands by a drive letter whose device is neither a disk of this machine's as Windows
    /// names one nor a share's: while isolation is held a path by that letter would be hidden, so the tool could not work over
    /// what is its own there. Refused by name, the device and the place, before any work is held; a disk's is held, a mapped
    /// share is held, and a place spelled by the share's own name is not asked. The devices are a double's: no test maps a drive.
    /// </summary>
    [Fact]
    public void AnIsolation_IsNotHeld_WhereAPlaceOfItsOwnIsOnADeviceTheToolCannotTell()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows links a drive letter to a device; see SpeltPathTests.ADriveLetter_IsAnotherMachines_UnlessItsDeviceIsADisks.");

        string? Device(string letter)
            => letter.Equals("W:", StringComparison.OrdinalIgnoreCase) ? @"\Device\VendorDisk\Volume0"
                : letter.Equals("Z:", StringComparison.OrdinalIgnoreCase) ? @"\Device\LanmanRedirector\;Z:0\machine.invalid\share"
                : @"\Device\HarddiskVolume3";

        var refused = Assert.Throws<IsolationNotHeldException>(() => PhaseIsolation.Enter(Isolation([new(@"W:\tree", Directory: true, Writable: true)], [], null), Device));

        Assert.Equal((@"W:\tree", "W:", @"\Device\VendorDisk\Volume0"), (refused.Place, refused.Letter, refused.Device));
        Assert.Contains(@"'W:\tree' is on drive W:, whose device is '\Device\VendorDisk\Volume0'", refused.Message, StringComparison.Ordinal);
        Assert.Null(PhaseIsolation.Current);

        // A disk's is held, a mapped share's is held, and a place by the share's own name is not asked about a letter at all.
        using (PhaseIsolation.Enter(Isolation([new(@"C:\tree", Directory: true, Writable: true)], [], null), Device))
        {
            Assert.NotNull(PhaseIsolation.Current);
        }

        using (PhaseIsolation.Enter(Isolation([new(@"Z:\tree", Directory: true, Writable: true)], [], null), Device))
        {
            Assert.NotNull(PhaseIsolation.Current);
        }

        using (PhaseIsolation.Enter(Isolation([], [@"\\machine.invalid\share\tree"], null), Device))
        {
            Assert.NotNull(PhaseIsolation.Current);
        }

        // A temporary directory and a place the child reads are the isolation's own as well.
        Assert.Throws<IsolationNotHeldException>(() => PhaseIsolation.Enter(Isolation([], [], @"W:\temp"), Device));
        Assert.Throws<IsolationNotHeldException>(() => PhaseIsolation.Enter(Isolation([], [@"W:\tree\src"], null), Device));
        Assert.Null(PhaseIsolation.Current);
    }

    /// <summary>An isolation of a test's, writing where <paramref name="writes"/> says, reading <paramref name="reads"/> as they stand, with <paramref name="temp"/> as its temporary directory.</summary>
    private static ProcessIsolation Isolation(IReadOnlyList<IsolatedWrite> writes, IReadOnlyList<string> reads, string? temp)
        => new(new PassThroughMechanism(), new IsolationProfile([], writes) { Reads = reads, Temp = temp });
}
