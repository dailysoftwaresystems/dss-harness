using System.Globalization;
using System.Runtime.InteropServices;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>How a machine's process table is read where another program has to be asked for it.</summary>
public sealed class ProcessTableTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// What a stop of the program a table is read through could not reach or end - each of the two readings of ps on
    /// macOS, the one system whose table is read through a program - is said under the tool, naming the reading, once each
    /// (<see cref="UnreachedSaying"/>).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatAStopOfTheTablesReaderCouldNotReachOrEnd_IsSaidNamingTheReading(bool stopped)
    {
        var harness = new HarnessFactory();

        var (said, _) = await UnreachedSaid.ByAsync(
            harness,
            stopped,
            (stop, token) => new ProcessTable(HostDoubles.Platform(PlatformId.MacOs), UnreachingRunner.For(stop), new ScriptedKernel(), harness.Output).ReadAsync(token));

        string[] names = stopped
            ? ["'ps -A -ww -o pid=,comm=' reading the process table"]
            : ["'ps -A -ww -o pid=,comm=' reading the process table", "'ps -A -ww -o pid=,ppid=,lstart=,args=' reading the process table"];

        Assert.Equal([.. names.Select(name => UnreachedSaid.Warned(DssHarness.Core.Hosts.ToolPackage.Command, name))], said);
    }

    /// <summary>
    /// On macOS a process is named by the program it runs, read from a listing that holds the program alone: the path of
    /// a program may hold a space, and in the listing that carries the command line nothing says where the program ends.
    /// Named by the first word of that line, a tool kept under a volume whose name holds a space was a process called
    /// by half of that name, and an update of the tool did not count it as running. A process that started between the
    /// two listings is in one of them only, and is named by its line's first word.
    /// </summary>
    [Fact]
    public async Task OnMacOs_AProcessIsNamedByItsProgram_WhateverSpacesThePathToItHolds()
    {
        var ps = new ScriptedPs
        {
            Programs = """
                  501 /Volumes/My Disk/tools/dssharness
                  502 -zsh
                  504 /Applications/Some Editor.app/Contents/MacOS/Some Editor
                """,
            Lines = """
                  501     1 Mon Oct  5 10:00:00 2026 /Volumes/My Disk/tools/dssharness run ci --legs native
                  502   501 Mon Oct  5 10:00:01 2026 -zsh
                  503   501 Mon Oct  5 10:00:02 2026 /opt/homebrew/bin/ninja -C out
                  504     1 Mon Oct  5 10:00:03 2026 /Applications/Some Editor.app/Contents/MacOS/Some Editor
                """,
        };

        var reading = await new ProcessTable(HostDoubles.Platform(PlatformId.MacOs), ps, new ScriptedKernel()).ReadAsync(Token);

        Assert.Null(reading.Degraded);
        Assert.Equal(
            [
                (501, (int?)1, "dssharness", "/Volumes/My Disk/tools/dssharness run ci --legs native"),
                (502, 501, "-zsh", "-zsh"),
                (503, 501, "ninja", "/opt/homebrew/bin/ninja -C out"),
                (504, 1, "Some Editor", "/Applications/Some Editor.app/Contents/MacOS/Some Editor"),
            ],
            reading.Processes.Select(process => (process.Id, process.ParentId, process.Name, process.CommandLine!)));
        Assert.Equal(new DateTimeOffset(2026, 10, 5, 10, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 10, 5, 10, 0, 0))), reading.Processes[0].StartedUtc);
        Assert.Equal(["ps -A -ww -o pid=,comm=", "ps -A -ww -o pid=,ppid=,lstart=,args="], ps.Ran);
    }

    /// <summary>
    /// On macOS a process carries the program libproc names for it, whatever ps calls it: ps's name is the first word the
    /// process was started with, which is <c>claude</c> for a claude typed in a shell and <c>-zsh</c> for a login shell -
    /// read as the program, every Homebrew or native claude was one whose program could not be read, and refused an
    /// update of npm's. A process libproc names no program for - one that ended, a zombie - carries none.
    /// </summary>
    [Fact]
    public async Task OnMacOs_AProcessCarriesTheProgramLibprocNames_WhateverPsCallsIt()
    {
        var ps = new ScriptedPs
        {
            Programs = """
                  501 /Volumes/My Disk/tools/dssharness
                  502 -zsh
                  503 claude
                  504 node
                """,
            Lines = """
                  501     1 Mon Oct  5 10:00:00 2026 /Volumes/My Disk/tools/dssharness run ci
                  502   501 Mon Oct  5 10:00:01 2026 -zsh
                  503   502 Mon Oct  5 10:00:02 2026 claude --resume
                  504   502 Mon Oct  5 10:00:03 2026 node /usr/local/bin/claude
                """,
        };
        var kernel = new ScriptedKernel
        {
            Programs =
            {
                [501] = "/Volumes/My Disk/tools/dssharness",
                [502] = "/bin/zsh",
                [503] = "/opt/homebrew/Caskroom/claude-code/2.1.300/claude",
            },
        };

        var reading = await new ProcessTable(HostDoubles.Platform(PlatformId.MacOs), ps, kernel).ReadAsync(Token);

        Assert.Null(reading.Degraded);
        Assert.Equal(
            [
                (501, "dssharness", "/Volumes/My Disk/tools/dssharness"),
                (502, "-zsh", "/bin/zsh"),
                (503, "claude", "/opt/homebrew/Caskroom/claude-code/2.1.300/claude"),
                (504, "node", (string?)null),
            ],
            reading.Processes.Select(process => (process.Id, process.Name, process.Executable)));
        Assert.Equal([501, 502, 503, 504], kernel.Asked);
    }

    /// <summary>
    /// On Linux the table is read from <c>/proc</c> through the kernel's seam, and each answer the kernel gives is carried
    /// as it is: a program another user's process runs, which this user may not read, is none; a zombie shows neither a
    /// command line nor a program; and a process that ended between the listing and the read is left out, the rest of
    /// the reading still what was running. Each once had no test, as /proc was read in place.
    /// </summary>
    [Fact]
    public async Task OnLinux_EachAnswerTheKernelGives_IsCarriedAsItIs()
    {
        var kernel = new ScriptedKernel
        {
            Ids = [1, 42, 43, 44],
            Stats =
            {
                [1] = Stat(1, "systemd", 'S', 0),
                [42] = Stat(42, "claude", 'S', 1),
                [44] = Stat(44, "sh", 'Z', 42),
            },
            Lines = { [1] = "/sbin/init splash", [42] = "claude" },
            Programs = { [42] = "/usr/bin/node" },
        };

        var reading = await new ProcessTable(HostDoubles.Platform(PlatformId.Linux), new ScriptedPs(), kernel).ReadAsync(Token);

        Assert.Null(reading.Degraded);
        Assert.Equal(
            [
                (1, (int?)0, "systemd", "/sbin/init splash", (string?)null),
                (42, 1, "claude", "claude", "/usr/bin/node"),
                (44, 42, "sh", null, null),
            ],
            reading.Processes.Select(process => (process.Id, process.ParentId, process.Name, process.CommandLine, process.Executable)));
        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(1234), reading.Processes[0].StartedUtc);
    }

    /// <summary>
    /// The kernel's own reading of a <c>/proc</c> laid out as Linux lays it out: a program whose file was replaced since it
    /// started - <c> (deleted)</c> after its path, as the file an update replaces under a session is - is named by the path
    /// it was started from; a process whose link cannot be read, as a zombie's, a kernel thread's or one that ended, has
    /// none; an empty command line is none; what is no process's directory is not listed; and the stat of a process that
    /// ended - its directory gone - throws the IOException the table passes over it by.
    /// </summary>
    [Fact]
    public void TheKernelsReadingOfProc_NamesTheProgramStartedFrom_AndNoneWhereItCannotBeRead()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux's kernel writes the link; one that holds its mark is laid out where a link keeps its target as written.");

        using var proc = new TempDirectory();
        proc.WriteFile("7/stat", Stat(7, "claude", 'S', 1));
        proc.WriteFile("7/cmdline", "claude\0--resume\0");
        proc.WriteFile("8/stat", Stat(8, "sh", 'Z', 7));
        proc.WriteFile("8/cmdline", string.Empty);
        proc.WriteFile("self/stat", Stat(9, "test", 'R', 1));
        File.CreateSymbolicLink(proc.Combine("7", "exe"), "/usr/bin/node (deleted)");

        var kernel = new ProcessKernel(HostDoubles.Platform(PlatformId.Linux), proc.Path);

        Assert.Equal([7, 8], kernel.Listed().Order());
        Assert.Equal(("claude --resume", "/usr/bin/node"), (kernel.CommandLine(7), kernel.Program(7)));
        Assert.Equal(((string?)null, (string?)null), (kernel.CommandLine(8), kernel.Program(8)));
        Assert.Throws<DirectoryNotFoundException>(() => kernel.Stat(10));
    }

    /// <summary>
    /// What a process holds that no other shares, on Linux, is what of it is of no file, resident or written out to swap; none of one that ended, or whose kernel says none. Red where only what is resident is weighed: a machine short of
    /// memory writes the rest out.
    /// </summary>
    [Fact]
    public void WhatAProcessHoldsOnLinux_IsWhatItWroteOutToSwapToo()
    {
        using var proc = new TempDirectory();
        proc.WriteFile("7/status", "Name:\tdotnet\nVmRSS:\t   90000 kB\nRssAnon:\t   50000 kB\nRssFile:\t   40000 kB\nVmSwap:\t  600000 kB\nThreads:\t12\n");
        proc.WriteFile("8/status", "Name:\tkthreadd\nThreads:\t1\n");

        var kernel = new ProcessKernel(HostDoubles.Platform(PlatformId.Linux), proc.Path);

        Assert.Equal([650_000L * 1024, null, null], [kernel.OwnMemory(7), kernel.OwnMemory(8), kernel.OwnMemory(9)]);
    }

    /// <summary>
    /// This machine's kernel names no program for a process that is not there - ENOENT on Linux, ESRCH from libproc on
    /// macOS -, as it names none for one that ended: the answer the table carries as none, never a crash or a guess.
    /// </summary>
    [Fact]
    public void ThisMachinesKernel_NamesNoProgram_ForAProcessThatIsNotThere()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows names a process's program in its one reading of them all, pinned by OnWindows_AnIdAnotherProcessHoldsSinceItWasListed_TellsNothingOfTheOneListed.");

        Assert.Null(new ProcessKernel(new HostPlatform()).Program(int.MaxValue));
    }

    /// <summary>
    /// On Linux the program another user's process runs is one this user may not read (EACCES), and the kernel's answer
    /// is none: the update then counts a claude among them as one that cannot be told apart from a session. macOS names
    /// another user's program, so this is Linux's alone.
    /// </summary>
    [Fact]
    public void OnLinux_ThisMachinesKernel_NamesNoProgram_ForAnotherUsersProcess()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux keeps another user's program from this user; macOS names it, and Windows is read another way.");
        Assert.SkipWhen(
            string.Equals(Uid("/proc/self/status"), "0", StringComparison.Ordinal) || string.Equals(Uid("/proc/self/status"), Uid("/proc/1/status"), StringComparison.Ordinal),
            "Process 1 is this user's here, or this user is root, so its program is one this user may read.");

        Assert.Null(new ProcessKernel(new HostPlatform()).Program(1));
    }

    /// <summary>
    /// On Windows each process is carried as Windows says it: its name without the extension, its creation time to the last
    /// digit, its command line on one line, and the program it runs; what Windows would not say is none, never a guess -
    /// an empty name's process, one no start is given for, one whose command line and program this user may not read. No
    /// program is started to read it, so the reading names none.
    /// </summary>
    [Fact]
    public async Task OnWindows_EachProcessIsCarriedAsWindowsSaysIt_AndNoProgramIsStarted()
    {
        const string Claude = @"C:\Users\me\AppData\Roaming\npm\node_modules\@anthropic-ai\claude-code\bin\claude.exe";
        var made = new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero).AddTicks(1234567);
        var runner = new ScriptedPs();

        var reading = await Windows(
            runner,
            new WindowsProcess(0, 0, "System Idle Process", new CreationOrder(0, null), null, null),
            new WindowsProcess(4, 0, "System", new CreationOrder(made.ToFileTime(), 1), null, null),
            new WindowsProcess(4242, 4, "claude.exe", new CreationOrder(made.ToFileTime(), 9), $"\"{Claude}\" -p \"one\r\n\r\ntwo\nthree\"", Claude)).ReadAsync(Token);

        Assert.Null(reading.Degraded);
        Assert.Null(reading.Reader);
        Assert.Empty(runner.Ran);
        Assert.Equal(
            [
                new SampledProcess(0, 0, "System Idle Process", null, null, null),
                new SampledProcess(4, 0, "System", made, null, null),
                new SampledProcess(4242, 4, "claude", made, $"\"{Claude}\" -p \"one two three\"", Claude),
            ],
            reading.Processes);
    }

    /// <summary>
    /// Where Windows does not give its list, the table is said unread, with why, and holds names alone: nothing of what a
    /// process runs, and no parent, so nothing is taken for a tree nobody read.
    /// </summary>
    [Fact]
    public async Task OnWindows_AListThatCannotBeRead_LeavesTheTableUnread_AndSaysWhy()
    {
        var reading = await new ProcessTable(HostDoubles.Platform(PlatformId.Windows), new ScriptedPs(), new ScriptedKernel()) { Windows = _ => null }.ReadAsync(Token);

        Assert.Equal("the process table could not be read: Windows did not give its list of processes", reading.Degraded);
        Assert.NotEmpty(reading.Processes);
        Assert.All(reading.Processes, process => Assert.Equal((null, null, null, null), (process.ParentId, process.StartedUtc, process.CommandLine, process.Executable)));
    }

    /// <summary>
    /// On Windows, which goes on naming a creator once it has gone and gives its id out again, a process listed under the
    /// id a child names that was made after the child is a later holder of the id, and the reading names no parent for
    /// that child: made after as the walk of a tree orders a creator and its child - by their sequence numbers where both
    /// were read, whatever a clock that stepped between their creations says, and by their creation times where either was
    /// not. A child the reading could not date keeps the parent it names, and one whose parent is not listed keeps it too.
    /// </summary>
    [Fact]
    public async Task OnWindows_AParentMadeAfterTheChildThatNamesIt_IsNoParent_AsTheWalkOrdersThem()
    {
        var agent = new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero).ToFileTime();

        static WindowsProcess Listed(int id, int parent, long created, ulong? sequence)
            => new(id, parent, "one.exe", new CreationOrder(created, sequence), null, null);

        var reading = await Windows(
            new ScriptedPs(),
            Listed(100, 1, agent, 50),
            Listed(201, 100, agent - 1, 60),
            Listed(202, 100, agent + 1, 40),
            Listed(203, 100, agent + 1, null),
            Listed(204, 100, agent - 1, null),
            Listed(205, 100, 0, null),
            Listed(206, 999, agent + 1, 70),
            Listed(1, 0, agent - 1000, 1)).ReadAsync(Token);

        Assert.Equal(
            [(100, 1), (201, 100), (202, null), (203, 100), (204, null), (205, 100), (206, 999), (1, (int?)0)],
            reading.Processes.Select(process => (process.Id, process.ParentId)));
    }

    /// <summary>
    /// This Windows machine's own reading of a process this one started: its command line whole and as it was started -
    /// letters of any alphabet, quotes, more than thirty thousand characters -, its creator, its creation time to the last
    /// digit, and the file it runs. Read once the child has said its first word, for the runtime names the file a process
    /// runs, which the reading is held to, only once the process has loaded it.
    /// </summary>
    [Fact]
    public async Task OnWindows_ThisMachinesTable_CarriesAChildsWholeCommandLine_ItsCreatorAndItsStart()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows' own list.");

        string[] words = ["300000", "ação 文字 😀", "a \"quoted\" word", new string('x', 30_000)];
        var start = TestHost.StartOf(TestHost.ChildRequest("say-pid-then", ["sleep", .. words]));
        start.RedirectStandardOutput = true;
        using var child = System.Diagnostics.Process.Start(start)!;

        try
        {
            Assert.Equal($"pid={child.Id}", await child.StandardOutput.ReadLineAsync(Token));

            var reading = await new ProcessTable(new HostPlatform(), new ScriptedPs()).ReadAsync(Token);
            var listed = Assert.Single(reading.Processes, process => process.Id == child.Id);

            Assert.Null(reading.Degraded);
            Assert.Equal((Environment.ProcessId, "dotnet"), (listed.ParentId, listed.Name));
            Assert.Equal(child.StartTime.ToUniversalTime().Ticks, listed.StartedUtc!.Value.UtcTicks);
            Assert.EndsWith($" 300000 \"ação 文字 😀\" \"a \\\"quoted\\\" word\" {words[3]}", listed.CommandLine, StringComparison.Ordinal);
            PathAssert.Same(LinkPaths.Resolve(child.MainModule!.FileName), listed.Executable!);
        }
        finally
        {
            child.Kill();
        }
    }

    /// <summary>
    /// A process as young as one can be - made, and not run one instruction, so nothing is loaded in it - is read whole:
    /// its command line as it was started, the file it was started from, its creator and its start. The system keeps them
    /// from its making, so nothing false is said of it, nor nothing at all.
    /// </summary>
    [Fact]
    public async Task OnWindows_AProcessThatHasRunNothingYet_IsReadWhole()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows' own list.");

        var program = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var line = $"\"{program}\" /c \"ação 文字\" 300000";
        using var child = TestChild.StartHeld(line);

        try
        {
            var reading = await new ProcessTable(new HostPlatform(), new ScriptedPs()).ReadAsync(Token);
            var listed = Assert.Single(reading.Processes, process => process.Id == child.Id);

            Assert.Null(reading.Degraded);
            Assert.Equal((Environment.ProcessId, "cmd", line), (listed.ParentId, listed.Name, listed.CommandLine));
            Assert.Equal(child.StartTime.ToUniversalTime().Ticks, listed.StartedUtc!.Value.UtcTicks);
            PathAssert.Same(LinkPaths.Resolve(program), listed.Executable!);
        }
        finally
        {
            child.Kill();
        }
    }

    /// <summary>
    /// A process Windows lists and tells nothing more of - it gives no command line, or no program, yet or to this user - is
    /// read with those unknown, never empty nor guessed from its name.
    /// </summary>
    [Fact]
    public async Task OnWindows_WhatAProcessDoesNotTell_IsUnknown()
    {
        var made = new CreationOrder(new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero).ToFileTime(), 50);

        var reading = await Windows(new ScriptedPs(), new WindowsProcess(100, 1, "one.exe", made, null, null)).ReadAsync(Token);

        Assert.Null(reading.Degraded);
        Assert.Equal((100, "one", null, null), Assert.Single(reading.Processes) is var read ? (read.Id, read.Name, read.CommandLine, read.Executable) : default);
    }

    /// <summary>
    /// A process that ended since Windows listed it, its id another's by now, is never told by what that other says: a
    /// handle whose creation time is not the listed one gives no sequence number, no command line and no program - read
    /// here of this process's own id, listed as created an instant earlier - and one whose id no process holds gives none
    /// either. Listed as it is, the same process gives all three.
    /// </summary>
    [Fact]
    public void OnWindows_AnIdAnotherProcessHoldsSinceItWasListed_TellsNothingOfTheOneListed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows' own processes.");

        var self = Assert.Single(DssHarness.Core.Execution.SystemProcessList.Every()!, process => process.Id == Environment.ProcessId);
        var earlier = self with { Created = self.Created - 1 };
        var gone = self with { Id = int.MaxValue - 3 };

        Assert.Equal(new WindowsProcess(self.Id, self.ParentId, "one.exe", new CreationOrder(earlier.Created, null), null, null), WindowsProcesses.Of(earlier, "one.exe"));
        Assert.Equal(new WindowsProcess(gone.Id, gone.ParentId, "one.exe", new CreationOrder(gone.Created, null), null, null), WindowsProcesses.Of(gone, "one.exe"));

        var read = WindowsProcesses.Of(self, "one.exe");

        Assert.Equal(self.Created, read.Made.Created);
        Assert.NotNull(read.Made.Sequence);
        Assert.NotNull(read.CommandLine);
        PathAssert.Same(LinkPaths.Resolve(Environment.ProcessPath!), read.Program!);
    }

    /// <summary>
    /// A process that ended since it was listed, and is held by a handle still, gives no command line, and the program it
    /// was started from as before: the system keeps that name as long as the process is held.
    /// </summary>
    [Fact]
    public void OnWindows_AProcessThatEnded_GivesNoCommandLine_AndTheProgramItWasStartedFrom()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows' own processes.");

        using var child = System.Diagnostics.Process.Start(TestHost.StartOf(TestHost.ChildRequest("sleep", "300000")))!;
        var listed = Assert.Single(DssHarness.Core.Execution.SystemProcessList.Every()!, process => process.Id == child.Id);

        var before = WindowsProcesses.Of(listed, "dotnet.exe");

        child.Kill();
        child.WaitForExit();

        Assert.NotNull(before.CommandLine);
        Assert.NotNull(before.Program);
        Assert.Equal(before with { CommandLine = null }, WindowsProcesses.Of(listed, "dotnet.exe"));
    }

    /// <summary>
    /// The list's names are read at the place each entry keeps its own, entry by entry, and one with none is empty. Read
    /// through a stand-in for the system's call, so the walk is held on every system.
    /// </summary>
    [Fact]
    public void TheProcessList_NamesEachEntry_FromItsOwnPlace()
    {
        const int Next = 0x400;

        static int Read(IntPtr list, int length, out int needed)
        {
            needed = 0;

            foreach (var (entry, next, id, name) in new[] { (list, Next, 0, string.Empty), (list + Next, 0, 4242, "ação.exe") })
            {
                Marshal.WriteInt32(entry, next);
                Marshal.WriteInt64(entry, DssHarness.Core.Execution.SystemProcessList.CreateTimeOffset, id * 10L);
                Marshal.WriteIntPtr(entry, DssHarness.Core.Execution.SystemProcessList.IdOffset, id);
                Marshal.WriteIntPtr(entry, DssHarness.Core.Execution.SystemProcessList.ParentIdOffset, id / 2);
                Marshal.WriteInt16(entry, DssHarness.Core.Execution.SystemProcessList.NameOffset, (short)(name.Length * sizeof(char)));

                var text = name.Length == 0 ? IntPtr.Zero : entry + 0x200;
                Marshal.WriteIntPtr(entry, DssHarness.Core.Execution.SystemProcessList.NameOffset + IntPtr.Size, text);

                // The name ends by its length alone: what stands after it is no part of it.
                if (name.Length > 0)
                {
                    Marshal.Copy((name + "zz").ToCharArray(), 0, text, name.Length + 2);
                }
            }

            return 0;
        }

        Assert.Equal(
            [(new DssHarness.Core.Execution.ListedProcess(0, 0, 0), string.Empty), (new DssHarness.Core.Execution.ListedProcess(4242, 2121, 42420), "ação.exe")],
            DssHarness.Core.Execution.SystemProcessList.Named(Read)!);
    }

    /// <summary>
    /// This machine's own table carries the program this test process runs, as the runtime names it - Windows' name of its
    /// image's file, the link /proc names on Linux, libproc's path on macOS -, each of the three systems by its own source.
    /// </summary>
    [Fact]
    public async Task ThisMachinesTable_CarriesTheProgramThisProcessRuns()
    {
        var platform = new HostPlatform();
        var reading = await new ProcessTable(platform, new ProcessRunner(platform, FilePermissionsFactory.Create(), CliRunner.CliProgram)).ReadAsync(Token);

        Assert.Null(reading.Degraded);
        PathAssert.Same(
            LinkPaths.Resolve(Environment.ProcessPath!),
            LinkPaths.Resolve(Assert.Single(reading.Processes, process => process.Id == Environment.ProcessId).Executable!));
    }

    /// <summary>
    /// Either listing failing leaves the table unread, said as that with what ps said: a table named from half of what
    /// it takes would pass for a whole one. What ps said is its first line, cut as every child's output is, whichever
    /// ending its lines have and whichever system reads them.
    /// </summary>
    [Theory]
    [InlineData(true, "\n")]
    [InlineData(false, "\n")]
    [InlineData(true, "\r\n")]
    [InlineData(false, "\r\n")]
    public async Task OnMacOs_EitherListingFailing_LeavesTheTableUnread_AndSaysWhy(bool programsFail, string ending)
    {
        var failed = new ProcessResult(1, string.Empty, $"ps: illegal option{ending}usage: ps [-AaCcEefhjlMmrSTvwXx]{ending}", TimeSpan.Zero, TimedOut: false);
        var ps = new ScriptedPs { Programs = "  501 /bin/zsh", Lines = "  501     1 Mon Oct  5 10:00:00 2026 /bin/zsh" };

        if (programsFail)
        {
            ps.ProgramsFail = failed;
        }
        else
        {
            ps.LinesFail = failed;
        }

        var reading = await new ProcessTable(HostDoubles.Platform(PlatformId.MacOs), ps, new ScriptedKernel()).ReadAsync(Token);

        Assert.Equal("the process table could not be read from ps (it exited 1: ps: illegal option)", reading.Degraded);
        Assert.All(reading.Processes, process => Assert.Null(process.CommandLine));
    }

    /// <summary>
    /// A <c>/proc/&lt;id&gt;/stat</c> line for a process called <paramref name="name"/> in <paramref name="state"/>, whose
    /// parent is <paramref name="parent"/>, started 1234 seconds after boot.
    /// </summary>
    private static string Stat(int id, string name, char state, int parent)
        => string.Create(CultureInfo.InvariantCulture, $"{id} ({name}) {state} {parent} {string.Join(' ', Enumerable.Repeat("0", 17))} 123400 0 0\n");

    /// <summary>The real user id a <c>/proc/&lt;id&gt;/status</c> file names.</summary>
    private static string Uid(string status)
        => File.ReadAllLines(status).First(line => line.StartsWith("Uid:", StringComparison.Ordinal)).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[1];

    /// <summary>
    /// A kernel that answers as a test says: the ids /proc lists, each one's stat - a process with none ended since it was
    /// listed -, command line and program, none where the test gives none. Keeps the ids it was asked the program of.
    /// </summary>
    private sealed class ScriptedKernel : IProcessKernel
    {
        public IReadOnlyList<int> Ids { get; init; } = [];

        public Dictionary<int, string> Stats { get; } = [];

        public Dictionary<int, string> Lines { get; } = [];

        public Dictionary<int, string> Programs { get; } = [];

        public List<int> Asked { get; } = [];

        public IReadOnlyList<int> Listed() => Ids;

        public string Stat(int id) => Stats.TryGetValue(id, out var stat) ? stat : throw new FileNotFoundException($"/proc/{id}/stat ended.");

        public string? CommandLine(int id) => Lines.GetValueOrDefault(id);

        public string? Program(int id)
        {
            Asked.Add(id);

            return Programs.GetValueOrDefault(id);
        }
    }

    /// <summary>A Windows table whose machine says <paramref name="processes"/>, over <paramref name="runner"/>.</summary>
    private static ProcessTable Windows(IProcessRunner runner, params WindowsProcess[] processes)
        => new(HostDoubles.Platform(PlatformId.Windows), runner, new ScriptedKernel()) { Windows = _ => processes };

    /// <summary>A <c>ps</c> that answers each of the two listings a macOS table is read from as a test says.</summary>
    private sealed class ScriptedPs : IProcessRunner
    {
        public string Programs { get; init; } = string.Empty;

        public string Lines { get; init; } = string.Empty;

        public ProcessResult? ProgramsFail { get; set; }

        public ProcessResult? LinesFail { get; set; }

        public List<string> Ran { get; } = [];

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Ran.Add(string.Join(' ', [request.FileName, .. request.Arguments]));

            // Read in C, or the day and month names are whatever the machine's language makes them.
            Assert.Equal("C", request.Environment["LC_ALL"]);

            var programs = request.Arguments[^1] == "pid=,comm=";

            return Task.FromResult((programs ? ProgramsFail : LinesFail) ?? new ProcessResult(0, programs ? Programs : Lines, string.Empty, TimeSpan.Zero, TimedOut: false));
        }
    }
}
