using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// Which places the user of the Windows machine a WSL distribution runs on keeps credentials in, as the distribution reaches
/// them (<see cref="WindowsUserPlaces"/>): the one list's, read as Windows declares it, by every path a mount reaches one at.
/// </summary>
public sealed class WindowsUserPlacesTests
{
    private const string Root = "25 1 8:32 / / rw,relatime - ext4 /dev/sdc rw\n";
    private const string DriveC = @"50 25 0:50 / /mnt/c rw,noatime - 9p C:\134 rw,aname=drvfs;path=C:\" + "\n";
    private const string DriveD = @"51 25 0:51 / /mnt/d rw,noatime - 9p D:\134 rw,aname=drvfs;path=D:\" + "\n";
    private const string Bound = @"52 25 0:50 /Users/u /home/me/win rw,noatime - 9p C:\134 rw,aname=drvfs;path=C:\" + "\n";

    /// <summary>
    /// The profile that machine names holds the places: each of the list Windows declares there, by each mount that reaches it,
    /// ssh's known_hosts and config still read, gh's in the roaming folder it told wherever that is, what
    /// agentPolicy.hiddenPlaces adds as Windows reads it, and Claude Code's own.
    /// </summary>
    [Fact]
    public async Task TheProfileTheWindowsMachineNames_HoldsTheListsPlaces_ByEveryMountThatReachesThem()
    {
        var config = new HarnessConfig { AgentPolicy = new() { HiddenPlaces = ["~/vault/", @"D:\keys\token", "/srv/key"] } };
        var read = await Places(Root + DriveC + DriveD + Bound, @"C:\Users\u", ["/mnt/c/Users/u"], roaming: @"D:\Roaming").OfAsync(config, Token);
        var places = read.Places.ToDictionary(place => place.Path, StringComparer.Ordinal);

        Assert.Null(read.Untold);
        Assert.All(
            new[] { ".aws", ".azure", ".ssh", ".claude", ".claude.json", ".git-credentials", "vault", "AppData/Roaming/GitHub CLI" },
            name => Assert.Equal((true, true), (places.ContainsKey($"/mnt/c/Users/u/{name}"), places.ContainsKey($"/home/me/win/{name}"))));
        Assert.Equal((true, true, false), (places.ContainsKey("/mnt/d/Roaming/GitHub CLI"), places.ContainsKey("/mnt/d/keys/token"), places.Keys.Any(place => place.EndsWith("srv/key", StringComparison.Ordinal))));
        Assert.Equal(["/mnt/c/Users/u/.ssh/known_hosts", "/mnt/c/Users/u/.ssh/config"], places["/mnt/c/Users/u/.ssh"].Readable);
        Assert.Equal((true, false), (places["/mnt/c/Users/u/.aws"].Directory, places["/mnt/c/Users/u/.claude.json"].Directory));
    }

