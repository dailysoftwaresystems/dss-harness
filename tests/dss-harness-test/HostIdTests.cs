using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>How a host is named, and read back from its name.</summary>
public sealed class HostIdTests
{
    /// <summary>
    /// A host reads back as the host it was spelled from, which is how a machine dispatching a leg
    /// tells the host it sends it to which host that is.
    /// </summary>
    [Fact]
    public void AHost_ReadsBackAsItIsSpelled()
    {
        foreach (var host in new[] { HostId.Local, HostId.Wsl("Example-Linux"), HostId.Ssh("build-box") })
        {
            Assert.True(HostId.TryParse(host.ToString(), out var read));
            Assert.Equal(host, read);
        }
    }

    /// <summary>
    /// Which hosts reach this machine's files is the kind's alone: this machine and a WSL distribution on it do, a machine
    /// over ssh does not, and a kind this build does not know is refused rather than taken for either.
    /// </summary>
    [Fact]
    public void WhetherAHostReachesThisMachinesFiles_IsItsKinds()
    {
        Assert.Equal(
            [true, true, false],
            new[] { HostKind.Local, HostKind.Wsl, HostKind.Ssh }.Select(kind => kind.ReachesThisMachinesFiles()));

        var unknown = Assert.Throws<ArgumentOutOfRangeException>(() => ((HostKind)99).ReachesThisMachinesFiles());

        Assert.Equal(("kind", (object?)(HostKind)99), (unknown.ParamName, unknown.ActualValue));
    }

    /// <summary>
    /// What a host is handed of this machine's places is its kind's: every spelling, as it is, for this machine itself, and
    /// none for a host over ssh; a WSL distribution, which reaches them through its mounts, is handed where its mounts reach
    /// them, as this machine judged it, and a place in its own files - by either name Windows serves them under - as it names
    /// that place: <c>\\wsl$\Ubuntu\home\u\.ssh</c> as <c>/home/u/.ssh</c>. A place in another's files it reaches only
    /// through a mount of that share, which its mounts say. Each once, in order.
    /// </summary>
    [Fact]
    public void WhatAHostIsHandedOfThisMachinesPlaces_IsItsKinds_AndADistributionsOwnFilesAsItNamesThem()
    {
        IsolatedPath[] spelt =
        [
            new(@"C:\Users\u\.ssh", Directory: true),
            new(@"\\wsl$\Ubuntu\home\u\.ssh", Directory: true),
            new(@"\\WSL.LOCALHOST\ubuntu\home\u\.ssh", Directory: true),
            new(@"\\?\UNC\wsl$\Ubuntu\", Directory: true),
            new(@"\\wsl$\Debian\root\.gnupg", Directory: false),
        ];
        IsolatedPath[] mounted = [new("/mnt/c/Users/u/.ssh", Directory: true), new("/home/u/.ssh", Directory: true)];

        Assert.Equal(spelt, HostId.Local.HandedTo(spelt, mounted));
        Assert.Empty(HostId.Ssh("build-box").HandedTo(spelt, mounted));
        Assert.Equal(
            [new IsolatedPath("/home/u/.ssh", Directory: true), new IsolatedPath("/", Directory: true), mounted[0]],
            HostId.Wsl("Ubuntu").HandedTo(spelt, mounted));
        Assert.Equal([new IsolatedPath("/root/.gnupg", Directory: false)], HostId.Wsl("Debian").HandedTo(spelt, []));
    }

    /// <summary>
    /// Two ids for one host are one host however they are compared, ignoring case as configuration
    /// keys do, and ids for different hosts are not.
    /// </summary>
    [Fact]
    public void TwoIdsForOneHost_AreOneHost_ByOperatorAsByEquals()
    {
        var one = HostId.Wsl("Example-Linux");
        var again = HostId.Wsl("example-linux");
        HostId? none = null;

        Assert.True(one == again);
        Assert.False(one != again);
        Assert.True(one.Equals(again));
        Assert.False(one == HostId.Ssh("Example-Linux"));
        Assert.True(one != HostId.Local);
        Assert.False(one == none);
        Assert.True(none == null);
    }

    /// <summary>What names no host in the one spelling hosts have is no host, never a guess at one.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ssh")]
    [InlineData("local build-box")]
    [InlineData("ftp build-box")]
    [InlineData("SSH build-box")]
    public void WhatNamesNoHost_IsNoHost(string? text)
    {
        Assert.False(HostId.TryParse(text, out var host));
        Assert.Null(host);
    }
}
