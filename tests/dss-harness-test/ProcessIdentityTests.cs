using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// What tells one process from the next holder of its id. This is what a lock, a log claim and a
/// heavy-leg slot record, and the one rule it must keep is that no clock that steps is in it: a host
/// this tool serves steps its clock forward by about 25 seconds every few seconds, and a stamp that
/// moved with it would make every live holder on that host read as dead at once.
/// </summary>
public sealed class ProcessIdentityTests
{
    /// <summary>
    /// Two WSL distributions imported from one export share their <c>machine-id</c>, and are two systems: each one's identity
    /// carries the identifier its root file system gives itself, which each import has of its own, so a holder of one is
    /// never judged by the other's process table - an ended id of the other's stands - though WSL attached both, at their
    /// starts, as one device. Every process of one distribution reads that alike, whatever started it - an ssh session,
    /// <c>sudo</c>, <c>cron</c> - and so does one after a restart that attached its root as another device, so they are
    /// one system, each taking back the others' ended holds; told by the device, a record of the earlier start was
    /// another system's to the later one. A Linux system WSL's marks do not name, and Windows, are the machine id alone.
    /// </summary>
    [Fact]
    public void TwoWslDistributionsSharingOneMachineId_AreTwoSystems_AndEachDistributionsProcessesOne_ThroughEveryRestart()
    {
        var shared = new MachineIdentity("0f1e2d3c4b5a69788796a5b4c3d2e1f0", null);
        var linux = Substitute.For<IHostPlatform>();
        linux.Current.Returns(PlatformId.Linux);
        linux.MachineId.Returns(shared);
        var windows = Substitute.For<IHostPlatform>();
        windows.Current.Returns(PlatformId.Windows);
        windows.MachineId.Returns(shared);
        var disk = new HarnessFactory().FileSystem;
        static string Mounted(string root)
            => "1 0 0:1 / / rw - rootfs rootfs rw\n"
                + $"25 1 8:48 / / rw,relatime shared:1 - ext4 {root} rw,discard,errors=remount-ro,data=ordered\n"
                + "70 25 0:70 / /mnt/d rw,noatime - 9p drvfs rw,aname=drvfs;path=D:\\;uid=1000\n";
        ProcessIdentity In(IHostPlatform platform, string mounts, string root, string? marker = WslKernel.InteropMarker)
            => new(platform, new WindowsDriveMountsTests.Kernel(disk, mounts, marker, stateDirectory: false, rootId: () => root));

        var ubuntu = In(linux, Mounted("/dev/sdc"), "3d1f0a7c9e2b4d68");
        var overSsh = In(linux, Mounted("/dev/sdc"), "3d1f0a7c9e2b4d68");
        var restarted = In(linux, Mounted("/dev/sdd"), "3d1f0a7c9e2b4d68");
        var clone = In(linux, Mounted("/dev/sdc"), "a5e7c3b1d9f20846");

        Assert.Equal("0f1e2d3c4b5a69788796a5b4c3d2e1f0/3d1f0a7c9e2b4d68", ubuntu.CurrentSystem);
        Assert.Equal(ubuntu.CurrentSystem, overSsh.CurrentSystem);
        Assert.False(overSsh.Stands(Environment.MachineName, int.MaxValue - 11, "never-started", ubuntu.CurrentSystem));
        Assert.Equal(ubuntu.CurrentSystem, restarted.CurrentSystem);
        Assert.False(restarted.Stands(Environment.MachineName, int.MaxValue - 11, "never-started", ubuntu.CurrentSystem));
        Assert.NotEqual(ubuntu.CurrentSystem, clone.CurrentSystem);
        Assert.False(clone.IsHere(Environment.MachineName, ubuntu.CurrentSystem));
        Assert.True(clone.Stands(Environment.MachineName, int.MaxValue - 11, "never-started", ubuntu.CurrentSystem));
        Assert.Equal(shared.Id, In(linux, "25 1 259:2 / / rw,relatime - ext4 /dev/nvme0n1p2 rw\n", "3d1f0a7c9e2b4d68", marker: null).CurrentSystem);
        Assert.Equal(shared.Id, In(windows, Mounted("/dev/sdc"), "3d1f0a7c9e2b4d68").CurrentSystem);
    }