    /// <summary>
    /// Where that machine names no profile, or one this user may not list or no mount reaches, every profile under Users of
    /// each drive that this user may list is taken, and one they may not is not.
    /// </summary>
    /// <param name="told">The profile it names.</param>
    [Theory]
    [InlineData(null)]
    [InlineData(@"C:\Users\other")]
    [InlineData(@"E:\Users\u")]
    public async Task WhereItNamesNoneThatIsReached_EveryProfileThisUserMayList_IsTaken(string? told)
    {
        var read = await Places(Root + DriveC + DriveD, told, ["/mnt/c/Users/u", "/mnt/c/Users/v"]).OfAsync(new HarnessConfig(), Token);

        Assert.Null(read.Untold);
        Assert.Equal(["/mnt/c/Users/u/.aws", "/mnt/c/Users/v/.aws"], read.Places.Select(place => place.Path).Where(place => place.EndsWith("/.aws", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A table of mounts that could not be read, or a mount of that machine's files that does not say what it mounts, is said,
    /// never taken for none; a system that is no WSL distribution, or mounts nothing of that machine's, has none, and that
    /// machine is not asked.
    /// </summary>
    [Fact]
    public async Task WhatCannotBeTold_IsSaid_AndASystemThatReachesNone_HasNoneAndAsksNothing()
    {
        Assert.StartsWith("what is mounted here could not be read from", (await Places(null, @"C:\Users\u", []).OfAsync(new HarnessConfig(), Token)).Untold, StringComparison.Ordinal);

        var beside = await Places(Root + DriveC + "70 25 0:70 / /mnt/x rw,noatime - virtiofs drvfsX rw\n", @"C:\Users\u", ["/mnt/c/Users/u"]).OfAsync(new HarnessConfig(), Token);

        Assert.Contains("/mnt/x", beside.Untold, StringComparison.Ordinal);
        Assert.Contains("/mnt/c/Users/u/.aws", beside.Places.Select(place => place.Path));

        foreach (var (mounts, system, distribution) in new[] { (Root + DriveC, PlatformId.MacOs, true), (Root + DriveC, PlatformId.Windows, true), (Root, PlatformId.Linux, true), (Root, PlatformId.Linux, false) })
        {
            var windows = new SyncKit.WindowsHostSaying(new WindowsHostTold("windows", null, null) { Profile = @"C:\Users\u" });

            Assert.Same(WindowsUserGround.None, await new WindowsUserPlaces(new Distribution(mounts, [], distribution), new HomedPlatform("home", current: system), windows).OfAsync(new HarnessConfig(), Token));
            Assert.Equal(0, windows.Asked);
        }
    }

    /// <summary>The ask of that machine is stopped by the token of what needs the places. Red where it was asked with none.</summary>
    [Fact]
    public async Task TheAskOfThatMachine_IsGivenTheTokenOfWhatNeedsThePlaces()
    {
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var windows = Substitute.For<IWindowsHost>();
        windows.TellAsync(Arg.Any<CancellationToken>()).Returns(call => Task.FromCanceled<WindowsHostTold>(call.Arg<CancellationToken>()));
        await stopped.CancelAsync();
        var places = new WindowsUserPlaces(new Distribution(Root + DriveC, ["/mnt/c/Users/u"], distribution: true), new HomedPlatform("home", current: PlatformId.Linux), windows);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => places.OfAsync(new HarnessConfig(), stopped.Token));
    }

    /// <summary>
    /// The credential slots of that user's own checkouts are among the places, by every mount that reaches each: of one near the profile, of one near a drive's root, and of
    /// one far away that this tool's record in the profile names; one that holds its placeholder alone is not. This tool's folder for sign-ins there is.
    /// </summary>
    [Fact]
    public async Task TheSlotsOfThatUsersCheckouts_AreAmongThem_NearAndRecorded()
    {
        var files = new Made(
            Root + DriveC + DriveD + Bound,
            new()
            {
                ["/mnt/c/Users/u/src/near/.harness-config/sshItems/x/.env"] = "made up",
                ["/mnt/c/Users/u/src/empty/.harness-config/sshItems/.gitkeep"] = "",
                ["/mnt/d/work/other/.harness-config/runner/.secrets/t.env"] = "made up",
                ["/mnt/d/a/b/c/d/far/.harness-config/workflows/.env/k.env"] = "made up",
                ["/mnt/d/logins/one/.credentials.json"] = "made up",
                ["/mnt/c/Users/u/AppData/Local/dssharness/logins-m.json"] = """[{"path":"D:\\logins\\one","checkout":"D:\\work\\other"}]""",
                ["/mnt/c/Users/u/AppData/Local/dssharness/repositories-m.json"] = """[{"root":"D:\\a\\b\\c\\d\\far"}]""",
            });
        var platform = new HomedPlatform("/home/me", current: PlatformId.Linux);
        var windows = new SyncKit.WindowsHostSaying(new WindowsHostTold("windows", null, null) { Profile = @"C:\Users\u" });

        var read = await new WindowsUserPlaces(files, platform, windows, new KeptSignIns(files, platform, static _ => null)).OfAsync(new HarnessConfig(), Token);
        var places = read.Places.Select(place => place.Path.Replace('\\', '/')).Distinct().ToList();

        Assert.Equal(
            [
                "/home/me/win/src/near/.harness-config/sshItems",
                "/mnt/c/Users/u/src/near/.harness-config/sshItems",
                "/mnt/d/a/b/c/d/far/.harness-config/workflows/.env",
                "/mnt/d/work/other/.harness-config/runner/.secrets",
            ],
            places.Where(place => place.Contains("/.harness-config/", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Contains("/mnt/c/Users/u/AppData/Local/dssharness/hosts", places);
        Assert.Contains("/mnt/d/logins/one", places);
    }

    /// <summary>The Windows machine's folders are asked once for the starts of some seconds, and a checkout that came beside the others is found by a start after them.</summary>
    [Fact]
    public async Task TheWindowsMachinesFolders_AreAskedOnceForTheStartsOfSomeSeconds()
    {
        var held = new Dictionary<string, string> { ["/mnt/c/Users/u/src/near/.harness-config/sshItems/x/.env"] = "made up" };
        var files = new Made(Root + DriveC, held);
        var platform = new HomedPlatform("/home/me", current: PlatformId.Linux);
        var windows = new SyncKit.WindowsHostSaying(new WindowsHostTold("windows", null, null) { Profile = @"C:\Users\u" });
        var clock = new ManualClock(DateTimeOffset.UnixEpoch.AddYears(1));
        var user = new WindowsUserPlaces(files, platform, windows, new KeptSignIns(files, platform, static _ => null, clock));

        Assert.Equal(1, await SlotsAsync());
        var asked = files.Asked;
        held["/mnt/c/Users/u/src/came/.harness-config/sshItems/x/.env"] = "made up";
        files.Written = DateTime.UnixEpoch.AddDays(1);
        Assert.Equal(1, await SlotsAsync());
        Assert.Equal(asked, files.Asked);

        clock.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal(2, await SlotsAsync());

        async Task<int> SlotsAsync()
            => (await user.OfAsync(new HarnessConfig(), Token)).Places.Select(place => place.Path.Replace('\\', '/')).Distinct().Count(place => place.EndsWith("/.harness-config/sshItems", StringComparison.Ordinal));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WindowsUserPlaces Places(string? mounts, string? profile, string[] profiles, string? roaming = null)
        => new(
            new Distribution(mounts, profiles, distribution: true),
            new HomedPlatform("home", current: PlatformId.Linux),
            new SyncKit.WindowsHostSaying(new WindowsHostTold("windows", null, null) { Profile = profile, RoamingApplicationData = roaming }));

    /// <summary>
    /// A distribution's files: its table of mounts, WSL's own directory where it is one, and the profiles of the Windows
    /// machine this user may list, beside one, <c>other</c>, they may not.
    /// </summary>
    private sealed class Distribution(string? mounts, string[] profiles, bool distribution) : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        public override Stream OpenRead(string path)
            => path == WindowsDriveMounts.MountsFile ? Reading(mounts ?? throw new UnauthorizedAccessException("Access to the path is denied.")) : base.OpenRead(path);

        public override bool FileExists(string path) => false;

        public override bool DirectoryExists(string path) => distribution && path == WslKernel.StateDirectory;

        public override IEnumerable<string> EnumerateDirectories(string path)
            => path == "/mnt/c/Users" ? [.. profiles, "/mnt/c/Users/other"]
                : profiles.Contains(path) ? []
                : path == "/mnt/c/Users/other" ? throw new UnauthorizedAccessException("Access to the path is denied.")
                : throw new DirectoryNotFoundException(path);
    }

    /// <summary>A distribution whose files are the ones given, by their paths, and nothing else, whichever system the test runs on.</summary>
    private sealed class Made(string mounts, Dictionary<string, string> files) : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        public override Stream OpenRead(string path)
            => path == WindowsDriveMounts.MountsFile ? Reading(mounts) : files.TryGetValue(Of(path), out var text) ? Reading(text) : throw new FileNotFoundException(path);

        public override bool FileExists(string path) => files.ContainsKey(Of(path));

        public override bool DirectoryExists(string path) => path == WslKernel.StateDirectory || files.Keys.Any(file => file.StartsWith(Of(path) + "/", StringComparison.Ordinal));

        private int _asked;

        /// <summary>How often a folder's date was asked.</summary>
        public int Asked => _asked;

        /// <summary>The date of every folder.</summary>
        public DateTime Written { get; set; } = DateTime.UnixEpoch;

        public override DateTime DirectoryLastWriteTimeUtc(string path)
        {
            Interlocked.Increment(ref _asked);
            return DirectoryExists(path) ? Written : throw new DirectoryNotFoundException(path);
        }

        public override string ResolveLinks(string path) => path;

        public override PathKind KindOf(string path) => FileExists(path) ? PathKind.File : DirectoryExists(path) ? PathKind.Directory : PathKind.None;

        public override IEnumerable<string> EnumerateDirectories(string path) => Entries(path).Where(DirectoryExists);

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive) => Entries(path).Where(FileExists);

        private IReadOnlyList<string> Entries(string path)
        {
            var head = Of(path) + "/";
            IReadOnlyList<string> entries = [.. files.Keys.Where(file => file.StartsWith(head, StringComparison.Ordinal)).Select(file => head + file[head.Length..].Split('/')[0]).Distinct()];

            return entries.Count > 0 ? entries : throw new DirectoryNotFoundException(path);
        }

        private static string Of(string path) => path.Replace('\\', '/').TrimEnd('/');
    }
}
