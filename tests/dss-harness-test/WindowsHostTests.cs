using System.Text;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// What the Windows machine a WSL distribution runs on tells of itself through WSL's interop (<see cref="WindowsHost"/>), and
/// the one rule of where this tool keeps a user's own records on Windows, read for a place of that machine
/// (<see cref="UserState.OnWindows"/>).
/// </summary>
public sealed class WindowsHostTests
{
    /// <summary>
    /// The machine is asked by one Windows program, PowerShell, started with its arguments as a list and the harness's own
    /// script encoded as PowerShell takes one, so no word of it is read by a shell; its answer, each value base64 of its
    /// UTF-8 on a line Windows ends, is read whatever code page that machine's console has - a user's name outside ASCII
    /// included - and asked once for the process.
    /// </summary>
    [Fact]
    public async Task TheWindowsMachine_IsAskedOnceByAnEncodedScript_AndItsAnswerIsReadAsItsUtf8()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var runner = Substitute.For<IProcessRunner>();
        ProcessRequest? asked = null;

        runner.RunAsync(Arg.Do<ProcessRequest>(request => asked = request), Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(0, $"machine={Base64("4c4c4544-0042-1010-8052-b4c04f4d3132")}\r\ngiven=\r\nlocal={Base64(@"C:\Users\José\AppData\Local")}\r\nfolder={Base64(@"C:\Users\José\AppData\Local")}\r\nletters={Base64("C:=\\Device\\HarddiskVolume3\nS:=\\??\\D:\\work=1")}\r\n", string.Empty, TimeSpan.Zero, false));

        var host = new WindowsHost(runner);
        var told = await host.TellAsync(cancellationToken);