    /// <summary>
    /// A WSL distribution whose root file system will not give its identifier, and a Linux system none of WSL's other marks
    /// names whose table of mounts cannot be read - the last mark that would say - have no identity to record: each ends as
    /// a file failure the harness met (16), the end of every run, in words that name what was asked - the root's identifier,
    /// with the system's words of why, or the table - never told by the <c>machine-id</c> alone, which reads a
    /// distribution's records as its clone's and its clone's as its own. A record read under its claim says it in those
    /// words, never as its claim's failure: raised as the system's bare words, the claim's catch said them as its own.
    /// </summary>
    [Fact]
    public void ASystemWhoseIdentityCannotBeRead_EndsAsAFileFailure_NeverAsTheMachineIdAlone()
    {
        var linux = Substitute.For<IHostPlatform>();
        linux.Current.Returns(PlatformId.Linux);
        linux.MachineId.Returns(new MachineIdentity("0f1e2d3c4b5a69788796a5b4c3d2e1f0", null));
        var disk = new HarnessFactory().FileSystem;
        var unanswered = new ProcessIdentity(linux, new WindowsDriveMountsTests.Kernel(
            disk, "25 1 8:48 / / rw,relatime - ext4 /dev/sdc rw\n", WslKernel.InteropMarker, stateDirectory: false, rootId: () => throw new IOException("'/': Function not implemented")));
        var unlisted = new ProcessIdentity(linux, new Unlisted(disk));

        const string untold = "This system's identity - which tells it from the other systems of its machine - cannot be told: ";
        var rootUnread = untold + "the identifier of its root file system ('/') could not be read: '/': Function not implemented.";
        var rootFailure = Assert.Throws<HarnessException>(() => unanswered.CurrentSystem);
        var tableFailure = Assert.Throws<HarnessException>(() => unlisted.CurrentSystem);
        using var temp = new TempDirectory();
        var record = temp.Combine("record.json");
        using var mutex = SystemsClaimTests.MutexOf(record);
        var claimed = Assert.Throws<HarnessException>(() => new SystemsClaim(disk, unanswered).Take(mutex, _ => { }, TimeProvider.System, TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.FileFailed, true, rootUnread), (rootFailure.ExitCode, rootFailure.EndsEveryRun, rootFailure.Message));
        Assert.Equal(
            (HarnessExit.FileFailed, true, untold + $"what is mounted here could not be read from '{WindowsDriveMounts.MountsFile}', and none of WSL's other marks is here, so whether it is a WSL distribution cannot be told."),
            (tableFailure.ExitCode, tableFailure.EndsEveryRun, tableFailure.Message));
        Assert.Equal(rootUnread, claimed.Message);
    }

    /// <summary>The real file system, except that what is mounted cannot be read and none of WSL's marks is there.</summary>
    private sealed class Unlisted(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => path == WindowsDriveMounts.MountsFile ? throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.") : base.OpenRead(path);

        public override bool FileExists(string path)
            => path is not (WslKernel.InteropMarker or WslKernel.LateInteropMarker) && base.FileExists(path);

        public override bool DirectoryExists(string path)
            => path != WslKernel.StateDirectory && base.DirectoryExists(path);
    }

