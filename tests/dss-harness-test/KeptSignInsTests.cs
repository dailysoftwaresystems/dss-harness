using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>This tool's own sign-ins outside the checkout a launch works for: found wherever the checkout that holds them came from, and hidden from all isolated work.</summary>
public sealed class KeptSignInsTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    /// <summary>The machine's files below this test's own folder, and none elsewhere: the look goes to the home, the drives and this tool's records, and no test reads the sign-ins of whoever runs it.</summary>
    private readonly IFileSystem _files;

    public KeptSignInsTests() => _files = new OnlyBelow(new PhysicalFileSystem(FilePermissionsFactory.Create()), _temp.Path);

    private string Main => _temp.Combine("code", "team", "main");

    private string Home => _temp.Combine("home");

    private string State => _temp.Combine("state");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Each kind of slot is found, in a checkout beside the one asked for, in one above it and in one of the home, none
    /// of which any command of this tool ran in, and in one far away that the machine's record names; one that holds its placeholder
    /// alone is none, for git holds that in the trees the work stands in. None of the checkout asked for is, whose slots its ground names.
    /// </summary>
    [Fact]
    public async Task EverySlot_IsFound_WhereverItsCheckoutCameFrom()
    {
        var beside = Slot(_temp.Combine("code", "team", "other"), "sshItems/canary/.env");
        var secrets = Slot(_temp.Combine("code", "team", "other"), "runner/.secrets/token.env");
        var above = Slot(_temp.Combine("code"), "wslDistros/here/.env");
        var ofHome = Slot(_temp.Combine("home", "src", "third"), "runner/.env/values.env");
        var recorded = Slot(_temp.Combine("far", "a", "b", "c", "fourth"), "workflows/.env/keys.env");
        Slot(_temp.Combine("code", "team", "empty"), "sshItems/" + HarnessLayout.GitKeepFileName);
        Slot(Main, "sshItems/canary/.env");
        _temp.WriteFile("state/repositories-one.json", $$"""[{"root":{{System.Text.Json.JsonSerializer.Serialize(_temp.Combine("far", "a", "b", "c", "fourth"))}},"seenUtc":"2026-12-29T00:00:00Z"}]""");
        _temp.WriteFile("state/repositories-two.json", "no record");

        Assert.Equal(
            new[] { beside, secrets, above, ofHome, recorded }.Order(StringComparer.Ordinal),
            (await FoundAsync()).Where(place => place.StartsWith(_temp.Path, StringComparison.Ordinal) && !place.StartsWith(State, StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The folder for sign-ins is hidden where the variable puts this tool's directory and where it is without, and is made there first, for what is not there can come while
    /// the work runs. The second is the folder of whoever runs this test, as every launch of theirs makes it; it is made and named here, and not listed.
    /// </summary>
    [Fact]
    public async Task TheFolderForSignIns_IsMadeAndHidden_WhereTheVariablePutsItAndWhereItIsWithout()
    {
        var byItself = Path.Combine(UserState.DirectoryOf(name => name == UserState.Variable ? null : Variable(name)), "hosts");
        var files = new OnlyBelow(new PhysicalFileSystem(FilePermissionsFactory.Create()), _temp.Path, byItself);
        var places = (await new KeptSignIns(files, new HomedPlatform(Home), Variable).OfAsync(Main, Token)).Select(place => place.Path).ToList();

        Assert.Contains(Path.Combine(State, "hosts"), places);
        Assert.Contains(byItself, places);
        Assert.All([Path.Combine(State, "hosts"), byItself], place => Assert.True(Directory.Exists(place)));
    }

    /// <summary>A leg's work, over its real ground, is denied each of them beside its own slots.</summary>
    [Fact]
    public async Task ALegsWork_IsDeniedTheSignInsOfAnotherCheckout()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var other = Slot(_temp.Combine("code", "team", "other"), "sshItems/canary/.key");
        var platform = new HomedPlatform(_temp.Combine("code"));
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var files = new OnlyBelow(kit.Harness.FileSystem, _temp.Path, temp.Path);
        var reader = new HiddenGroundReader(kit.Harness.FileSystem, platform, keys: null, Variable, signIns: new KeptSignIns(files, platform, Variable));
        var isolation = new AgentIsolation(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, platform, WindowsDouble.Disks(), reader);

        using var legs = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);

        Assert.Subset(legs.Profile!.Hidden.Select(place => place.Path).ToHashSet(PathCase.Comparer), new HashSet<string> { other, Path.Combine(State, "hosts") });
    }

    /// <summary>
    /// A leg's work starts with the look over this machine's own folders, from its root and the home of whoever runs the test: whatever folder there refuses a look, or leads
    /// nowhere that can be told, ends no start. No slot outside this test's folder is listed or read.
    /// </summary>
    [Fact]
    public async Task ALegsWork_Starts_WhateverThisMachinesFoldersAre()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var other = Slot(temp.Combine("other"), "sshItems/canary/.key");
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var platform = new HostPlatform();
        var files = new SlotsUnlisted(kit.Harness.FileSystem, temp.Path);
        var reader = new HiddenGroundReader(kit.Harness.FileSystem, platform, keys: null, Variable, signIns: new KeptSignIns(files, platform, Variable));
        var isolation = new AgentIsolation(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(temp.Combine("home")), WindowsDouble.Disks(), reader);

        using var legs = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);

        Assert.Contains(other, legs.Profile!.Hidden.Select(place => place.Path));
    }

    /// <summary>
    /// What a folder held is not listed again while its date stands, and a checkout that comes beside the others is found by the next look: a step starts many
    /// programs, and each is owed what is there as it starts.
    /// </summary>
    [Fact]
    public async Task AFolderIsListedAgain_OnlyWhereItChanged()
    {
        var first = Slot(_temp.Combine("code", "team", "other"), "sshItems/canary/.env");
        var team = _temp.Combine("code", "team");
        Directory.SetLastWriteTimeUtc(team, DateTime.UtcNow.AddHours(-1));
        var counted = new CountedListings(_files);
        var signIns = new KeptSignIns(counted, new HomedPlatform(Home), Variable);

        Assert.Contains(first, (await signIns.OfAsync(Main, Token)).Select(place => place.Path));
        Assert.Contains(first, (await signIns.OfAsync(Main, Token)).Select(place => place.Path));
        Assert.Equal(1, counted.Of(team));

        var second = Slot(_temp.Combine("code", "team", "came"), "sshItems/canary/.env");

        Assert.Contains(second, (await signIns.OfAsync(Main, Token)).Select(place => place.Path));
        Assert.Equal(2, counted.Of(team));
    }

    /// <summary>
    /// A folder that stood there from the first look and becomes a checkout changes no date its parent's listing is kept by: it is asked again, and its slot is found a minute
    /// after, though no folder is listed again.
    /// </summary>
    [Fact]
    public async Task AFolderThatBecomesACheckout_IsFoundWithinAMinute()
    {
        var team = _temp.Combine("code", "team");
        var stood = Directory.CreateDirectory(Path.Combine(team, "stood")).FullName;
        Slot(Main, "sshItems/canary/.env");
        Directory.SetLastWriteTimeUtc(team, DateTime.UtcNow.AddHours(-1));
        var counted = new CountedListings(_files);
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        var signIns = new KeptSignIns(counted, new HomedPlatform(Home), Variable, clock);
        Assert.DoesNotContain(await signIns.OfAsync(Main, Token), place => place.Path.StartsWith(stood, StringComparison.Ordinal));

        var slot = Slot(stood, "sshItems/canary/.env");
        clock.Advance(TimeSpan.FromSeconds(61));

        Assert.Contains(slot, (await signIns.OfAsync(Main, Token)).Select(place => place.Path));
        Assert.Equal(1, counted.Of(team));
    }

    /// <summary>
    /// On a volume that dates no folder by what comes in it, as FAT, a checkout that comes is found five minutes after: names stand no longer by a date alone.
    /// </summary>
    [Fact]
    public async Task ACheckoutThatComesWhereNoFolderIsDated_IsFoundWithinFiveMinutes()
    {
        var team = Directory.CreateDirectory(_temp.Combine("code", "team")).FullName;
        var dated = DateTime.UtcNow.AddHours(-1);
        Directory.SetLastWriteTimeUtc(team, dated);
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        var signIns = new KeptSignIns(_files, new HomedPlatform(Home), Variable, clock);
        Assert.DoesNotContain(await signIns.OfAsync(Main, Token), place => place.Path.StartsWith(team, StringComparison.Ordinal));

        var slot = Slot(Path.Combine(team, "came"), "sshItems/canary/.env");
        Directory.SetLastWriteTimeUtc(team, dated);
        clock.Advance(TimeSpan.FromMinutes(5));

        Assert.Contains(slot, (await signIns.OfAsync(Main, Token)).Select(place => place.Path));
    }

    /// <summary>
    /// Sixty starts at once over some thousands of folders make two searches, the first's own and one for all that came while it ran; each folder is listed once, and no look is
    /// made on a thread of the pool, which every start of the process shares: sixty searches that wait on the disk there would hold each other up for minutes.
    /// </summary>
    [Fact]
    public async Task ManyStartsAtOnce_ShareOneSearch_AndNoLookHoldsAThreadOfThePool()
    {
        const int Starts = 60;
        var team = _temp.Combine("code", "team");
        var groups = Enumerable.Range(0, 60).Select(group => Path.Combine(team, $"group{group}")).ToList();

        foreach (var folder in groups.SelectMany(group => Enumerable.Range(0, 50).Select(one => Path.Combine(group, $"folder{one}"))))
        {
            Directory.CreateDirectory(folder);
        }

        var slot = Slot(Path.Combine(groups[41], "folder7"), "sshItems/canary/.env");
        IReadOnlyList<string> listed = [team, .. groups];

        foreach (var folder in listed)
        {
            Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow.AddHours(-1));
        }

        using var watched = new WatchedLooks(_files, team);
        var signIns = new KeptSignIns(watched, new HomedPlatform(Home), Variable);

        var starts = Enumerable.Range(0, Starts).Select(_ => signIns.OfAsync(Main, Token)).ToList();
        watched.Go();
        var found = await Task.WhenAll(starts);

        Assert.All(found, places => Assert.Contains(slot, places.Select(place => place.Path)));
        Assert.Equal([], watched.OnThePool);
        Assert.Equal(2, watched.Dated(team));
        Assert.All(listed, folder => Assert.Equal(1, watched.Listed(folder)));
    }

    /// <summary>A start that is stopped while it searches takes nothing from the others: the next of them searches, and all have the answer.</summary>
    [Fact]
    public async Task AStartStoppedWhileItSearches_LeavesTheOthersTheirAnswer()
    {
        var slot = Slot(_temp.Combine("code", "team", "other"), "sshItems/canary/.env");
        using var watched = new WatchedLooks(_files, _temp.Combine("code", "team"));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var signIns = new KeptSignIns(watched, new HomedPlatform(Home), Variable);

        var stopped = signIns.OfAsync(Main, stop.Token);
        var others = Enumerable.Range(0, 5).Select(_ => signIns.OfAsync(Main, Token)).ToList();
        await stop.CancelAsync();
        watched.Go();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped);
        Assert.All(await Task.WhenAll(others), places => Assert.Contains(slot, places.Select(place => place.Path)));
    }

    /// <summary>A folder beside the checkout that leads past a place that cannot be told ends no look: what stands beside it is found.</summary>
    [Fact]
    public async Task AFolderThatLeadsPastAnUntoldPlace_EndsNoLook()
    {
        var beside = Slot(_temp.Combine("code", "team", "other"), "sshItems/canary/.env");
        var untold = Directory.CreateDirectory(_temp.Combine("code", "team", "untold")).FullName;

        Assert.Contains(beside, (await new KeptSignIns(new UntoldBelow(_files, untold), new HomedPlatform(Home), Variable).OfAsync(Main, Token)).Select(place => place.Path));
    }

    /// <summary>
    /// The Claude Code directory a checkout's own slot names is recorded for the account as it is read, once, and a launch for another checkout hides it, saying whose it is,
    /// though it opens no file of that slot. The checkout's own launch has it as its own, and so has another that signs in from it too, by a link among the ways; one that is not
    /// there is not hidden, and is again once it is there.
    /// </summary>
    [Fact]
    public async Task TheLoginOfOneCheckout_IsRecordedAsItIsRead_AndHiddenFromTheOthers()
    {
        var first = _temp.Combine("far", "a", "b", "c", "first");
        var login = Directory.CreateDirectory(_temp.Combine("logins", "one")).FullName;
        var keys = Path.Combine(Slot(first, "workflows/.env/keys.env"), "keys.env");
        await File.WriteAllTextAsync(keys, $"CLAUDE_CONFIG_DIR={login}\n", Token);
        var permissions = FilePermissionsFactory.Create();
        permissions.ProtectSecret(keys);
        var record = Path.Combine(State, "logins-m.json");

        Assert.Equal([Path.Combine(Home, ".claude"), login], (await Ground(first, _files)).ClaudeCodeDirectories);
        var written = await File.ReadAllTextAsync(record, Token);
        Assert.DoesNotContain(login, Hidden(await Ground(first, _files)));
        Assert.Equal(written, await File.ReadAllTextAsync(record, Token));

        // The other checkout's launch opens no file of the first's slot.
        var ground = await Ground(Main, new Unopened(_files, Path.GetDirectoryName(keys)!));
        Assert.Contains(first, ground.CredentialPlaces.Single(place => place.Path == login).As, StringComparison.Ordinal);
        Assert.Equal([Path.Combine(Home, ".claude")], ground.ClaudeCodeDirectories);

        var own = await Ground(Main, _files, tool: login);
        Assert.Contains(login, own.ClaudeCodeDirectories);
        Assert.DoesNotContain(login, Hidden(own));

        Directory.Delete(login);
        Assert.DoesNotContain(login, Hidden(await Ground(Main, _files)));
        Directory.CreateDirectory(login);
        Assert.Contains(login, Hidden(await Ground(Main, _files)));

        Task<HiddenGround> Ground(string main, IFileSystem files, string? tool = null)
        {
            var platform = new HomedPlatform(Home);
            string? Environment(string name) => name == "CLAUDE_CONFIG_DIR" ? tool : Variable(name);

            return new HiddenGroundReader(
                files,
                platform,
                new Core.Secrets.AgentKeyStore(files, permissions, platform),
                Environment,
                signIns: new KeptSignIns(files, platform, Environment),
                logins: new KeptLogins(files, platform, () => record)).OwnOfAsync(new HarnessConfig(), main, Token);
        }

        static IEnumerable<string> Hidden(HiddenGround ground) => ground.CredentialPlaces.Select(place => place.Path);
    }

    /// <summary>
    /// A directory a checkout's slot named once is let go as the refusal says: once the slot names another, which that checkout's next start records, and no login is left in the
    /// old one, a launch whose tree lies in it is hidden from nothing there. Until then it is hidden, told as one that holds a login still.
    /// </summary>
    [Fact]
    public async Task ALoginFolderNoLongerNamed_IsHiddenWhileALoginIsLeftInIt_AndThenLetGo()
    {
        var first = _temp.Combine("far", "a", "b", "c", "first");
        var old = Directory.CreateDirectory(_temp.Combine("code")).FullName;
        var login = Path.Combine(old, KeptLogins.Files[0]);
        await File.WriteAllTextAsync(login, "made up", Token);
        var next = Directory.CreateDirectory(_temp.Combine("logins", "next")).FullName;
        var keys = Path.Combine(Slot(first, "workflows/.env/keys.env"), "keys.env");
        var record = Path.Combine(State, "logins-m.json");
        var logins = new KeptLogins(_files, new HomedPlatform(Home), () => record);

        logins.Note(old, first);
        Assert.Equal($"the Claude Code directory '{first}' signs in from", (await PlaceAsync())?.As);

        logins.Note(next, first);
        Assert.Equal($"a Claude Code directory '{first}' signed in from, whose login is still there", (await PlaceAsync())?.As);

        File.Delete(login);
        Assert.Null(await PlaceAsync());

        // Named again, it is the one the checkout signs in from, with or without a login yet; and with the checkout gone it is none.
        logins.Note(old, first);
        Assert.Equal($"the Claude Code directory '{first}' signs in from", (await PlaceAsync())?.As);
        Assert.Equal(2, System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(record, Token))!.AsArray().Count);
        Directory.Delete(Path.Combine(first, HarnessLayout.DirectoryName), recursive: true);
        Assert.Null(await PlaceAsync());
        Assert.False(File.Exists(keys));

        async Task<HiddenPlace?> PlaceAsync() => (await new KeptSignIns(_files, new HomedPlatform(Home), Variable).OfAsync(Main, Token)).SingleOrDefault(place => place.Path == old);
    }

    /// <summary>
    /// A folder beside the checkout that this user may not look into, and one whose <c>.harness-config</c> they may not, hold nothing the work reaches, for the work is the same
    /// user: nothing of either is hidden, the checkout beside them is found, and a leg's work starts. A slot that is there and cannot be listed is hidden.
    /// </summary>
    /// <param name="closed">What is closed, below the folder.</param>
    /// <param name="hidden">Whether its slot is hidden.</param>
    [Theory]
    [InlineData("", false)]
    [InlineData(".harness-config", false)]
    [InlineData(".harness-config/sshItems", true)]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Interoperability", "CA1416", Justification = "Skipped on Windows.")]
    public async Task WhatThisUserMayNotLookInto_EndsNoLegsWork(string closed, bool hidden)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no mode bits.");
        Assert.SkipWhen(System.Environment.IsPrivilegedProcess, "The superuser looks into every folder.");

        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var slot = Slot(temp.Combine("closed"), "sshItems/canary/.env");
        var beside = Slot(temp.Combine("other"), "sshItems/canary/.env");
        var folder = Path.TrimEndingDirectorySeparator(temp.Combine("closed", closed));
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var platform = new HomedPlatform(temp.Combine("home"));
        var files = new OnlyBelow(kit.Harness.FileSystem, _temp.Path, temp.Path);
        var reader = new HiddenGroundReader(kit.Harness.FileSystem, platform, keys: null, Variable, signIns: new KeptSignIns(files, platform, Variable));
        var isolation = new AgentIsolation(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, platform, WindowsDouble.Disks(), reader);
        File.SetUnixFileMode(folder, UnixFileMode.None);

        try
        {
            using var legs = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);
            Assert.True(legs.Profile is not null, legs.Without);
            var places = legs.Profile.Hidden.Select(place => place.Path).ToList();

            Assert.Contains(beside, places);
            Assert.Equal(hidden, places.Contains(slot));
        }
        finally
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>A slot whose place the system does not tell is never dropped: the work over it is refused by its name, under either mode.</summary>
    [Theory]
    [InlineData("required")]
    [InlineData("preferred")]
    public async Task ASlotWhosePlaceIsNotTold_IsRefusedByItsName(string mode)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var slot = Slot(temp.Combine("other"), "sshItems/canary/.key");
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { Isolation = mode } };
        var untold = new UntoldPlace(kit.Harness.FileSystem, slot);
        var platform = new HomedPlatform(temp.Combine("home"));
        var signIns = new KeptSignIns(new OnlyBelow(untold, _temp.Path, temp.Path), platform, Variable);
        var reader = new HiddenGroundReader(kit.Harness.FileSystem, platform, keys: null, Variable, signIns: signIns);
        var isolation = new AgentIsolation(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, untold, platform, WindowsDouble.Disks(), reader);

        using var legs = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);

        Assert.True(legs.Refused);
        Assert.Contains($"'{slot}'", legs.Refusal("leg 'a'"), StringComparison.Ordinal);
    }

    /// <summary>A slot of any checkout is told by its path alone, in any spelling a file system takes for it; what stands beside one is none.</summary>
    [Theory]
    [InlineData("/far/a/.harness-config/sshItems", true)]
    [InlineData("/far/a/.harness-config/sshItems/x/.key", true)]
    [InlineData("/far/a/.HARNESS-CONFIG/RUNNER/.SECRETS/t.env", true)]
    [InlineData("/far/a/.harne\u017f\u017f-config/sshItems/x/.env", true)]
    [InlineData("/far/a/.harness-config/sshItemsOf/x", false)]
    [InlineData("/far/a/.harness-config/config.json", false)]
    public void ASlotIsToldByItsPath(string path, bool slot) => Assert.Equal(slot, HarnessLayout.InASecretSlot(path));

    private async Task<IEnumerable<string>> FoundAsync() => (await new KeptSignIns(_files, new HomedPlatform(Home), Variable).OfAsync(Main, Token)).Select(place => place.Path);

    private string? Variable(string name) => name == UserState.Variable ? State : null;

    /// <summary>The machine's files, where every credential slot outside one folder holds nothing: none is listed, and no file in one is read.</summary>
    private sealed class SlotsUnlisted(IFileSystem inner, string folder) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<string> EnumerateDirectories(string path) => Closed(path) ? [] : base.EnumerateDirectories(path);

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive) => Closed(path) ? [] : base.EnumerateFiles(path, recursive);

        public override Stream OpenRead(string path) => Closed(path) ? throw new FileNotFoundException(path) : base.OpenRead(path);

        private bool Closed(string path) => HarnessLayout.InASecretSlot(path) && !PathContainment.IsInsideOrSame(folder, path, PathCase.Compared);
    }

    /// <summary>The machine's files below some folders; elsewhere nothing is there to list or to look at, and nothing is made.</summary>
    private sealed class OnlyBelow(IFileSystem inner, params string[] folders) : PassThroughFileSystem(inner)
    {
        public override bool DirectoryExists(string path) => Of(path) && base.DirectoryExists(path);

        public override bool FileExists(string path) => Of(path) && base.FileExists(path);

        public override PathKind KindOf(string path) => Of(path) ? base.KindOf(path) : PathKind.None;

        public override PathKind KindOf(string path, bool linkKind) => Of(path) ? base.KindOf(path, linkKind) : PathKind.None;

        public override DateTime DirectoryLastWriteTimeUtc(string path) => Of(path) ? base.DirectoryLastWriteTimeUtc(path) : throw new DirectoryNotFoundException(path);

        public override IEnumerable<string> EnumerateDirectories(string path) => Of(path) ? base.EnumerateDirectories(path) : throw new DirectoryNotFoundException(path);

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive) => Of(path) ? base.EnumerateFiles(path, recursive) : throw new DirectoryNotFoundException(path);

        public override Stream OpenRead(string path) => Of(path) ? base.OpenRead(path) : throw new FileNotFoundException(path);

        public override void CreateDirectory(string path)
        {
            if (Of(path))
            {
                base.CreateDirectory(path);
            }
        }

        private bool Of(string path) => folders.Any(folder => PathContainment.IsInsideOrSame(folder, path, PathCase.Compared));
    }

    /// <summary>The machine's files, where no file in one folder may be opened: a test that does fails.</summary>
    private sealed class Unopened(IFileSystem inner, string folder) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => PathContainment.IsInsideOrSame(folder, path, PathCase.Compared) ? throw new InvalidOperationException($"'{path}' was opened.") : base.OpenRead(path);
    }

    /// <summary>The machine's files, where nothing at or below one folder can be told.</summary>
    private sealed class UntoldBelow(IFileSystem inner, string folder) : PassThroughFileSystem(inner)
    {
        public override bool DirectoryExists(string path) => !In(path) && base.DirectoryExists(path);

        public override PathKind KindOf(string path) => In(path) ? throw Untold(path) : base.KindOf(path);

        public override IEnumerable<string> EnumerateDirectories(string path) => In(path) ? throw Untold(path) : base.EnumerateDirectories(path);

        private bool In(string path) => path.StartsWith(folder, StringComparison.Ordinal);

        private UntoldPathException Untold(string path) => new(path, folder, "is made up");
    }

    /// <summary>The machine's files, where one folder is not opened, so nobody is told where it stands.</summary>
    private sealed class UntoldPlace(IFileSystem inner, string folder) : PassThroughFileSystem(inner)
    {
        public override string FinalPathAt(string directory)
            => PathContainment.IsInsideOrSame(folder, directory, PathCase.Compared) ? throw new UnauthorizedAccessException($"Access to the path '{directory}' is denied.") : base.FinalPathAt(directory);
    }

    /// <summary>The machine's files, telling which looks were made on a thread of the pool and how often each folder was dated and listed; the look at one folder's date waits for <see cref="Go"/>.</summary>
    private sealed class WatchedLooks(IFileSystem inner, string gate) : PassThroughFileSystem(inner), IDisposable
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _dated = new();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _listed = new();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _onThePool = new();
        private readonly ManualResetEventSlim _go = new();

        /// <summary>The looks made on a thread of the pool, each once.</summary>
        public IEnumerable<string> OnThePool => _onThePool.Keys;

        public int Dated(string folder) => _dated.GetValueOrDefault(folder);

        public int Listed(string folder) => _listed.GetValueOrDefault(folder);

        public void Go() => _go.Set();

        public void Dispose() => _go.Dispose();

        public override DateTime DirectoryLastWriteTimeUtc(string path)
        {
            Look(path);
            _dated.AddOrUpdate(path, 1, static (_, before) => before + 1);

            if (path == gate)
            {
                _go.Wait(Token);
            }

            return base.DirectoryLastWriteTimeUtc(path);
        }

        public override IEnumerable<string> EnumerateDirectories(string path)
        {
            Look(path);
            _listed.AddOrUpdate(path, 1, static (_, before) => before + 1);

            return base.EnumerateDirectories(path);
        }

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
        {
            Look(path);

            return base.EnumerateFiles(path, recursive);
        }

        public override PathKind KindOf(string path)
        {
            Look(path);

            return base.KindOf(path);
        }

        public override PathKind KindOf(string path, bool linkKind)
        {
            Look(path);

            return base.KindOf(path, linkKind);
        }

        private void Look(string path)
        {
            if (Thread.CurrentThread.IsThreadPoolThread)
            {
                _onThePool.TryAdd(path, true);
            }
        }
    }

    /// <summary>The machine's files, counting how often each folder is listed.</summary>
    private sealed class CountedListings(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _listed = new();

        public int Of(string folder) => _listed.GetValueOrDefault(folder);

        public override IEnumerable<string> EnumerateDirectories(string path)
        {
            _listed.AddOrUpdate(path, 1, (_, before) => before + 1);
            return base.EnumerateDirectories(path);
        }
    }

    /// <summary>Writes a made-up sign-in into a checkout's slot; the slot.</summary>
    private static string Slot(string checkout, string file)
    {
        var whole = Path.Combine([checkout, HarnessLayout.DirectoryName, .. file.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(whole)!);
        File.WriteAllText(whole, "made up");

        return HarnessLayout.SecretSlotDirectoriesUnder(checkout).Single(slot => whole.StartsWith(slot + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }
}
