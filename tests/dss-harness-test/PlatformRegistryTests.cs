using System.Runtime.Versioning;
using System.Security.Principal;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// The registry as the build tool reads it in a property function: what a project's evaluation reads of it keys the listing
/// of its item types, so a value, none and a value that cannot be read must each be told apart - never one taken for another.
/// </summary>
public sealed class PlatformRegistryTests
{
    /// <summary>
    /// On Windows a value every Windows holds is read as it is there - a list of texts each after a <c>;</c>, as the build
    /// tool writes one - a name none holds is read as none, and a hive or a view the registry does not hold - where the build
    /// tool's evaluation fails - cannot be read, saying which. Off Windows nothing is there:
    /// <see cref="ARegistryReadOffWindows_FindsNothingThere"/>.
    /// </summary>
    [Fact]
    public void ARegistryReadOnWindows_FindsAValue_None_OrWhyItCannotBeRead()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has a registry.");

        const string Key = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";

        var product = PlatformRegistry.Value(string.Empty, Key, "ProductName");
        var groups = PlatformRegistry.Value(string.Empty, @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\ServiceGroupOrder", "List");

        Assert.Equal(RegistryFound.Value, product.Found);
        Assert.StartsWith("Windows", product.Text, StringComparison.Ordinal);
        Assert.Equal(RegistryFound.Value, groups.Found);
        Assert.StartsWith("System Reserved;", groups.Text, StringComparison.Ordinal);
        Assert.Equal(product, PlatformRegistry.Value("RegistryView.Registry64, Default", Key, "ProductName"));
        Assert.Equal(RegistryRead.Absent, PlatformRegistry.Value(string.Empty, Key, $"DssHarness{Guid.NewGuid():N}"));
        Assert.Equal(RegistryRead.Absent, PlatformRegistry.Value(string.Empty, $@"HKEY_CURRENT_USER\Software\DssHarness{Guid.NewGuid():N}", "Name"));
        Assert.Equal(RegistryRead.Unreadable("'HKLM' is no hive of the registry"), PlatformRegistry.Value(string.Empty, @"HKLM\SOFTWARE", "ProductName"));
        Assert.Equal(RegistryRead.Unreadable("'RegistryView.Registry16' is no view of the registry"), PlatformRegistry.Value("RegistryView.Registry16", Key, "ProductName"));
    }

    /// <summary>
    /// A registry value a program reads is made by its two makers alone - one read, its text; one that cannot be read, why -
    /// so it never holds a text beside why it cannot be read: no constructor of its own is open, and neither part is set apart.
    /// </summary>
    [Fact]
    public void ARegistryValue_HoldsATextOrWhyItCannotBeRead_NeverBoth()
    {
        Assert.Equal(("C:\\Tools", null), (WindowsRegistryValue.Of("C:\\Tools").Text, WindowsRegistryValue.Of("C:\\Tools").Unread));
        Assert.Equal((null, "denied"), (WindowsRegistryValue.Unreadable("denied").Text, WindowsRegistryValue.Unreadable("denied").Unread));
        Assert.Empty(typeof(WindowsRegistryValue).GetConstructors());
        Assert.Equal(
            [(nameof(WindowsRegistryValue.Text), false), (nameof(WindowsRegistryValue.Unread), false)],
            new[] { nameof(WindowsRegistryValue.Text), nameof(WindowsRegistryValue.Unread) }.Select(name => (name, typeof(WindowsRegistryValue).GetProperty(name)!.CanWrite)));
    }

    /// <summary>
    /// On Windows a key the process may not open - the local security policy's, which only the system's own account opens -
    /// cannot be read, saying why, as the build tool's evaluation fails there; never none. A program reading its text is told
    /// so alike, never none.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AKeyTheProcessMayNotOpen_CannotBeRead_SayingWhy()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has a registry.");

        using (var identity = WindowsIdentity.GetCurrent())
        {
            Assert.SkipWhen(identity.IsSystem, "The system's own account opens the local security policy's key.");
        }

        Assert.Equal(RegistryRead.Unreadable("Requested registry access is not allowed"), PlatformRegistry.Value(string.Empty, @"HKEY_LOCAL_MACHINE\SECURITY\Policy", "Name"));
        Assert.Equal(WindowsRegistryValue.Unreadable("Requested registry access is not allowed"), new HostPlatform().RegistryValue(RegistryRoot.Machine64, @"SECURITY\Policy", "Name"));
    }

    /// <summary>
    /// On Windows a key whose name the registry refuses - a part longer than it holds - cannot be read, saying why, as the
    /// build tool's evaluation fails there: that one project's reason, never a failure that leaves the reader. A program
    /// reading its text is told it cannot be read alike, by the same opening of a key - never none.
    /// </summary>
    [Fact]
    public void AKeyNameTheRegistryRefuses_CannotBeRead_SayingWhy()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has a registry.");

        var key = @"SOFTWARE\" + new string('a', 300);
        var read = PlatformRegistry.Value(string.Empty, @"HKEY_LOCAL_MACHINE\" + key, "Name");

        Assert.Equal(RegistryFound.Unreadable, read.Found);
        Assert.Contains("255", read.Text, StringComparison.Ordinal);
        Assert.Contains("255", new HostPlatform().RegistryValue(RegistryRoot.Machine64, key, "Name")?.Unread, StringComparison.Ordinal);
    }

    /// <summary>
    /// Off Windows the build tool reads no value of the registry, whatever it is asked: none is there, a hive no registry holds
    /// among them. On Windows each is told: <see cref="ARegistryReadOnWindows_FindsAValue_None_OrWhyItCannotBeRead"/>.
    /// </summary>
    [Fact]
    public void ARegistryReadOffWindows_FindsNothingThere()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has a registry.");

        Assert.Equal(RegistryRead.Absent, PlatformRegistry.Value(string.Empty, @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductName"));
        Assert.Equal(RegistryRead.Absent, PlatformRegistry.Value("RegistryView.Registry16", @"HKLM\SOFTWARE", "ProductName"));
    }

    /// <summary>A value, none and one that cannot be read are each their own, an empty value apart from none.</summary>
    [Fact]
    public void AValue_None_AndOneThatCannotBeRead_AreEachTheirOwn()
    {
        Assert.Equal(new[] { RegistryFound.Value, RegistryFound.Absent, RegistryFound.Unreadable }, new[] { RegistryRead.Of(string.Empty), RegistryRead.Absent, RegistryRead.Unreadable("denied") }.Select(read => read.Found));
        Assert.NotEqual(RegistryRead.Absent, RegistryRead.Of(string.Empty));
        Assert.Equal(("one", "denied"), (RegistryRead.Of("one").Text, RegistryRead.Unreadable("denied").Text));
    }
}