    /// <summary>
    /// A process that cannot ask after those outside its isolation never takes one recorded there for ended, nor one of another isolation, though its own table holds no such id: each stands,
    /// said to run outside this isolation. From outside, one recorded inside an isolation is told by the id it has here: running while that process does, ended where none is it.
    /// </summary>
    [Fact]
    public void AProcessThatCannotBeAskedAfter_IsNeverTakenForEnded()
    {
        var platform = new HostPlatform();
        var outside = new ProcessIdentity(platform, view: new View(null, [Environment.ProcessId]));
        var inside = new ProcessIdentity(platform, view: new View("7", []));
        var beside = new ProcessIdentity(platform, view: new View("8", []));
        const int nobody = int.MaxValue - 7;

        Assert.Equal((outside.CurrentSystem + "~7", outside.CurrentSystem + "~8"), (inside.CurrentSystem, beside.CurrentSystem));
        Assert.False(outside.Stands(outside.CurrentMachine, nobody, "gone", outside.CurrentSystem));
        Assert.True(inside.Stands(outside.CurrentMachine, nobody, "gone", outside.CurrentSystem));
        Assert.True(inside.Stands(outside.CurrentMachine, nobody, "gone", beside.CurrentSystem));
        Assert.False(inside.Stands(outside.CurrentMachine, nobody, "gone", inside.CurrentSystem));
        Assert.Equal($"pid {nobody} outside this isolation", inside.Name(outside.CurrentMachine, nobody, outside.CurrentSystem));
        Assert.Contains("runs outside the isolation this runs in", inside.ElsewhereNote(outside.CurrentMachine, outside.CurrentSystem, WayOut.ForceLock), StringComparison.Ordinal);

        Assert.True(outside.Stands(outside.CurrentMachine, 2, outside.Current, inside.CurrentSystem));
        Assert.False(outside.Stands(outside.CurrentMachine, 2, "gone", inside.CurrentSystem));
        Assert.True(outside.Stands(outside.CurrentMachine, 2, "gone", "another system~7"));
        Assert.Equal("pid 2 inside an isolation", outside.Name(outside.CurrentMachine, 2, inside.CurrentSystem));
    }

    /// <summary>A process inside an isolation is known outside by the first of the ids its status names, asked by the last; one of the reader's own table is none such.</summary>
    [Theory]
    [InlineData("Name:\tsh\nNSpid:\t469\t2\nThreads:\t1\n", 2, 469)]
    [InlineData("Name:\tsh\nNSpid:\t469\t31\t2\n", 2, 469)]
    [InlineData("Name:\tsh\nNSpid:\t469\t2\n", 469, null)]
    [InlineData("Name:\tsh\nNSpid:\t2\n", 2, null)]
    [InlineData("", 2, null)]
    public void AProcessInsideAnIsolation_IsKnownOutsideByItsFirstId(string status, int named, int? here)
        => Assert.Equal(here, ProcessView.IdHere(status, named));

    /// <summary>
    /// A process whose status cannot be read is never passed over as one that ended, for it may be the one asked after: none is told then. One gone since it was listed, before its file is
    /// opened or once it is, is no process any more.
    /// </summary>
    [Fact]
    public void AStatusThatCannotBeRead_LeavesTheProcessUntold_AndOneGoneSinceIsNone()
    {
        using var temp = new TempDirectory();

        foreach (var name in new[] { "469", "470", "self" })
        {
            Directory.CreateDirectory(temp.Combine(name));
        }

        IReadOnlyList<int>? Read(Exception? other, long owner = 1000) => ProcessView.Among(
            temp.Path,
            2,
            "7-1000",
            new ProcessView.Published(path => Path.GetFileName(Path.GetDirectoryName(path)) == "469" ? "NSpid:\t469\t2\n" : throw other!, _ => "7", _ => owner));

        Assert.Equal([469], Read(new FileNotFoundException()));
        Assert.Equal([469], Read(new IOException("No such process", ProcessView.NoSuchProcess)));
        Assert.Null(Read(new IOException("Too many open files", 24)));
        Assert.Null(Read(new UnauthorizedAccessException()));

        // Another user's is no process of an isolation of this one's: a system may show nobody another user's.
        Assert.Equal([469], Read(new UnauthorizedAccessException(), owner: 0));
    }

