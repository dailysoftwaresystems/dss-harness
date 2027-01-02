using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// A build of this tool of one's own on a host: which build it is, its package handed over by the shells of this machine's own system - run for real, in a
/// home of the test's own, its <c>dotnet</c> alone stood in for - and the clearing of those no longer needed.
/// </summary>
public sealed class OwnBuildTests
{
    private const string Version = "1.2.0-own.3";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>What a test says the running build was installed from.</summary>
    internal sealed class Installed(RunningPackage current) : IRunningPackage
    {
        public RunningPackage Current { get; } = current;
    }

    /// <summary>
    /// The package the running build was installed from is found above its assembly, in a tool's store and in the package cache alike: signed, it is a
    /// release; unsigned and holding this very assembly, one's own; holding another, or none there, no host is given it.
    /// </summary>
    [Theory]
    [InlineData("tools/net11.0/any", true, true, "release")]
    [InlineData("tools/net11.0/any", false, true, "own")]
    [InlineData("tools/net11.0/any", false, false, "does not hold the DssHarness 1.2.0-own.3 running here")]
    [InlineData(null, false, true, "was installed from no package")]
    public void TheRunningBuild_IsToldByThePackageAboveIt(string? below, bool signed, bool same, string expected)
    {
        using var temp = new TempDirectory();
        var assembly = "this build"u8.ToArray();
        var package = temp.Combine("dssharness.1.2.0-own.3.nupkg");
        Pack(package, same ? assembly : "another"u8.ToArray(), signed);
        var directory = Directory.CreateDirectory(below is null ? temp.Combine("bin") : temp.Combine(below)).FullName;

        if (below is null)
        {
            File.Move(package, Path.Combine(directory, "dssharness.1.1.0.nupkg"));
        }

        var identity = Substitute.For<IToolIdentityProvider>();
        identity.Current.Returns(new ToolIdentity(Version, Hash(assembly)));

        var read = new RunningPackageReader(new HarnessFactory().FileSystem, identity, Path.Combine(directory, "dssharness.dll")).Current;

        if (expected == "release")
        {
            Assert.Same(RunningPackage.Release, read);
        }
        else if (expected == "own")
        {
            Assert.Equal(new OwnBuild(package, Version, Hash(File.ReadAllBytes(package))), read.Own);
        }
        else
        {
            Assert.Null(read.Own);
            Assert.Contains(expected, read.Refused, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A build is handed over once: byte for byte, installed from its own package's directory alone, started, and only then named what a build there is named, with nothing
    /// of the hand-over left; the next command finds it there and sends nothing. What an earlier hand-over from here that was cut left is taken away, and
    /// another machine's is let be.
    /// </summary>
    [Fact]
    public async Task ABuild_IsHandedOverOnce_AndNamedOnlyOnceItIsWhole()
    {
        using var host = new Home();
        var action = await host.BringAsync();

        Assert.Equal((null, $"handed DssHarness {Version}, a build of this machine's own, to '~/.dotnet/dssharness-own/{host.FolderName}' there, the DssHarness installed there left as it is"), action);
        Assert.Equal([host.FolderName], host.Folders);
        Assert.True(host.Received);
        Assert.False(Directory.Exists(Path.Combine(host.Folder, "package")));
        Assert.Equal(host.Build.Sha256, File.ReadAllText(Path.Combine(host.Folder, OwnBuildPlace.Mark)).Trim());

        var cut = Directory.CreateDirectory(Path.Combine(host.Root, $"coming-{host.By}-aaaaaaaaaaaa", "package")).Parent!.FullName;
        var others = Directory.CreateDirectory(Path.Combine(host.Root, "coming-bbbbbbbbbbbb-aaaaaaaaaaaa")).FullName;
        host.Ran.Clear();

        Assert.Equal((null, null), await host.BringAsync());
        Assert.Single(host.Ran);

        Directory.Delete(host.Folder, recursive: true);
        Assert.NotNull((await host.BringAsync()).Action);
        Assert.Equal((false, true), (Directory.Exists(cut), Directory.Exists(others)));
        Assert.Empty(host.Warned);
    }

    /// <summary>
    /// A hand-over that ends before its last step leaves no build there, whichever step ended it: a package that did not arrive as it is
    /// here is never installed from, and one whose install or first start failed is never named. The next makes it whole.
    /// </summary>
    [Theory]
    [InlineData("cut", "did not arrive there as it is here")]
    [InlineData("install", "could not be installed there from its package")]
    [InlineData("start", "does not run there")]
    public async Task AHandOverThatFails_LeavesNoBuildThere(string at, string why)
    {
        using var host = new Home { FailsAt = at };

        var (reason, action) = await host.BringAsync();

        Assert.Null(action);
        Assert.Contains(why, reason, StringComparison.Ordinal);
        Assert.DoesNotContain(host.FolderName, host.Folders);
        Assert.Equal(at != "cut", host.Ran.Contains("dotnet"));

        host.FailsAt = null;

        Assert.NotNull((await host.BringAsync()).Action);
        Assert.Equal([host.FolderName], host.Folders);
    }

    /// <summary>
    /// Windows refuses to rename a folder in the same words while another program holds a file in it and where this user may rename none: the first is waited for, and
    /// the second ends the hand-over saying so. Red where both are waited for, or neither.
    /// </summary>
    /// <param name="held">Whether a file is held; else the right is denied.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [SupportedOSPlatform("windows")]
    public async Task ABuildThatCannotBeNamedYet_IsWaitedFor_AndOneThatNeverCan_IsSaid(bool held)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to rename a folder a file is held in.");

        using var host = new Home();
        FileStream? file = null;
        FileSystemWatcher? watched = null;
        var tried = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var denied = false;
        host.BeforeNaming = coming =>
        {
            if (held)
            {
                // The empty folder made beside it says that the rename was refused, and is asked about.
                watched = new FileSystemWatcher(host.Root, "*-try") { NotifyFilter = NotifyFilters.DirectoryName };
                watched.Created += (_, _) => tried.TrySetResult();
                watched.EnableRaisingEvents = true;
                file = new FileStream(Path.Combine(coming, "dssharness.exe"), FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            else
            {
                Icacls("/deny", $"{Environment.UserDomainName}\\{Environment.UserName}:(DC)", $"{Environment.UserDomainName}\\{Environment.UserName}:(CI)(IO)(DE)");
                denied = !Renames();
            }
        };

        try
        {
            var bringing = host.BringAsync();

            if (held)
            {
                await Task.WhenAny(tried.Task, bringing).WaitAsync(TestBound.Hang, Token);
                Assert.True(tried.Task.IsCompleted, "The hand-over ended with no rename refused.");
                Assert.Equal([Path.GetFileName(Path.GetDirectoryName(file!.Name))], host.Folders.Where(name => !name!.Contains("-tr", StringComparison.Ordinal)));
                file.Dispose();
            }

            var (reason, action) = await bringing;

            if (held)
            {
                Assert.NotNull(action);
                Assert.Equal([host.FolderName], host.Folders);
            }
            else
            {
                Assert.SkipUnless(denied, "No denial keeps this session from renaming, as one that holds Windows' right to restore files: an administrator's over ssh does.");
                Assert.Matches(@"this user may rename no folder in '[^']+': \S", reason);
                Assert.DoesNotContain(host.FolderName, host.Folders);
            }
        }
        finally
        {
            watched?.Dispose();
            file?.Dispose();
            Icacls("/remove:d", $"{Environment.UserDomainName}\\{Environment.UserName}");
        }

        bool Renames()
        {
            var (from, to) = (Directory.CreateDirectory(Path.Combine(host.Root, "asked")).FullName, Path.Combine(host.Root, "answered"));

            try
            {
                Directory.Move(from, to);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        void Icacls(params string[] asked)
        {
            using var ran = Process.Start(new ProcessStartInfo("icacls", [host.Root, .. asked]) { RedirectStandardOutput = true })!;
            var said = ran.StandardOutput.ReadToEnd();
            ran.WaitForExit();
            Assert.True(ran.ExitCode == 0, said);
        }
    }

    /// <summary>Two hand-overs of one build at once from this machine lay it once: the second waits, and takes what the first laid.</summary>
    [Fact]
    public async Task TwoHandOversAtOnce_LayItOnce()
    {
        using var host = new Home();

        var both = await Task.WhenAll(Task.Run(host.BringAsync, Token), Task.Run(host.BringAsync, Token));

        Assert.All(both, one => Assert.Null(one.Reason));
        Assert.Single(both, one => one.Action is not null);
        Assert.Equal([host.FolderName], host.Folders);
    }

    /// <summary>
    /// Once a build is laid, those this machine and user laid before it go: but the one before it, one a command that still runs here uses, though nothing of it runs on
    /// the host - and, where a process there runs from one, that. Another machine's, a folder without this tool's mark and a link are let be; what a cut left
    /// of one taken away goes with the next hand-over.
    /// </summary>
    [Fact]
    public async Task ABuildLaid_TakesAwayThoseNoLongerNeeded_AndOnlyThoseThisToolMadeForThisMachine()
    {
        using var host = new Home();
        using var pausing = Process.Start(new ProcessStartInfo(TestHost.DotnetExecutable, ["exec", TestHost.AssemblyPath, "600000"]) { Environment = { [TestHost.ChildModeVariable] = "sleep" } })!;

        try
        {
            foreach (var (name, hour) in new[] { ("before", 9), ("paused", 3), ("old", 2) })
            {
                host.Lay($"{name}-{host.By}", hour);
            }

            host.Lay("old-bbbbbbbbbbbb", 1);
            Directory.CreateDirectory(Path.Combine(host.Root, $"unmarked-{host.By}"));
            var led = Path.Combine(host.Root, "..", "led");
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(led).FullName, OwnBuildPlace.Mark), "x");
            TestLinks.DirectoryLink(Path.Combine(host.Root, $"linked-{host.By}"), led);
            host.Recorded(new OwnBuildUse(pausing.Id, new ProcessIdentity(new HostPlatform()).StampOf(pausing.Id), $"paused-{host.By}"));

            Assert.NotNull((await host.BringAsync()).Action);

            Assert.Empty(host.Warned);
            Assert.Equal(
                new[] { host.FolderName, $"before-{host.By}", $"paused-{host.By}", "old-bbbbbbbbbbbb", $"unmarked-{host.By}", $"linked-{host.By}" }.Order(StringComparer.Ordinal),
                host.Folders.Order(StringComparer.Ordinal));
            Assert.True(File.Exists(Path.Combine(led, OwnBuildPlace.Mark)));
        }
        finally
        {
            pausing.Kill();
            await pausing.WaitForExitAsync(Token);
        }

        // That command ended: what it used goes with the next build laid.
        Directory.Delete(host.Folder, recursive: true);
        Assert.NotNull((await host.BringAsync()).Action);
        Assert.DoesNotContain($"paused-{host.By}", host.Folders);
    }

    /// <summary>
    /// A build stays on the host for a run that may be taken up, though the command that drove it has ended: one paused, stopped or failed, and one whose state does not read.
    /// It goes once the run is done, or deleted.
    /// </summary>
    [Theory]
    [InlineData("Paused", true)]
    [InlineData("Stopped", true)]
    [InlineData("Failed", true)]
    [InlineData("Running", true)]
    [InlineData(null, true)]
    [InlineData("Done", false)]
    [InlineData("gone", false)]
    public async Task ABuildOfARunThatMayBeTakenUp_Stays(string? status, bool stays)
    {
        using var host = new Home();
        host.Lay($"before-{host.By}", 9);
        host.Lay($"run-{host.By}", 1);
        var run = host.Run("r1", status is "gone" ? "Paused" : status);

        if (status is "gone")
        {
            Directory.Delete(run, recursive: true);
        }

        host.Recorded(new OwnBuildUse(int.MaxValue - 7, "gone", $"run-{host.By}") { Runs = [run] });

        Assert.NotNull((await host.BringAsync()).Action);

        Assert.Empty(host.Warned);
        Assert.Equal(stays, host.Folders.Contains($"run-{host.By}"));
    }

    /// <summary>A run whose record the file system cannot look at is not told gone: the build it uses stays.</summary>
    [Fact]
    public void ABuildOfARunThatCannotBeLookedAt_Stays()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var run = Directory.CreateDirectory(temp.Combine("runs", "r1")).FullName;

        Assert.False(FlowSessions.GoesOn(harness.OrchestrationStore, harness.FileSystem, run));
        Assert.True(FlowSessions.GoesOn(harness.OrchestrationStore, new Unlooked(harness.FileSystem), run));
    }

    /// <summary>A file system whose every look at an entry the disk fails.</summary>
    private sealed class Unlooked(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string path) => throw new IOException("the disk did not answer");
    }

    /// <summary>
    /// Where a build handed to this machine keeps its own records is told by the place its assembly is in: below the folder it was laid in, one for each. A
    /// release, a tool directory and a build directory have none.
    /// </summary>
    [Theory]
    [InlineData(".dotnet/dssharness-own/1.2.0-aa-bb/.store/dssharness/1.2.0/dssharness/1.2.0/tools/net11.0/any/dssharness.dll", ".dotnet/dssharness-own/1.2.0-aa-bb/records")]
    [InlineData(".dotnet/dssharness-own/1.2.0-cc-bb/.store/dssharness.dll", ".dotnet/dssharness-own/1.2.0-cc-bb/records")]
    [InlineData(".dotnet/tools/.store/dssharness/1.2.0/dssharness.dll", null)]
    [InlineData("work/dssharness-own/1.2.0-aa-bb/dssharness.dll", null)]
    [InlineData(".dotnet/dssharness-own/dssharness.dll", null)]
    public void ABuildHandedOver_KeepsItsRecordsInItsOwnFolder(string assembly, string? expected)
    {
        using var home = new TempDirectory();

        Assert.Equal(expected is null ? null : home.Combine(expected.Split('/')), OwnBuildPlace.RecordsOf(home.Combine(assembly.Split('/'))));
        Assert.Null(OwnBuildPlace.RecordsOf(null));
    }

    /// <summary>
    /// A build on trial has a folder of its own for what every other build keeps in the account's, told by where it runs from alone; one handed over that runs
    /// below it, and nothing installed, built or merely named so.
    /// </summary>
    [Theory]
    [InlineData(".dotnet/dssharness-trial/1a2b/dssharness.dll", ".dotnet/dssharness-trial/1a2b/account")]
    [InlineData(".dotnet/dssharness-trial/1a2b/.dotnet/dssharness-own/1.2.0-aa-bb/dssharness.dll", ".dotnet/dssharness-trial/1a2b/account")]
    [InlineData(".dotnet/dssharness-own/1.2.0-aa-bb/dssharness.dll", null)]
    [InlineData(".dotnet/tools/.store/dssharness/1.2.0/dssharness.dll", null)]
    [InlineData("build/dssharness-trial/1a2b/dssharness.dll", null)]
    [InlineData(".dotnet/dssharness-trial/dssharness.dll", null)]
    public void ABuildOnTrial_KeepsTheAccountsFolderInItsOwn(string assembly, string? expected)
    {
        using var home = new TempDirectory();

        Assert.Equal(expected is null ? null : home.Combine(expected.Split('/')), OwnBuildPlace.TrialAccountOf(home.Combine(assembly.Split('/'))));
        Assert.Null(OwnBuildPlace.TrialAccountOf(null));
    }

    /// <summary>
    /// The record of what launches write in git directories, which no variable moves, is among a handed build's own too, while the locks and the trees made stay the account's.
    /// </summary>
    [Fact]
    public void ABuildHandedOver_KeepsItsRecordOfGitDirectoriesApart_AndSharesTheLocks()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var platform = HostDoubles.Platform(harness.Platform.Current, home: temp.Combine("home"), account: temp.Combine("account"));
        var account = UserState.AccountIsolationDirectory(platform)!;
        var own = temp.Combine("own");

        Assert.Equal(Path.Combine(account, GitWorkRecords.FileName), GitWorkRecords.FileIn(platform));
        Assert.Equal(Path.Combine(own, GitWorkRecords.FileName), GitWorkRecords.FileIn(platform, own));

        var records = new GitWorkRecords(harness.FileSystem, harness.Identity, GitWorkRecords.FileIn(platform, own), account: account);
        records.Record([], [temp.Combine("tree")]);
        records.MakeLocks();
        records.Made!.Add(temp.Combine("tree"), temp.Combine("lender"));

        Assert.Equal([GitWorkRecords.FileName, GitWorkRecords.LaunchesName], Directory.GetFileSystemEntries(own).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(new[] { MadeTrees.DirectoryName, GitWorkRecords.LocksName }.Order(StringComparer.Ordinal), Directory.GetFileSystemEntries(account).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>A session's run is recorded with the build it uses, whichever of the two came first, and one that uses none of one's own writes nothing.</summary>
    [Fact]
    public async Task ASessionsRun_IsRecordedWithTheBuildItUses()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = temp.Combine("own-builds.json");
        var uses = new OwnBuildUses(harness.FileSystem, harness.Identity, () => record, _ => true);
        var sessions = new FlowSessions(harness.OrchestrationStore, harness.FileSystem, harness.Identity, harness.GitClient, harness.Platform, ownBuilds: uses);
        var layout = new HarnessLayout(temp.Path, temp.Path);

        var (run, _) = await sessions.CreateAsync(layout, FlowSessionsTests.Definition(), () => ChildSweep.None, FlowService.RunCommand, FlowSessionsTests.InputGround(layout), cancellationToken: Token);

        Assert.False(File.Exists(record));
        Assert.Equal(["one"], uses.Using("one"));
        Assert.Equal([run.Directory], Assert.Single(Read()).Runs);
        uses.Took(temp.Combine("r2"));
        Assert.Equal([run.Directory, temp.Combine("r2")], Assert.Single(Read()).Runs);

        List<OwnBuildUse> Read() => JsonStateFile.Read<List<OwnBuildUse>>(harness.FileSystem, record)!;
    }

    /// <summary>A clearing is asked about the builds of its own hand-over alone, however many others are in use: on Windows it goes on a command line, which cmd bounds.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AClearing_IsToldOfItsOwnBuildsAlone(bool windows)
    {
        const string Own = "1.2.0-0123456789ab-aaaaaaaaaaaa";
        var alone = OwnBuildPlace.Clearing("aaaaaaaaaaaa", [Own], windows);
        var among = OwnBuildPlace.Clearing("aaaaaaaaaaaa", [.. Enumerable.Range(0, 100).Select(at => $"1.2.0-{at:x12}-bbbbbbbbbbbb"), Own], windows);

        Assert.Equal(alone.Arguments, among.Arguments);
        Assert.Equal(alone.Input, among.Input);
    }

    /// <summary>A clearing that fails is said and changes nothing of the answer: the build is there, and the host is used.</summary>
    [Fact]
    public async Task AClearingThatFails_IsSaid_AndTheBuildIsUsedAllTheSame()
    {
        using var host = new Home { FailsAt = "clear" };

        var (reason, action) = await host.BringAsync();

        Assert.Null(reason);
        Assert.NotNull(action);
        Assert.Equal([host.FolderName], host.Folders);
        Assert.Contains("no longer needed there could not all be taken away", Assert.Single(host.Warned), StringComparison.Ordinal);
    }

    /// <summary>A build a process on the host still runs from stays, though no command here uses it: a held run's keeper, whose command has ended.</summary>
    [Fact]
    public async Task ABuildAProcessThereRunsFrom_Stays()
    {
        using var host = new Home();
        host.Lay($"before-{host.By}", 9);
        var directory = host.Lay($"running-{host.By}", 1);
        var windows = OperatingSystem.IsWindows();
        var program = Path.Combine(directory, windows ? "dssharness.exe" : "dssharness");

        if (windows)
        {
            File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), program);
        }
        else
        {
            File.WriteAllText(program, "#!/bin/sh\nread line\n");
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        using var running = Process.Start(new ProcessStartInfo(program, windows ? ["-n", "600", "127.0.0.1"] : []) { RedirectStandardInput = true, RedirectStandardOutput = true })!;

        try
        {
            Assert.NotNull((await host.BringAsync()).Action);
            Assert.Contains($"running-{host.By}", host.Folders);
            Assert.Empty(host.Warned);
        }
        finally
        {
            running.Kill();
            await running.WaitForExitAsync(Token);
        }
    }

    /// <summary>Whoever hands a build over is told apart by the system too: Windows and its WSL, one name and one user, hand over under names of their own.</summary>
    [Fact]
    public void TwoSystemsOfOneMachine_HandOverUnderNamesOfTheirOwn()
    {
        var connection = new HostConnection { Host = HostId.Ssh("box"), Address = "box.invalid", User = "u" };

        string By(string system)
        {
            var identity = Substitute.For<IProcessIdentity>();
            identity.CurrentSystem.Returns(system);

            return new OwnBuildUses(new HarnessFactory().FileSystem, identity, () => "unused", _ => false).By(connection);
        }

        Assert.NotEqual(By("machine"), By("machine/root"));
        Assert.Equal(By("machine"), By("machine"));
    }

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static void Pack(string path, byte[] assembly, bool signed)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var entry = archive.CreateEntry("tools/net11.0/any/dssharness.dll").Open())
        {
            entry.Write(assembly);
        }

        if (signed)
        {
            archive.CreateEntry(".signature.p7s");
        }
    }

