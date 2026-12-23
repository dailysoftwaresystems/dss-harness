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

    private static string Base64(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
}
