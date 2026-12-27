using System.CommandLine;
using System.Runtime.InteropServices;
using DssHarness.Core.Execution;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// How a command typed at a terminal takes its interrupts: the first cancels it and it ends once its work has stopped,
/// however long that takes - no clock of the command line's own cuts it off - and the second is the system's hard stop.
/// Each case runs in a process of its own, which interrupts itself: Ctrl+C on its own console on Windows, SIGINT to itself
/// on Linux and macOS.
/// </summary>
public sealed class CommandInterruptsTests
{
    /// <summary>The longest a case may take: well past the few seconds each takes.</summary>
    private static readonly TestBound Bound = TestBound.Hang;

    /// <summary>The terminal's interruption, SIGINT, as Linux and macOS number it.</summary>
    private const int Interrupt = 2;

    /// <summary>The command each case runs.</summary>
    private const string CommandName = "slow";

    /// <summary>
    /// A command interrupted once goes on until its work has stopped - here three seconds after the interrupt, past the two
    /// the command line once gave before it ended the process - says the interrupt, and answers as it ends; interrupted
    /// twice, the second is the hard stop, and it ends where it stands, its work never finished.
    /// </summary>
    [Fact]
    public async Task ACommandFinishesAfterCtrlC_TheSecondIsTheHardStop()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var once = await ChildRun.MethodAsync(typeof(CommandInterruptsTests), nameof(InterruptedOnceAsync), cancellationToken).WaitAsync(Bound, cancellationToken);

        Assert.SkipWhen(
            once.Output.Contains("not interrupted", StringComparison.Ordinal),
            "this process was started with the console's interruption turned off, which its children inherit, so no child can interrupt itself.");
        Assert.Equal(new ChildRunAnswer(0, $"{HarnessExit.Cancelled} finished\n", $"{CommandName}: WARN - {CommandInterrupts.StoppingLine}\n"), once);

        var twice = await ChildRun.MethodAsync(typeof(CommandInterruptsTests), nameof(InterruptedTwiceAsync), cancellationToken).WaitAsync(Bound, cancellationToken);