    /// <summary>A host's home on this machine, whose own shell runs what it is asked for real.</summary>
    private sealed class Home : IDisposable
    {
        private readonly TempDirectory _temp = new();
        private readonly HarnessFactory _harness = new();

        public Home()
        {
            Directory.CreateDirectory(_temp.Combine("home"));

            // Every byte there is, line ends of both kinds among them, over more than one piece of the copy.
            var package = _temp.Combine("own.nupkg");
            File.WriteAllBytes(package, [.. Enumerable.Range(0, 200_000).Select(at => (byte)(at * 7 / 3))]);
            Build = new OwnBuild(package, Version, Hash(File.ReadAllBytes(package)));
        }

        public OwnBuild Build { get; }

        /// <summary>The step that fails; null where none does.</summary>
        public string? FailsAt { get; set; }

        /// <summary>Run with a hand-over's folder just before the build in it is named; null where nothing is.</summary>
        public Action<string>? BeforeNaming { get; set; }

        public List<string> Ran { get; } = [];

        public List<string> Warned { get; } = [];

        /// <summary>Whether the package the build was installed from was, byte for byte, the one here.</summary>
        public bool Received { get; private set; }

        public string Root => _temp.Combine("home", ".dotnet", "dssharness-own");

        public string Folder => Path.Combine(Root, FolderName);