    /// <summary>
    /// Two isolations number their processes alike and may begin in one tick: a process recorded in one is never taken for the other's of the same id, told apart by the table the
    /// record names. One whose table cannot be read, or a record that names none, is not told; another user's of that id, a container's say, whose table is hidden, is passed over.
    /// </summary>
    [Fact]
    public void TwoIsolationsProcessesOfOneId_AreToldApartByTheirTables()
    {
        using var temp = new TempDirectory();

        foreach (var name in new[] { "469", "570" })
        {
            Directory.CreateDirectory(temp.Combine(name));
        }

        IReadOnlyList<int>? Read(string view, Func<string, string?>? table = null, long owner = 1000) => ProcessView.Among(
            temp.Path,
            5,
            view,
            new ProcessView.Published(
                path => $"NSpid:\t{Path.GetFileName(Path.GetDirectoryName(path))}\t5\n",
                table ?? (directory => Path.GetFileName(directory) == "469" ? "71" : "72"),
                directory => Path.GetFileName(directory) == "469" ? 1000 : owner));

        Assert.Equal([469], Read("71-1000"));
        Assert.Equal([570], Read("72-1000"));
        Assert.Equal([], Read("73-1000"));
        Assert.Equal([], Read("71-1000", _ => null));

        string? Hidden(string directory) => Path.GetFileName(directory) == "469" ? "71" : throw new UnauthorizedAccessException();
        Assert.Null(Read("71-1000", Hidden));
        Assert.Equal([469], Read("71-1000", Hidden, owner: 0));
        Assert.Null(Read("71"));
    }

    /// <summary>
    /// A process recorded inside an isolation is ended from outside by the id it has here, never by the one its record names, which is another's here; one that ended is
    /// already gone, and one of another view is left as it is.
    /// </summary>
    [Fact]
    public async Task AProcessInsideAnIsolation_IsEndedFromOutsideByItsIdHere()
    {
        var platform = new HostPlatform();
        using var running = Process.Start(TestHost.StartOf(TestHost.ChildRequest("sleep", "300000")))!;

        try
        {
            var outside = new ProcessIdentity(platform, view: new View(null, [running.Id]));
            var system = outside.CurrentSystem + "~7";
            var ended = new List<int>();

            Task<ProcessEnding> EndAsync(IProcessIdentity identity, string? stamp) => identity.EndWhereItStandsWithAsync(
                identity.CurrentMachine, 2, stamp, system, TimeSpan.FromMinutes(1), (id, _) => { ended.Add(id); return Task.CompletedTask; }, TestContext.Current.CancellationToken);

            Assert.Equal(ProcessEnded.Ended, (await EndAsync(outside, outside.StampOf(running.Id))).How);
            Assert.Equal([running.Id], ended);
            Assert.Equal(ProcessEnded.AlreadyGone, (await EndAsync(outside, "gone")).How);
            Assert.Equal(ProcessEnded.Elsewhere, (await EndAsync(new ProcessIdentity(platform, view: new View("8", [running.Id])), outside.StampOf(running.Id))).How);
            Assert.Single(ended);
        }
        finally
        {
            running.Kill();
            await running.WaitForExitAsync(TestContext.Current.CancellationToken);
        }
    }

    /// <summary>What a test says a process can ask after.</summary>
    internal sealed class View(string? own, IReadOnlyList<int> here) : IProcessView
    {
        public string? Own => own;

        public IReadOnlyList<int>? Here(int processId, string view) => here;
    }

    [Fact]
    public void ThisProcess_IsAliveUnderItsOwnStamp()
    {
        var identity = Identity();

        Assert.True(identity.IsAlive(identity.CurrentId, identity.Current));
    }

    [Fact]
    public void ThisProcessesId_UnderAnotherStamp_IsNotThisProcess()
    {
        // A recycled id: something live carries it, and it is not what recorded the stamp.
        var identity = Identity();

        Assert.False(identity.IsAlive(identity.CurrentId, "a-stamp-no-process-here-carries"));
    }

    [Fact]
    public void AnIdNothingCarries_IsNotAlive()
    {
        Assert.False(Identity().IsAlive(int.MaxValue - 1, "anything at all"));
    }

    /// <summary>
    /// An id recorded by something that could not be told apart from a later holder of it is read as
    /// alive while anything carries it: taking what a live process holds is the worse mistake.
    /// </summary>
    [Fact]
    public void AnIdRecordedWithNoStamp_IsReadAsAlive_WhileSomethingCarriesIt()
    {
        var identity = Identity();

        Assert.True(identity.IsAlive(identity.CurrentId, null));
        Assert.False(identity.IsAlive(int.MaxValue - 1, null));
    }