        Assert.NotEqual(0, twice.Exit);
        Assert.Equal(string.Empty, twice.Output);
        Assert.Equal($"{CommandName}: WARN - {CommandInterrupts.StoppingLine}\n", twice.Error);
    }

    /// <summary>
    /// The line an interrupt says is dropped where the terminal no longer takes it, however the system ends the write - it is
    /// said on a thread of the system's, before the command is cancelled, which a raise would end the process on.
    /// </summary>
    [Theory]
    [InlineData("failed")]
    [InlineData("denied")]
    [InlineData("aborted")]
    public void TheInterruptsLine_IsDropped_WhereTheTerminalNoLongerTakesIt(string how)
    {
        using var taken = new StringWriter();

        CommandInterrupts.Say(taken, CommandName, [CommandInterrupts.StoppingLine]);
        CommandInterrupts.Say(new Unwritten(RaisingStream.Raised(how)), CommandName, [CommandInterrupts.StoppingLine]);

        Assert.Equal($"{CommandName}: WARN - {CommandInterrupts.StoppingLine}", taken.ToString().TrimEnd());
    }

    /// <summary>A terminal whose every write ends as <paramref name="raised"/> says.</summary>
    private sealed class Unwritten(Exception raised) : TextWriter
    {
        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;

        public override void Write(char value) => throw raised;
    }

    /// <summary>
    /// The hard stop says each thing the command may leave up as the process ends, with how it is taken down, and nothing of
    /// what is down by then (LeftByAHardStop); it ends the process all the same. Red where what it leaves is said by nothing.
    /// </summary>
    [Fact]
    public async Task TheHardStop_SaysWhatTheCommandMayLeaveUp_ThenEndsIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var answer = await ChildRun.MethodAsync(typeof(CommandInterruptsTests), nameof(InterruptedTwiceWithServicesUpAsync), cancellationToken).WaitAsync(Bound, cancellationToken);

        Assert.SkipWhen(
            answer.Output.Contains("not interrupted", StringComparison.Ordinal),
            "this process was started with the console's interruption turned off, which its children inherit, so no child can interrupt itself.");
        Assert.NotEqual(0, answer.Exit);
        Assert.Equal(string.Empty, answer.Output);
        Assert.Equal(
            $"{CommandName}: WARN - {CommandInterrupts.StoppingLine}\n"
                + $"{CommandName}: WARN - interrupted again: it ends where it stands, and the first may stay up - 'down first' brings it down\n"
                + $"{CommandName}: WARN - interrupted again: it ends where it stands, and the last may stay up - 'down last' brings it down\n",
            answer.Error);
    }

    /// <summary>
    /// How each interrupt of a command that does not count its own is answered (TerminalSignals.StoppingAtTheFirst): the
    /// first told, then the command stopped, the process kept; the second told, then left to the system; every later one left
    /// to it, nothing told. While the first is still being told - a terminal that takes no line - the second tells nothing,
    /// so the hard stop waits behind no line. Red where the second is not told, where a later one is, or where the second is
    /// told while the first still is.
    /// </summary>
    [Fact]
    public async Task TheSecondInterrupt_IsToldOnce_AndNeverWhileTheFirstStillIs()
    {
        var told = new List<string>();
        using var stop = new CancellationTokenSource();
        var interrupted = TerminalSignals.StoppingAtTheFirst(stop, () => told.Add($"stopping, stopped {stop.IsCancellationRequested}"), () => told.Add("ending"));

        Assert.Equal([true, false, false], Enumerable.Range(0, 3).Select(_ => Kept(interrupted)).ToList());
        Assert.Equal(["stopping, stopped False", "ending"], told);
        Assert.True(stop.IsCancellationRequested);

        told.Clear();

        using var behind = new CancellationTokenSource();
        var telling = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var lineTaken = new ManualResetEventSlim();
        var slow = TerminalSignals.StoppingAtTheFirst(
            behind,
            () =>
            {
                telling.SetResult();
                lineTaken.Wait(TestContext.Current.CancellationToken);
            },
            () => told.Add("ending"));
        var first = Task.Run(() => Kept(slow), TestContext.Current.CancellationToken);

        await telling.Task.WaitAsync(Bound, TestContext.Current.CancellationToken);

        Assert.False(Kept(slow));
        Assert.Empty(told);

        lineTaken.Set();

        Assert.True(await first);
        Assert.True(behind.IsCancellationRequested);
    }

    /// <summary>Whether <paramref name="interrupted"/>, given one Ctrl+C, keeps the process.</summary>
    private static bool Kept(Action<PosixSignalContext> interrupted)
    {
        var signal = new PosixSignalContext(PosixSignal.SIGINT);

        interrupted(signal);

        return signal.Cancel;
    }

    /// <summary>The child's side of the hard stop's lines: interrupted twice with two services up, a third down by then.</summary>
    internal static Task<string> InterruptedTwiceWithServicesUpAsync()
        => InvokedAsync(async cancellationToken =>
        {
            using var first = LeftByAHardStop.Told(() => ["the first may stay up - 'down first' brings it down"]);

            using (LeftByAHardStop.Told(() => ["the second may stay up - 'down second' brings it down"]))
            {
                if (!await InterruptedAsync(cancellationToken))
                {
                    return "not interrupted";
                }
            }

            using var last = LeftByAHardStop.Told(() => ["the last may stay up - 'down last' brings it down"]);

            InterruptThisProcess();
            await Task.Delay(Bound.Span, CancellationToken.None);
            return "finished";
        });

    /// <summary>The child's side of the first case: interrupted once, its work goes on for three seconds past it.</summary>
    internal static Task<string> InterruptedOnceAsync()
        => InvokedAsync(async cancellationToken =>
        {
            if (!await InterruptedAsync(cancellationToken))
            {
                return "not interrupted";
            }

            await Task.Delay(TimeSpan.FromSeconds(3), CancellationToken.None);
            return "finished";
        });

    /// <summary>The child's side of the second case: interrupted, and interrupted again while its work goes on.</summary>
    internal static Task<string> InterruptedTwiceAsync()
        => InvokedAsync(async cancellationToken =>
        {
            if (!await InterruptedAsync(cancellationToken))
            {
                return "not interrupted";
            }

            InterruptThisProcess();
            await Task.Delay(Bound.Span, CancellationToken.None);
            return "finished";
        });

    /// <summary>
    /// Runs <paramref name="work"/> as a command typed at the terminal, through the command line's one choice of how its
    /// interrupts are taken, and answers its exit code and what the work said.
    /// </summary>
    private static async Task<string> InvokedAsync(Func<CancellationToken, Task<string>> work)
    {
        string? said = null;
        var command = new Command(CommandName);

        command.SetAction(async (_, cancellationToken) =>
        {
            said = await work(cancellationToken);
            return HarnessExit.Cancelled;
        });

        var root = new RootCommand("a command that is slow to end");
        root.Subcommands.Add(command);

        var exit = await CommandInterrupts.InvokeAsync(root.Parse([CommandName]), [CommandName], atTheTerminal: true, Console.Error, CancellationToken.None);

        return $"{exit} {said}\n";
    }

    /// <summary>
    /// Interrupts this process and waits for the command's token to say so; false where it never does, asked for half a
    /// minute, well within what the row waits for its child: a process whose console has the interruption turned off is
    /// told nothing.
    /// </summary>
    private static async Task<bool> InterruptedAsync(CancellationToken cancellationToken)
    {
        InterruptThisProcess();

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            return false;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
    }

    /// <summary>
    /// Sends this process the terminal's interruption: Ctrl+C to every process of its console on Windows - its own, which
    /// the runner gives each child - and SIGINT to itself on Linux and macOS.
    /// </summary>
    private static void InterruptThisProcess()
    {
        var sent = OperatingSystem.IsWindows() ? GenerateConsoleCtrlEvent(0, 0) : kill(Environment.ProcessId, Interrupt) == 0;

        if (!sent)
        {
            throw new InvalidOperationException($"the interruption was not sent: {Marshal.GetLastPInvokeError()}");
        }
    }

    /// <summary>Signals a process on Linux and macOS.</summary>
    [DllImport("libc", SetLastError = true)]
    private static extern int kill(int process, int signal);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GenerateConsoleCtrlEvent(uint signal, uint group);
}