        public string By => Uses().By(Connection);

        public string FolderName => Build.FolderOf(By);

        /// <summary>The names of the folders there.</summary>
        public IEnumerable<string?> Folders => Directory.GetDirectories(Root).Select(Path.GetFileName);

        private HostConnection Connection => new() { Host = HostId.Ssh("box"), Address = _temp.Path, User = "u" };

        /// <summary>Lays a build named <paramref name="name"/> there, as one laid <paramref name="hour"/> hours into a day long gone.</summary>
        public string Lay(string name, int hour)
        {
            var directory = Directory.CreateDirectory(Path.Combine(Root, name)).FullName;
            File.WriteAllText(Path.Combine(directory, OwnBuildPlace.Mark), "x");
            File.SetLastWriteTimeUtc(Path.Combine(directory, OwnBuildPlace.Mark), new DateTime(2020, 1, 2, hour, 0, 0, DateTimeKind.Utc));

            return directory;
        }

        /// <summary>Records <paramref name="use"/> as the command it names does.</summary>
        public void Recorded(OwnBuildUse use) => JsonStateFile.Write<List<OwnBuildUse>>(_harness.FileSystem, _temp.Combine("own-builds.json"), [use], Token);

        private OwnBuildUses Uses() => new(_harness.FileSystem, new ProcessIdentity(new HostPlatform()), () => _temp.Combine("own-builds.json"), directory => FlowSessions.GoesOn(_harness.OrchestrationStore, _harness.FileSystem, directory));