    /// <summary>
    /// The regression this class exists for. Linux publishes a start time in ticks since boot, and
    /// the wall clock cannot move those. Adding a boot time to them — which is what both the process
    /// table and .NET's own <c>Process.StartTime</c> once did here, and what <c>ps lstart</c> still
    /// does — puts the clock back in and hands every live process a new identity when it steps.
    /// </summary>
    [Fact]
    public void OnLinux_TheStampIsBootAndTicks_WithNoClockInIt()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux publishes ticks since boot; see the start-time test.");

        var stat = File.ReadAllText($"/proc/{Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}/stat");
        var ticks = ProcStat.Number(ProcStat.FieldsAfterName(stat), ProcStat.StartTicksField);
        var boot = File.ReadAllText(ProcStat.BootIdPath).Trim();

        Assert.NotNull(ticks);
        Assert.Equal($"{boot}:{ticks!.Value.ToString(CultureInfo.InvariantCulture)}", Identity().Current, StringComparer.Ordinal);
    }

    /// <summary>
    /// Windows and macOS record the start time once, when the process is created, and never work it
    /// out again — so it is already clock-proof. It is kept as the ticks the runtime hands it over in,
    /// never turned back into an instant, so a stamp an earlier build recorded is still read as this
    /// build's; a time zone that changed since is OffLinux_AStartReadUnderAnotherTimeZone_IsStillThisProcess's.
    /// </summary>
    [Fact]
    public void OffLinux_TheStampIsTheRecordedStartTicks_WithNoConversion()
    {
        Assert.SkipWhen(OperatingSystem.IsLinux(), "Linux works its start time out from boot; see the boot-and-ticks test.");

        using var current = System.Diagnostics.Process.GetCurrentProcess();

        Assert.Equal(
            current.StartTime.Ticks.ToString(CultureInfo.InvariantCulture),
            Identity().Current,
            StringComparer.Ordinal);
    }

    /// <summary>
    /// A machine whose time zone changed - a laptop set by where it is - reads a live process's start in its new zone,
    /// apart from the one recorded by whole quarter hours; that is still the process that recorded it, and a holder it
    /// names is never taken for one that has gone. A start apart by anything else is another process's.
    /// </summary>
    [Fact]
    public void OffLinux_AStartReadUnderAnotherTimeZone_IsStillThisProcess()
    {
        Assert.SkipWhen(OperatingSystem.IsLinux(), "Linux's stamp holds no time of day; see the boot-and-ticks test.");

        var identity = Identity();
        var ticks = long.Parse(identity.Current!, CultureInfo.InvariantCulture);

        Assert.True(identity.IsAlive(Environment.ProcessId, (ticks - TimeSpan.FromHours(3).Ticks).ToString(CultureInfo.InvariantCulture)));
        Assert.True(identity.IsAlive(Environment.ProcessId, (ticks + TimeSpan.FromMinutes(345).Ticks).ToString(CultureInfo.InvariantCulture)));
        Assert.False(identity.IsAlive(Environment.ProcessId, (ticks - TimeSpan.FromHours(3).Ticks + 1).ToString(CultureInfo.InvariantCulture)));
        Assert.False(identity.IsAlive(Environment.ProcessId, (ticks - TimeSpan.FromHours(27).Ticks).ToString(CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void TheStamp_IsTheSameEveryTimeItIsRead()
    {
        var identity = Identity();
        var first = identity.Current;

        Assert.Equal(first, Identity().Current, StringComparer.Ordinal);
        Assert.Equal(first, identity.Current, StringComparer.Ordinal);
    }

    /// <summary>
    /// On Windows a process this user may not open - a service's, one started elevated - is still told apart by its start,
    /// read from the list Windows keeps of every process, and read exactly as the runtime reads an open one's: an id a dead
    /// holder left, taken since by such a process, is never read as that holder, and the process itself still is.
    /// </summary>
    [Fact]
    public void OnWindows_AProcessThisUserMayNotOpen_IsStillToldApartByItsStart()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows lists every process's start for whoever asks.");

        using (var current = Process.GetCurrentProcess())
        {
            Assert.Equal(current.StartTime.Ticks, SystemProcessList.StartTicks(current.Id));
        }

        var closed = Unopenable();

        Assert.SkipWhen(closed is null, "Every process here lets this one open it, as it does a process running elevated.");

        var identity = Identity();
        var start = SystemProcessList.StartTicks(closed.Value)!.Value;

        Assert.True(identity.IsAlive(closed.Value, start.ToString(CultureInfo.InvariantCulture)));
        Assert.False(identity.IsAlive(closed.Value, (start - 1).ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>A long-lived process this one may not open, where there is one: a service host's, preferably.</summary>
    private static int? Unopenable()
    {
        var processes = Process.GetProcesses();

        try
        {
            return processes
                .Where(process => process.Id > 4)
                .OrderBy(process => process.ProcessName is "services" or "wininit" or "lsass" ? 0 : 1)
                .FirstOrDefault(process =>
                {
                    try
                    {
                        _ = process.StartTime;
                        return false;
                    }
                    catch (Win32Exception)
                    {
                        return true;
                    }
                    catch (InvalidOperationException)
                    {
                        return false;
                    }
                })?.Id;
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    /// <summary>
    /// Windows' list of every process is read again, into the room it says it needs, for as long as it says the list
    /// outgrew the room it was given - twenty times over here, on a machine starting processes fast - and the start it
    /// holds is found: no count of tries leaves it unread, as eight once did. A status that is no such word is the list's
    /// answer at once. Read through a stand-in for the system's call, so the walk of the list is held on every system.
    /// </summary>
    [Fact]
    public void TheProcessList_RetriesWhileTheOsSaysMismatch()
    {
        var created = new DateTime(2026, 11, 19, 8, 30, 0, DateTimeKind.Utc).ToFileTimeUtc();
        var rooms = new List<int>();

        int Read(IntPtr list, int length, out int needed)
        {
            rooms.Add(length);
            needed = length + 4096;

            if (rooms.Count <= 20)
            {
                return SystemProcessList.LengthMismatch;
            }

            // One entry, the last: no next, the id asked for, and its creation time.
            System.Runtime.InteropServices.Marshal.WriteInt32(list, 0);
            System.Runtime.InteropServices.Marshal.WriteIntPtr(list, SystemProcessList.IdOffset, 4242);
            System.Runtime.InteropServices.Marshal.WriteInt64(list, SystemProcessList.CreateTimeOffset, created);

            return 0;
        }

        Assert.Equal(DateTime.FromFileTime(created).Ticks, SystemProcessList.StartTicks(4242, Read));
        Assert.Equal(21, rooms.Count);

        // Each room what the one before was said to need, and the room for growth beside it.
        Assert.All(rooms.Zip(rooms.Skip(1)), pair => Assert.Equal(pair.First + 4096 + SystemProcessList.GrowthRoom, pair.Second));

        rooms.Clear();
        Assert.Null(SystemProcessList.StartTicks(4242, (IntPtr _, int length, out int needed) =>
        {
            rooms.Add(length);
            needed = 0;
            return unchecked((int)0xC0000022);
        }));
        Assert.Single(rooms);
    }

    /// <summary>
    /// Every record of a process another may judge is judged whole, by the system it records where it records one: one of
    /// another system under this machine's name stands, named as that system's, and is never ended from here; one of this
    /// system under any name is judged by this system's process table; one that records none by its machine's name, as a
    /// build before systems were recorded wrote. Two records name one system by the systems both record, else by names.
    /// </summary>
    [Fact]
    public async Task EveryRecordOfAProcess_IsJudgedByTheSystemItRecords()
    {
        var identity = Identity();
        var (machine, system, gone) = (identity.CurrentMachine, identity.CurrentSystem, int.MaxValue - 1);
        IRecordedProcess[] Records(string name, string? its) =>
        [
            new LogOwner(name, gone, "r", DateTimeOffset.UnixEpoch, "s") { System = its },
            new LockHolder(name, gone, "r", DateTimeOffset.UnixEpoch, "test", "s") { System = its },
            new ClaimHolder(name, gone, "s", its ?? "unrecorded"),
            new DssHarness.Core.Sync.HistoryPacks.Owner(name, gone, "s") { System = its },
            new DssHarness.Core.Runs.RunStopRequest(DssHarness.Core.Runs.RunStopRequest.Version, DateTimeOffset.UnixEpoch, name, gone, "s") { System = its },
            new DssHarness.Core.Git.GitWorkRecord(name, gone, "s", [], null, its),
            new DssHarness.Core.Orchestration.ChildSessionOwner(name, gone, "s") { System = its },
            new DssHarness.Core.Orchestration.Flow.RunOwner(name, gone, DateTimeOffset.UnixEpoch, "s", its),
            new DssHarness.Core.Hosts.HostRunAsker(name, gone, "s", its),
        ];

        foreach (var other in Records(machine, "another-system"))
        {
            Assert.Equal(
                (true, false, $"pid {gone} in another system", ProcessEnded.Elsewhere),
                (identity.Stands(other), identity.IsHere(other), identity.Name(other), (await identity.EndWhereItStandsAsync(other, TimeSpan.Zero, TestContext.Current.CancellationToken)).How));
        }

        foreach (var own in Records("a-name-this-machine-once-had", system))
        {
            Assert.Equal((false, true, $"pid {gone}"), (identity.Stands(own), identity.IsHere(own), identity.Name(own)));
        }

        // A claim on the record of holds always records its system.
        foreach (var (named, elsewhere) in Records(machine, null).Where(record => record is not ClaimHolder).Zip(Records("another-machine", null).Where(record => record is not ClaimHolder)))
        {
            Assert.Equal((false, $"pid {gone}"), (identity.Stands(named), identity.Name(named)));
            Assert.Equal((true, $"pid {gone} on another machine"), (identity.Stands(elsewhere), identity.Name(elsewhere)));
        }

        // A flow's owner records the system its engine runs on.
        var harness = new HarnessFactory();
        Assert.Equal(
            (machine, system),
            (new DssHarness.Core.Orchestration.Flow.ProcessOwner(new DssHarness.Core.Orchestration.OrchestrationStore(harness.FileSystem, harness.Output), identity).Mine() is var mine
                ? (mine.Machine, mine.System)
                : default));

        Assert.Equal(
            (false, true, true, true),
            (ProcessHolders.SameSystem(Records(machine, "a")[0], Records(machine, "b")[0]),
                ProcessHolders.SameSystem(Records(machine, "a")[0], Records(machine.ToUpperInvariant(), "A")[0]),
                ProcessHolders.SameSystem(Records(machine, null)[0], Records(machine.ToLowerInvariant(), "b")[0]),
                ProcessHolders.SameSystem(Records(machine, "a")[0], Records(machine, "a")[0])));
    }

    /// <summary>
    /// A flow's owner naming this process's id on this system under another stamp - an engine that ended with its owner file
    /// standing, whose id this process then got - is not this very process: the owner reads it as another's
    /// (ProcessOwner.IsMine, which a run's resume asks of its owner and of the session a request was handed to, and a side
    /// task's owner of its own), and this process's own record as its own. Red where an owner is read as this process's by
    /// its id alone: a request handed to the ended engine read as left here, and its run's owner as this one.
    /// </summary>
    [Fact]
    public void AFlowsOwnerNamingThisProcesssIdUnderAnotherStamp_IsNotThisProcesssOwn()
    {
        var identity = Identity();
        Assert.SkipWhen(identity.Current is null, "This system gives a process no stamp, so an ended process of this id cannot be told from this one.");
        var harness = new HarnessFactory();
        var owner = new DssHarness.Core.Orchestration.Flow.ProcessOwner(new DssHarness.Core.Orchestration.OrchestrationStore(harness.FileSystem, harness.Output), identity);
        var mine = owner.Mine();

        Assert.Equal((true, false), (owner.IsMine(mine), owner.IsMine(mine with { Stamp = "stamp-of-an-ended-engine" })));
    }

    private static IProcessIdentity Identity() => new ProcessIdentity(new HostPlatform());
}
