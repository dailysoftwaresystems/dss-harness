using System.Diagnostics;
using System.Runtime.Versioning;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary>
/// The order a stop ends a leg's programs in, on Windows: a console's host after every program, for one that is starting as its console's host goes fails with 0xC0000142 - in a window, where
/// its creator left it the system's own error mode, as ctest leaves its tests.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class StopOrderTests
{
    private const string WindowsAlone = "Windows alone has a console's host, a process of its own; elsewhere a terminal is no program's of the leg.";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>As the job of a contained child is ended, every program in it was ended already but the console hosts, one of which stood in it.</summary>
    [Fact]
    public async Task AJobsConsoleHosts_AreEndedWithTheJob_OnceEveryProgramInItWasEnded()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsAlone);
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var ready = temp.Combine("ready.txt");
        var ends = new Recorded();

        // The one it starts has a console of its own, whose host is born in the job with it.
        var made = new TaskCompletionSource<LearnedProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = Runner(ends).RunAsync(
            TestHost.ChildRequest("spawn-orphan-and-sleep", "300000", "300000", "ignore-term-and-sleep", ready) with
            {
                Contained = true,
                OnOutputLine = line =>
                {
                    if (LearnedProcess.In(line, "orphan=") is { } found)
                    {
                        made.TrySetResult(found);
                    }
                },
            },
            stop.Token);
        LearnedProcess own;

        try
        {
            own = await made.Task.WaitAsync(TestBound.Hang, Token);
            await TestWaits.UntilAsync(() => File.Exists(ready), Token, run);
            Assert.Contains(ProcessEnds.Machine.Listed()!, process => process.ParentId == own.Id && Recorded.HostOf(process.Id) == true);
        }
        finally
        {
            await stop.CancelAsync();
            _ = await Record.ExceptionAsync(() => run.WaitAsync(TestBound.Hang, CancellationToken.None));
        }

        Assert.NotNull(ends.LeftAsTheJobEnded);
        Assert.Empty(ends.LeftAsTheJobEnded);
        Assert.Contains(own.Id, ends.Ended.Select(one => one.Id));
    }

    /// <summary>The same where a stop ends a tree with no job: the root's console host is ended after the root and what it started.</summary>
    [Fact]
    public async Task ATreesConsoleHosts_AreEndedAfterEveryProgramOfIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsAlone);
        var start = TestHost.StartOf(TestHost.ChildRequest("spawn-holder", "sleep", "300000", "sleep", "300000"));
        (start.CreateNoWindow, start.RedirectStandardOutput) = (true, true);
        using var root = Process.Start(start)!;
        var ends = new Recorded();

        try
        {
            Assert.NotNull(LearnedProcess.In((await root.StandardOutput.ReadLineAsync(Token))!, "holder="));

            using var ended = new EndedProcesses(ends);
            Containment.EndTree(root, group: false, ended);
            await ended.GoneAsync("the tree to go", _ => { }, TimeProvider.System).WaitAsync(TestBound.Hang, Token);

            var hosts = ends.Ended.ConvertAll(one => one.Host);
            Assert.Contains(true, hosts);
            Assert.Equal(hosts.Order(), hosts);
            Assert.True(hosts.Count(host => !host) >= 2, "the root and what it started are ended by the walk");
        }
        finally
        {
            if (!root.HasExited)
            {
                root.Kill(entireProcessTree: true);
            }
        }
    }

    /// <summary>
    /// The end of a job of many programs costs one look at them: each is ended once, the job once or, where one was made meanwhile, twice, and nothing is waited for between. A program
    /// outside the job is not met.
    /// </summary>
    [Fact]
    public async Task AJobOfManyPrograms_IsEndedByOneEndOfEach_AndAProgramOutsideItStands()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsAlone);
        const int Many = 40;
        using var beside = Process.Start(TestHost.StartOf(TestHost.ChildRequest("sleep", "300000")))!;
        var ends = new Recorded();

        try
        {
            var result = await Runner(ends).RunAsync(
                new ProcessRequest
                {
                    FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                    Arguments = ["/d", "/c", $"for /l %i in (1,1,{Many}) do @start /b ping -n 300 127.0.0.1 >nul"],
                    Contained = true,
                },
                Token).WaitAsync(TestBound.Hang, Token);

            Assert.Equal(0, result.ExitCode);
            Assert.True(ends.Ended.Count >= Many, $"{ends.Ended.Count} program(s) were ended one by one");
            Assert.Equal(ends.Ended.Count, ends.Ended.DistinctBy(one => one.Id).Count());
            Assert.InRange(ends.JobEnds, 1, 2);
            Assert.DoesNotContain(beside.Id, ends.Ended.Select(one => one.Id));
            Assert.False(beside.HasExited);
        }
        finally
        {
            beside.Kill();
        }
    }

    private static ProcessRunner Runner(ProcessEnds ends)
        => new(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram) { Ends = ends };

    /// <summary>The machine's own ends, each kept in the order it was made.</summary>
    private sealed class Recorded : ProcessEnds
    {
        /// <summary>Each process ended by itself, and whether it is a console's host, in order.</summary>
        public List<(int Id, bool Host)> Ended { get; } = [];

        /// <summary>The programs of the job not ended yet as it was first ended, its console hosts apart.</summary>
        public List<int>? LeftAsTheJobEnded { get; private set; }

        /// <summary>How often the job was ended.</summary>
        public int JobEnds { get; private set; }

        public override void End(KeptProcess process)
        {
            Ended.Add((process.Id, Containment.IsConsoleHost(process)));
            base.End(process);
        }

        public override void EndJob(SafeWaitHandle job)
        {
            JobEnds++;
            LeftAsTheJobEnded ??= [.. Containment.Members(job).Except(Ended.Select(one => one.Id)).Where(id => HostOf(id) == false)];
            base.EndJob(job);
        }

        /// <summary>Whether the process <paramref name="id"/> names is a console's host; <see langword="null"/> where it went by itself, as a host does once its console's last program has.</summary>
        public static bool? HostOf(int id)
        {
            try
            {
                using var process = Process.GetProcessById(id);
                using var kept = new KeptProcess(id, new SafeProcessHandle(process.SafeHandle.DangerousGetHandle(), ownsHandle: false), created: 0);

                return Containment.IsConsoleHost(kept);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return null;
            }
        }
    }
}
