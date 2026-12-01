using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>Whether a process of a WSL distribution is known to have ended.</summary>
public sealed class WslProcessTests
{
    private const string Boot = "0f3c5a1e-7d2b-4c6f-9a8e-1b2d3c4e5f60";

    private static readonly HostConnection Connection = new() { Host = HostId.Wsl("Ubuntu"), Distribution = "Example-Linux" };

    private static readonly HostProcess Process = new(4242, $"{Boot}:17");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A process has ended where nothing carries its id, and where what does started at another time or in another boot; and
    /// has not where it is the one that does, or where it has no stamp to tell it from that one. What says neither, as what
    /// was cut short does, says nothing.
    /// </summary>
    [Fact]
    public void AProcess_HasEndedWhereNothingElseIsWhatItIs()
    {
        var unstamped = new HostProcess(4242);

        Assert.Equal(
            [false, true, true, true, true, false, true, null, null, null, null, null],
            new[]
            {
                WslProcess.Ended($"{Boot}\n{Status(17)}\n", Process),
                WslProcess.Ended($"{Boot}\n{Status(18)}\n", Process),
                WslProcess.Ended($"1f3c5a1e-7d2b-4c6f-9a8e-1b2d3c4e5f60\n{Status(17)}\n", Process),
                WslProcess.Ended($"{Boot}\ngone\n", Process),
                WslProcess.Ended($"{Boot}\r\ngone\r\n", Process),
                WslProcess.Ended($"{Boot}\n{Status(18)}\n", unstamped),
                WslProcess.Ended($"{Boot}\ngone\n", unstamped),
                WslProcess.Ended(string.Empty, Process),
                WslProcess.Ended($"{Boot}\n", Process),
                WslProcess.Ended("gone\n", Process),
                WslProcess.Ended("not a boot\ngone\n", Process),
                WslProcess.Ended($"{Boot}\n4242 (dssharness) S 1\n", Process),
            });
    }

    /// <summary>
    /// A distribution that WSL does not list as running is asked nothing, which would start it: nothing runs there. One that
    /// it lists, whatever the case of its name, is asked, and so is any where the list failed or could not be read.
    /// </summary>
    [Theory]
    [InlineData(0, "Another\n", true, 0)]
    [InlineData(0, "", true, 0)]
    [InlineData(0, "Another\nexample-linux\n", false, 1)]
    [InlineData(0, "�\n", false, 1)]
    [InlineData(1, "", false, 1)]
    public async Task ADistributionThatDoesNotRun_IsAskedNothing(int exitCode, string listed, bool ended, int asked)
    {
        var hosts = new ScriptedHostCommands((_, _) => HostResults.Ok($"{Boot}\n{Status(17)}\n"))
        {
            RunningWslDistributions = () => HostResults.Ok(listed) with { ExitCode = exitCode },
        };

        Assert.Equal((ended, null), await EndedAsync(hosts));
        Assert.Equal(asked, hosts.Calls.Count);
        Assert.All(
            hosts.Calls,
            call => Assert.Equal(
                (Connection, "sh", "-c cat /proc/sys/kernel/random/boot_id && if [ -e /proc/4242 ]; then cat /proc/4242/stat; else echo gone; fi", string.Empty),
                (call.Connection, call.Command.Program, string.Join(' ', call.Command.Arguments), call.Command.StandardInput.Read())));
    }

    /// <summary>
    /// A distribution that is there no more took what ran in it along. Where it is there and says neither, or where WSL
    /// itself would not start, what it was is said, and nothing is taken to have ended.
    /// </summary>
    [Fact]
    public async Task WhatCannotBeTold_IsSaid_AndTheProcessIsNotTakenToHaveEnded()
    {
        static ScriptedHostCommands Answering(Func<ProcessResult> answer)
            => new((_, _) => answer()) { RunningWslDistributions = () => HostResults.Failed(1, string.Empty) };

        Assert.Equal((true, null), await EndedAsync(Answering(() => HostResults.Failed(-1, "Error code: Wsl/Service/WSL_E_DISTRO_NOT_FOUND"))));

        Assert.Equal(
            (false, "wsl Ubuntu did not say whether process 4242 runs there (exit 1): it is busy"),
            await EndedAsync(Answering(() => HostResults.Failed(1, "it is busy"))));

        Assert.Equal(
            (false, "wsl Ubuntu could not be reached: 'wsl' could not be started: The file cannot be accessed by the system."),
            await EndedAsync(Answering(() => throw HostResults.TransportWouldNotStart(Connection.Host))));
    }

    /// <summary>
    /// What a distribution is asked is what its kernel answers for real: this process runs, as it reads its own stamp; with
    /// another stamp it is another process; and one that was started and has ended, has.
    /// </summary>
    [Fact]
    public async Task OnLinux_TheKernelSaysWhetherAProcessRuns_ForReal()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "A distribution's kernel is Linux's.");

        var harness = new HarnessFactory();
        ProcessResult? ran = null;
        var hosts = new ScriptedHostCommands((_, _) => ran!)
        {
            RunningWslDistributions = () => HostResults.Failed(1, string.Empty),
            AtWork = async command => ran = await harness.ProcessRunner.RunAsync(
                new ProcessRequest { FileName = command.Program, Arguments = command.Arguments, StandardInput = string.Empty, Timeout = TimeSpan.FromSeconds(60) },
                Token),
        };
        var identity = new ProcessIdentity(new HostPlatform());
        using var child = System.Diagnostics.Process.Start(TestHost.StartOf(TestHost.ChildRequest("sleep", "300000")))!;
        var started = new HostProcess(child.Id, identity.StampOf(child.Id));

        try
        {
            Assert.Equal((false, null), await EndedAsync(hosts, started));
        }
        finally
        {
            child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync(Token);
        }

        Assert.Equal((true, null), await EndedAsync(hosts, started));
        Assert.Equal((false, null), await EndedAsync(hosts, new HostProcess(identity.CurrentId, identity.Current)));
        Assert.Equal((true, null), await EndedAsync(hosts, new HostProcess(identity.CurrentId, $"{Boot}:17")));
    }

    private static Task<(bool Ended, string? Untold)> EndedAsync(ScriptedHostCommands hosts, HostProcess? process = null)
        => WslProcess.EndedAsync(hosts, Connection, process ?? Process, said => Assert.Fail(said), Token);

    /// <summary>The status of process 4242, whose name holds what a name may, started at <paramref name="tick"/>.</summary>
    private static string Status(long tick) => $"4242 (dss) harness) S {string.Join(' ', Enumerable.Repeat(1, 18))} {tick} 0 0";
}