        Assert.Equal(new WindowsHostTold("4c4c4544-0042-1010-8052-b4c04f4d3132", @"C:\Users\José\AppData\Local\dssharness", null) { Letters = told.Letters }, told);
        Assert.Equal(
            [@"\Device\HarddiskVolume3", @"\??\D:\work=1", null],
            new[] { "C:", "s:", "Q:" }.Select(letter => told.Letters!.DosDevice(letter)));
        Assert.Same(told, await host.TellAsync(cancellationToken));
        await runner.Received(1).RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>());

        // A folder told by its long names is that one; one whose name may be short, told no long one, is untold, never taken as spelt.
        var shortened = WindowsHost.Read(
            $"letters={Base64("S:=\\??\\C:\\LONGUS~1\\work\nS:>\\??\\C:\\LongUserName\\work\nT:=\\??\\C:\\GONEUS~1\nU:=\\??\\C:\\a~b")}\n").Letters!;

        Assert.Equal([@"\??\C:\LongUserName\work", @"\??\C:\a~b"], new[] { "S:", "U:" }.Select(shortened.DosDevice));
        Assert.Equal(
            @"which place of the Windows machine it is cannot be told: the drive letter T: stands for '\??\C:\GONEUS~1' there, a name of which may be a short one, and that machine told no long name of it",
            Assert.Throws<DirectoryNotFoundException>(() => shortened.DosDevice("T:")).Message);
        Assert.NotNull(asked);
        Assert.Equal("powershell.exe", asked.FileName);
        Assert.Equal(["-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand"], asked.Arguments.Take(4));
        Assert.Equal(WindowsHost.Script, Encoding.Unicode.GetString(Convert.FromBase64String(Assert.Single(asked.Arguments.Skip(4)))));
    }

    /// <summary>
    /// Those that ask at once are told by one program, and a stop of one ends its own wait alone. Red where each started its own.
    /// </summary>
    [Fact]
    public async Task ThoseThatAskAtOnce_AreToldByOneProgram_AndAStopEndsAWait()
    {
        var token = TestContext.Current.CancellationToken;
        var runner = Substitute.For<IProcessRunner>();
        var answer = new TaskCompletionSource<ProcessResult>();
        runner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>()).Returns(call => answer.Task.WaitAsync(call.Arg<CancellationToken>()));
        var host = new WindowsHost(runner);
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(token);

        var first = host.TellAsync(token);
        var waiting = host.TellAsync(stopped.Token);
        var second = host.TellAsync(token);
        await stopped.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        answer.SetResult(new ProcessResult(0, $"machine={Base64("m")}\n", string.Empty, TimeSpan.Zero, false));

        Assert.Same(await first, await second);
        await runner.Received(1).RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// A machine that cannot be asked - PowerShell not found, as where WSL's interop is off or the distribution's PATH holds
    /// none of Windows' directories - or whose program fails, or whose answer is in no shape this build reads, tells nothing,
    /// saying why: what is not told is never guessed.
    /// </summary>
    [Fact]
    public async Task AWindowsMachineThatCannotBeAsked_TellsNothing_SayingWhy()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var notFound = Substitute.For<IProcessRunner>();
        var failing = Substitute.For<IProcessRunner>();

        notFound.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>()).ThrowsAsync(new ProgramStartException("powershell.exe", "no such program on PATH."));
        failing.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>()).Returns(new ProcessResult(1, string.Empty, "interop is off", TimeSpan.Zero, false));

        Assert.Equal(
            new WindowsHostTold(null, null, "WSL's interop could not start powershell.exe: no such program on PATH"),
            await new WindowsHost(notFound).TellAsync(cancellationToken));
        Assert.Equal(
            new WindowsHostTold(null, null, "powershell.exe, asked through WSL's interop, told nothing (exit 1): interop is off"),
            await new WindowsHost(failing).TellAsync(cancellationToken));
        Assert.Equal(
            new WindowsHostTold(null, null, "powershell.exe, asked through WSL's interop, answered 'machine=not base64!', which holds no value this build reads"),
            WindowsHost.Read("machine=not base64!\r\n"));
        Assert.Equal(
            new WindowsHostTold(null, @"C:\state", "powershell.exe, asked through WSL's interop, told no MachineGuid of the Windows machine")
            {
                LettersWhy = "powershell.exe, asked through WSL's interop, told nothing of what the drive letters of the Windows machine stand for",
            },
            WindowsHost.Read($"machine=\ngiven={Base64(@"C:\state")}\nletters=\n"));
        Assert.Equal(
            new WindowsHostTold("a-machine", @"C:\state", null)
            {
                LettersWhy = "powershell.exe, asked through WSL's interop, told nothing of what the drive letters of the Windows machine stand for: "
                    + "Cannot add type. Compilation errors occurred",
            },
            WindowsHost.Read($"machine={Base64("a-machine")}\ngiven={Base64(@"C:\state")}\nunlettered={Base64("Cannot add type. Compilation errors occurred.")}\n"));
    }

    /// <summary>
    /// The very script a WSL distribution asks Windows by, run here by Windows' own PowerShell, tells each drive letter linked
    /// to what this system says it is linked to itself, so both systems of a machine read one letter as one place. It only
    /// asks: no letter is put up. This user's profile and roaming folder are told as this system tells them.
    /// </summary>
    [Fact]
    public async Task TheWindowsMachineAskedInEarnest_TellsEachDriveLetterAsItsOwnHarnessReadsIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows answers its own script; its answer as WSL reads it is held on every system.");

        var told = await new WindowsHost(new HarnessFactory().ProcessRunner).TellAsync(TestContext.Current.CancellationToken);
        var own = new WindowsPlaces();
        string[] letters = [.. Enumerable.Range('A', 26).Select(letter => $"{(char)letter}:")];

        Assert.Equal((null, null), (told.Why, told.LettersWhy));
        Assert.Equal(
            (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)),
            (told.Profile, told.RoamingApplicationData));
        Assert.Equal(letters.Select(own.DosDevice), letters.Select(told.Letters!.DosDevice));
        Assert.NotNull(told.Letters.DosDevice(Environment.SystemDirectory[..2]));
    }

    /// <summary>
    /// What Windows tells of its start is an instant no file written since can be dated before, whatever its clock or a distribution's did:
    /// the clock it started with less all it was set back since, or an earlier one worked out from how long it has run. A distribution's
    /// clock that a sleep left behind lags by no more than the time since the start, so a record it dates is never before that instant. Red
    /// where the start is worked out from the clock now alone: a clock set forward, or a lag made good, puts it after such a record.
    /// </summary>
    [Fact]
    public void NothingWrittenSinceWindowsStarted_IsDatedBeforeTheStartItTells()
    {
        var began = new DateTime(2026, 12, 28, 8, 0, 0, DateTimeKind.Utc);
        var ran = TimeSpan.FromHours(10);

        // No clock was set: the start itself. Asleep all but the moment a record was written in, its clock lagging by the whole time since.
        Assert.Equal(new WindowsStartTold(began, "CD", null), Told(began, TimeSpan.Zero, began + ran));

        for (var written = TimeSpan.Zero; written <= ran; written += TimeSpan.FromHours(1))
        {
            Assert.False(began + written - written < Told(began, TimeSpan.Zero, began + ran).NoneBeforeUtc);
        }

        // A clock years behind as it started, set right since: a record written before that is dated by the wrong one.
        var wrong = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(wrong, Told(wrong, TimeSpan.Zero, began + ran).NoneBeforeUtc);

        // Set back by three hours, a record written an hour after the start, and set right again.
        var back = TimeSpan.FromHours(3);
        Assert.False(began + TimeSpan.FromHours(1) - back < Told(began, back, began + ran).NoneBeforeUtc);

        // Taken up from the disk by fast start-up: running on since long before the date it wrote down.
        Assert.Equal(began - TimeSpan.FromDays(3), Told(began, TimeSpan.Zero, began - TimeSpan.FromDays(3) + ran).NoneBeforeUtc);

        WindowsStartTold Told(DateTime started, TimeSpan setBack, DateTime asked)
            => WindowsHost.ReadStart(
                $"fixed={Base64("CD")}\r\nstarted={Base64($"{started.Ticks}")}\r\nback={Base64($"{setBack.Ticks}")}\r\nup={Base64($"{(long)ran.TotalMilliseconds}")}\r\n",
                asked);
    }

    /// <summary>
    /// An answer that leaves out any of what the start is told by, or says why it could not tell, tells no start; and the machine is asked once
    /// for the process, by the harness's own script, whatever it answered. Red where a part left out is read as nothing set back, and where each
    /// record of zeros starts the program again.
    /// </summary>
    [Fact]
    public async Task AStartThatIsNotToldWhole_IsNotTold_AndEitherIsAskedOnce()
    {
        var token = TestContext.Current.CancellationToken;
        var asked = new DateTime(2026, 12, 28, 18, 0, 0, DateTimeKind.Utc);
        const string NotTold = "powershell.exe, asked when Windows started, did not tell it";
        var whole = new[] { $"fixed={Base64("C")}", $"started={Base64($"{asked.AddHours(-2).Ticks}")}", $"back={Base64("0")}", $"up={Base64("7200000")}" };

        Assert.All([1, 2, 3], left => Assert.Equal(WindowsStartTold.Not(NotTold), WindowsHost.ReadStart(string.Join('\n', whole.Where((_, at) => at != left)), asked)));
        Assert.Equal(WindowsStartTold.Not($"{NotTold}: the log is off"), WindowsHost.ReadStart($"untold={Base64("the log is off.")}\n", asked));
        Assert.Equal(WindowsStartTold.Not(NotTold), WindowsHost.ReadStart(string.Join('\n', whole[..3].Append($"up={Base64($"{long.MaxValue}")}")), asked));

        var runner = Substitute.For<IProcessRunner>();
        var scripts = new List<string>();
        runner.RunAsync(Arg.Do<ProcessRequest>(request => scripts.Add(Encoding.Unicode.GetString(Convert.FromBase64String(request.Arguments[^1])))), Arg.Any<CancellationToken>())
            .Returns(new ProcessResult(1, string.Empty, "interop is off", TimeSpan.Zero, false), new ProcessResult(0, string.Join('\n', whole), string.Empty, TimeSpan.Zero, false));

        foreach (var answer in new[] { WindowsStartTold.Not("powershell.exe, asked when Windows started, told nothing (exit 1): interop is off"), new WindowsStartTold(asked.AddHours(-2), "C", null) })
        {
            var host = new WindowsHost(runner, new ManualClock(new DateTimeOffset(asked)));
            var told = await host.StartAsync(token);

            Assert.Equal(answer, told);
            Assert.Same(told, await host.StartAsync(token));
        }

        Assert.Equal([WindowsHost.StartScript, WindowsHost.StartScript], scripts);
    }

    /// <summary>
    /// The script read against a System log a test gives in place of the machine's: each step the clock was set back is summed and none it was set
    /// forward; and a log that lacks the start's entry - cleared, or filled since -, one that may lack steps since it, and one that cannot be read
    /// tell no start, each saying why. Red where a log that lost entries is read as one in which no clock was set.
    /// </summary>
    [Theory]
    [InlineData("Circular", true, true, "", null)]
    [InlineData("Circular", true, false, "", ": its System log no longer holds the entry of that start")]
    [InlineData("Retain", true, true, "", ": its System log is turned off, or keeps nothing new once it is full, so a clock set since that start may not stand in it")]
    [InlineData("Circular", false, true, "", ": its System log is turned off, or keeps nothing new once it is full, so a clock set since that start may not stand in it")]
    [InlineData("Circular", true, true, "throw 'acesso negado.'", ": acesso negado")]
    public async Task ALogThatMayHaveLostWhatItIsAskedFor_TellsNoStart(string mode, bool enabled, bool startKept, string refuses, string? why)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows' own PowerShell runs the script; its answer as WSL reads it is held on every system.");

        // A function is found before the command of its name, so the script's own words read this log.
        var log = $$"""
            function Get-WinEvent {
                param($ListLog, $LogName, $FilterXPath, $MaxEvents)
                if ($ListLog) { return [pscustomobject] @{ IsEnabled = ${{(enabled ? "true" : "false")}}; LogMode = '{{mode}}' } }
                {{refuses}}
                $began = [datetime]::new(2020, 1, 1, 0, 0, 0, [DateTimeKind]::Utc)
                if ($FilterXPath -like '*EventID=27*BootType*=0*' -and ${{(startKept ? "true" : "false")}}) { return [pscustomobject] @{ RecordId = 7; TimeCreated = $began } }
                if ($FilterXPath -like '*EventID=1 and EventRecordID>7*') {
                    return @(2, -5, 3 | ForEach-Object { [pscustomobject] @{ Properties = @([pscustomobject] @{ Value = $began }, [pscustomobject] @{ Value = $began.AddHours($_) }) } })
                }
                throw [Management.Automation.ErrorRecord]::new([Exception]::new('Nenhum evento.'), 'NoMatchingEventsFound', 'ObjectNotFound', $null)
            }

            """;
        var ran = await new HarnessFactory().ProcessRunner.RunAsync(
            new ProcessRequest
            {
                FileName = WindowsHost.Program,
                Arguments = ["-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(log + WindowsHost.StartScript))],
            },
            TestContext.Current.CancellationToken);
        var told = WindowsHost.ReadStart(ran.StandardOutput, DateTime.UtcNow);

        Assert.Equal(0, ran.ExitCode);
        Assert.Equal(
            why is null ? (new DateTime(2019, 12, 31, 19, 0, 0, DateTimeKind.Utc), null) : ((DateTime?)null, $"powershell.exe, asked when Windows started, did not tell it{why}"),
            (told.NoneBeforeUtc, told.Why));
    }

    /// <summary>
    /// The very script a WSL distribution asks Windows' start by, run here by Windows' own PowerShell, tells an instant no later than how long this
    /// system has run says, and the drives this system calls fixed.
    /// </summary>
    [Fact]
    public async Task WindowsAskedInEarnestWhenItStarted_TellsNoLaterThanItHasRunFor()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows answers its own script; its answer as WSL reads it is held on every system.");

        var told = await new WindowsHost(new HarnessFactory().ProcessRunner).StartAsync(TestContext.Current.CancellationToken);

        SkipWhereItsLogLacksIt(told);
        Assert.Null(told.Why);
        var byItsRun = DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);
        Assert.True(told.NoneBeforeUtc <= byItsRun + TimeSpan.FromSeconds(2), $"{told.NoneBeforeUtc:O} against {byItsRun:O}");
        Assert.Equal(string.Concat(DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed).Select(drive => drive.Name[0]).Order()), told.FixedDrives);
    }

    /// <summary>
    /// Where this tool keeps a user's own records on Windows, as that machine names it, by the rule it keeps there: the
    /// directory DSSHARNESS_USER_STATE names, where it names one whole - and none, saying why, where it names no fully qualified
    /// path, which Windows refuses too; else this tool's directory in LOCALAPPDATA where it names one whole, else in the folder
    /// Windows keeps; none, saying why, where nothing is named.
    /// </summary>
    [Fact]
    public void AUsersStateOnWindows_IsReadByTheRuleWindowsKeeps()
    {
        Assert.Equal((@"D:\state", null), UserState.OnWindows(@"D:\state", @"C:\local", @"C:\folder"));
        Assert.Equal((null, $"{UserState.Variable} names 'state' there, which is no fully qualified path"), UserState.OnWindows("state", @"C:\local", @"C:\folder"));
        Assert.Equal((@"C:\local\dssharness", null), UserState.OnWindows(string.Empty, @"C:\local", @"C:\folder"));
        Assert.Equal((@"C:\folder\dssharness", null), UserState.OnWindows(null, "local", @"C:\folder"));
        Assert.Equal((null, "no directory of that user's own application data is named there"), UserState.OnWindows(null, null, string.Empty));
    }

    /// <summary>
    /// Skips the row where this machine's own log no longer holds its start, or may lack a step since - a container's, one that was cleared - and
    /// for nothing else: a script that failed is red. A query that found nothing it should would be skipped as such a log is, so these rows have to be seen run on a machine whose log is whole.
    /// </summary>
    internal static void SkipWhereItsLogLacksIt(WindowsStartTold told)
        => Assert.SkipWhen(
            told.Why is { } why && (why.EndsWith(WindowsHost.LostStart, StringComparison.Ordinal) || why.EndsWith(WindowsHost.LostSteps, StringComparison.Ordinal)),
            $"This machine's own log tells no start: {told.Why}.");

    private static string Base64(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
}