        /// <summary>Keeps a run that stands at <paramref name="status"/>, or one whose state does not read, and answers its directory.</summary>
        public string Run(string name, string? status)
        {
            var run = new OrchestratorLayout(name, _temp.Combine("runs", name));
            Directory.CreateDirectory(run.Directory);

            if (status is null)
            {
                File.WriteAllText(run.FlowFile, "{");
            }
            else
            {
                _harness.OrchestrationStore.WriteFlow(run, new FlowFile(2, name, "flow", "digest", new Dictionary<string, string>(), status, new FlowBudgetRecord(0, 0, 0), 0, [], [], DateTimeOffset.UnixEpoch));
            }

            return run.Directory;
        }

        public Task<(string? Reason, string? Action)> BringAsync()
            => new OwnBuildHandOver(AnswerAsync, _harness.FileSystem, Uses(), Warned.Add).BringAsync(Build, Connection, OperatingSystem.IsWindows(), Token);

        public void Dispose() => _temp.Dispose();

        private async Task<ProcessResult> AnswerAsync(OwnBuildAsk asked, ChildInput input, string doing, CancellationToken cancellationToken)
        {
            lock (Ran)
            {
                Ran.Add(asked.Program);
            }

            // Every word is one a command line sent to a host carries as it is.
            Assert.All([asked.Program, .. asked.Arguments], word => Assert.True(RemoteCommandLine.IsLiteral(word, OperatingSystem.IsWindows() ? RemoteShell.PowerShell : RemoteShell.Standard), word));

            if (asked.Program == "dotnet")
            {
                return Install([.. asked.Arguments]);
            }

            if (asked.Arguments is ["--version"])
            {
                return FailsAt == "start" ? HostResults.Failed(150, "no .NET") : HostResults.Ok(File.ReadAllText(Path.Combine(_temp.Combine("home"), asked.Program)) + "\n");
            }

            if (FailsAt == "clear" && Directory.Exists(Folder))
            {
                return HostResults.Failed(1, "no right");
            }

            // The step after the first start is the naming.
            if (BeforeNaming is { } before && Ran.Count > 1 && Ran[^2].EndsWith(ToolPackage.ProgramOn(OperatingSystem.IsWindows()), StringComparison.Ordinal))
            {
                before(Directory.GetDirectories(Root, $"coming-{By}-*").Single());
            }

            var start = new ProcessStartInfo(asked.Program, asked.Arguments) { WorkingDirectory = _temp.Combine("home"), RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            using var whole = new MemoryStream();
            input.WriteTo(whole);
            var length = (int)whole.Length;
            process.StandardInput.BaseStream.Write(whole.GetBuffer(), 0, FailsAt == "cut" && length == new FileInfo(Build.Package).Length ? length / 2 : length);
            process.StandardInput.Close();
            await process.WaitForExitAsync(cancellationToken);

            return new ProcessResult(process.ExitCode, await output, await error, TimeSpan.Zero, TimedOut: false);
        }

        /// <summary>What <c>dotnet tool install</c> does, as far as this is concerned: its program and its store, in the directory it is given.</summary>
        private ProcessResult Install(string[] arguments)
        {
            Assert.Equal(["tool", "install", "--tool-path", arguments[3], "DssHarness", "--version", Version, "--source", arguments[8]], arguments);
            var directory = Path.Combine(_temp.Combine("home"), arguments[3]);
            Received = File.ReadAllBytes(Path.Combine(_temp.Combine("home"), arguments[8], $"DssHarness.{Version}.nupkg")).AsSpan().SequenceEqual(File.ReadAllBytes(Build.Package));

            if (FailsAt == "install")
            {
                return HostResults.Failed(1, "no room");
            }

            Directory.CreateDirectory(Path.Combine(directory, ".store"));
            File.WriteAllText(Path.Combine(directory, OperatingSystem.IsWindows() ? "dssharness.exe" : "dssharness"), Version);

            return HostResults.Ok("done");
        }
    }
}
