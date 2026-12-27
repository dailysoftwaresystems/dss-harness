using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>How a file's name as Windows keeps it, its device first, is told as a path.</summary>
public sealed class WindowsDevicesTests
{
    /// <summary>
    /// A name is told by the letter its device is linked to - the volume's own before a letter defined onto a folder of it,
    /// and never by a device whose name only begins alike -, by the place the volume is mounted at where it has no letter,
    /// by the volume's own name where it is mounted nowhere, and by the share's path where it is a share's file. A device
    /// with no place here, a letter <c>subst</c> put over a directory, or a name that is no device's, tells none.
    /// </summary>
    [Theory]
    [InlineData(@"\Device\HarddiskVolume3\tools\a.exe", @"C:\tools\a.exe")]
    [InlineData(@"\device\harddiskvolume3\Users\u\a.exe", @"C:\Users\u\a.exe")]
    [InlineData(@"\Device\HarddiskVolume30\a.exe", @"D:\a.exe")]
    [InlineData(@"\Device\VendorDisk\Volume0\bin\a.exe", @"W:\bin\a.exe")]
    [InlineData(@"\Device\HarddiskVolume7\x\a.exe", @"C:\mounts\data\x\a.exe")]
    [InlineData(@"\Device\HarddiskVolume8\a.exe", @"\\?\Volume{0}\a.exe")]
    [InlineData(@"\Device\Mup\machine.invalid\share\bin\a.exe", @"\\machine.invalid\share\bin\a.exe")]
    [InlineData(@"\Device\Mup\;LanmanRedirector\;Z:0\machine.invalid\share\a.exe", @"\\machine.invalid\share\a.exe")]
    [InlineData(@"\Device\HarddiskVolume9\a.exe", null)]
    [InlineData(@"\Device\HarddiskVolume3", null)]
    [InlineData(@"\Device\Mup\machine.invalid\share", null)]
    [InlineData(@"C:\tools\a.exe", null)]
    [InlineData("", null)]
    public void AFilesOwnName_IsToldAsItsPath(string name, string? path)
    {
        var letters = new WindowsDouble
        {
            Devices =
            {
                ["B:"] = @"\Device\HarddiskVolume3\Users",
                ["C:"] = @"\Device\HarddiskVolume3",
                ["D:"] = @"\Device\HarddiskVolume30",
                ["S:"] = @"\??\C:\work",
                ["W:"] = @"\Device\VendorDisk\Volume0",
                ["X:"] = null,
            },
        };

        var devices = new WindowsDevices(
            letters,
            () => letters.Devices.Keys,
            () => [(@"\Device\HarddiskVolume7", @"C:\mounts\data\"), (@"\Device\HarddiskVolume8", @"\\?\Volume{0}\")]);

        Assert.Equal(path, devices.PathOf(name));
    }

    /// <summary>The volumes are asked once, and only for a device no letter is linked to; the letters once for every name.</summary>
    [Fact]
    public void TheVolumesAreAskedOnce_AndOnlyWhereNoLetterTells()
    {
        var asked = new List<string>();
        var letters = new WindowsDouble { Devices = { ["C:"] = @"\Device\HarddiskVolume3" } };

        var devices = new WindowsDevices(
            letters,
            () =>
            {
                asked.Add("letters");
                return letters.Devices.Keys;
            },
            () =>
            {
                asked.Add("volumes");
                return [];
            });

        Assert.Equal((@"C:\a.exe", @"C:\b.exe"), (devices.PathOf(@"\Device\HarddiskVolume3\a.exe"), devices.PathOf(@"\Device\HarddiskVolume3\b.exe")));
        Assert.Equal(["letters"], asked);
        Assert.Equal((null, null), (devices.PathOf(@"\Device\HarddiskVolume4\a.exe"), devices.PathOf(@"\Device\HarddiskVolume5\a.exe")));
        Assert.Equal(["letters", "volumes"], asked);
    }

    /// <summary>
    /// This Windows machine's own list of volumes holds the one the system is on, by the device its letter is linked to, at
    /// that letter's root.
    /// </summary>
    [Fact]
    public void ThisMachinesVolumes_HoldTheSystemsOwn_AtItsLetter()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows' own volumes.");

        var letter = Environment.SystemDirectory[..2];
        var device = new WindowsPlaces().DosDevice(letter);

        Assert.Equal(letter + @"\", Assert.Single(WindowsPlaces.Volumes(), volume => volume.Device == device).Place, ignoreCase: true);
    }
}
