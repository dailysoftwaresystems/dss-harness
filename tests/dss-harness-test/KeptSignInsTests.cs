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
    public void EverySlot_IsFound_WhereverItsCheckoutCameFrom()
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
            Found().Where(place => place.StartsWith(_temp.Path, StringComparison.Ordinal) && !place.StartsWith(State, StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The folder for sign-ins is hidden where the variable puts this tool's directory and where it is without, and is made there first, for what is not there can come while
    /// the work runs. The second is the folder of whoever runs this test, as every launch of theirs makes it; it is made and named here, and not listed.
    /// </summary>
    [Fact]
    public void TheFolderForSignIns_IsMadeAndHidden_WhereTheVariablePutsItAndWhereItIsWithout()
    {
        var byItself = Path.Combine(UserState.DirectoryOf(name => name == UserState.Variable ? null : Variable(name)), "hosts");
        var files = new OnlyBelow(new PhysicalFileSystem(FilePermissionsFactory.Create()), _temp.Path, byItself);
        var places = new KeptSignIns(files, new HomedPlatform(Home), Variable).Of(Main).Select(place => place.Path).ToList();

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
    public void AFolderIsListedAgain_OnlyWhereItChanged()
    {
        var first = Slot(_temp.Combine("code", "team", "other"), "sshItems/canary/.env");
        var team = _temp.Combine("code", "team");
        Directory.SetLastWriteTimeUtc(team, DateTime.UtcNow.AddHours(-1));
        var counted = new CountedListings(_files);
        var signIns = new KeptSignIns(counted, new HomedPlatform(Home), Variable);

        Assert.Contains(first, signIns.Of(Main).Select(place => place.Path));
        Assert.Contains(first, signIns.Of(Main).Select(place => place.Path));
        Assert.Equal(1, counted.Of(team));

        var second = Slot(_temp.Combine("code", "team", "came"), "sshItems/canary/.env");

        Assert.Contains(second, signIns.Of(Main).Select(place => place.Path));
        Assert.Equal(2, counted.Of(team));
    }

    /// <summary>A folder beside the checkout that leads past a place that cannot be told ends no look: what stands beside it is found.</summary>
    [Fact]
    public void AFolderThatLeadsPastAnUntoldPlace_EndsNoLook()
    {
        var beside = Slot(_temp.Combine("code", "team", "other"), "sshItems/canary/.env");
        var untold = Directory.CreateDirectory(_temp.Combine("code", "team", "untold")).FullName;

        Assert.Contains(beside, new KeptSignIns(new UntoldBelow(_files, untold), new HomedPlatform(Home), Variable).Of(Main).Select(place => place.Path));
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
            var places = legs.Profile!.Hidden.Select(place => place.Path).ToList();

            Assert.Contains(beside, places);
            Assert.Equal(hidden, places.Contains(slot));
        }
        finally
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>A slot of any checkout is told by its path alone, in any letter case; what stands beside one is none.</summary>
    [Theory]
    [InlineData("/far/a/.harness-config/sshItems", true)]
    [InlineData("/far/a/.harness-config/sshItems/x/.key", true)]
    [InlineData("/far/a/.HARNESS-CONFIG/RUNNER/.SECRETS/t.env", true)]
    [InlineData("/far/a/.harness-config/sshItemsOf/x", false)]
    [InlineData("/far/a/.harness-config/config.json", false)]
    public void ASlotIsToldByItsPath(string path, bool slot) => Assert.Equal(slot, HarnessLayout.InASecretSlot(path));

    private IEnumerable<string> Found() => new KeptSignIns(_files, new HomedPlatform(Home), Variable).Of(Main).Select(place => place.Path);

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

    /// <summary>The machine's files, where nothing at or below one folder can be told.</summary>
    private sealed class UntoldBelow(IFileSystem inner, string folder) : PassThroughFileSystem(inner)
    {
        public override bool DirectoryExists(string path) => !In(path) && base.DirectoryExists(path);

        public override PathKind KindOf(string path) => In(path) ? throw Untold(path) : base.KindOf(path);

        public override IEnumerable<string> EnumerateDirectories(string path) => In(path) ? throw Untold(path) : base.EnumerateDirectories(path);

        private bool In(string path) => path.StartsWith(folder, StringComparison.Ordinal);

        private UntoldPathException Untold(string path) => new(path, folder, "is made up");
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
