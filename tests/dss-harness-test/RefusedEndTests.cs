using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>What the tests of a refused end hold of <see cref="RefusedEnd"/>: that what it makes of a process is the same wherever they run.</summary>
public sealed class RefusedEndTests
{
    /// <summary>PROCESS_QUERY_LIMITED_INFORMATION: the right a process is asked its start by, and listed by inside a container.</summary>
    private const uint Asked = 0x1000;

    /// <summary>PROCESS_TERMINATE.</summary>
    private const uint Ended = 0x0001;

    /// <summary>WRITE_DAC.</summary>
    private const uint Rewritten = 0x0004_0000;

    /// <summary>
    /// A process that refuses its end alone refuses that alone inside the container too, and one that refuses every right can have its
    /// refusal lifted there: each is asked, and ended, as it is outside. Red where the container is given nothing by the access list: the
    /// first refuses every right there, no list names it, so what a stop says of a process it could not end is never met, and a test's own
    /// end of either does nothing.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AProcessThatRefusesItsEnd_IsAskedAndEnded_InsideTheContainerAsOutside()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has a process's own security.");
        RealIsolation.NeedsADesktop();
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var (work, launch) = await RealIsolation.HeldAsync(temp, home);
        var own = Path.Combine(launch.Worktree, "t");
        Directory.CreateDirectory(own);

        var outside = await ChildRun.UnprivilegedAsync(typeof(RefusedEndTests), nameof(RefusingAsync), TestContext.Current.CancellationToken);
        var ask = TestHost.ChildRequest(ChildRun.UnprivilegedMode, typeof(RefusedEndTests).FullName!, nameof(RefusingAsync));
        var environment = new Dictionary<string, string?>(ask.Environment ?? new Dictionary<string, string?>()) { ["TMP"] = own, ["TEMP"] = own, ["DSSHARNESS_TESTS_ROOT"] = own };
        var inside = await RealIsolation.InsideAsync(work, launch.Worktree, environment, ask.FileName, [.. ask.Arguments]);

        const string Said = "deny-terminate: asked True, ended False, rewritten True, stands True, gone True\ndeny-everything: asked False, ended False, rewritten True, gone True\n";
        Assert.Equal(new ChildRunAnswer(0, $"contained False\n{Said}", string.Empty), outside);
        Assert.True(inside.ExitCode == 0, inside.StandardError);
        Assert.Equal($"contained True\n{Said}", inside.StandardOutput.ReplaceLineEndings("\n"));
    }

    /// <summary>The child's side of <see cref="AProcessThatRefusesItsEnd_IsAskedAndEnded_InsideTheContainerAsOutside"/>.</summary>
    [SupportedOSPlatform("windows")]
    private static async Task<string> RefusingAsync()
    {
        using var temp = new TempDirectory();
        var said = $"contained {new ProcessView().Own is not null}\n";

        foreach (var form in new[] { "deny-terminate", "deny-everything" })
        {
            var (go, refused) = (temp.Combine($"{form}-go.txt"), temp.Combine($"{form}-refused.txt"));
            using var child = System.Diagnostics.Process.Start(TestHost.StartOf(TestHost.ChildRequest(form, go, refused, "sleep", "300000")))!;

            try
            {
                // Learned before it refuses: a process that refuses every right is asked its start by nobody after.
                var learned = LearnedProcess.Of(child.Id);
                await File.WriteAllTextAsync(go, "go");
                await TestWaits.UntilAsync(() => File.Exists(refused), CancellationToken.None, seen: () => $"{form} never refused");

                said += $"{form}: asked {May(Asked)}, ended {May(Ended)}, rewritten {May(Rewritten)}, {(form == "deny-terminate" ? $"stands {RefusedEnd.Stands(learned)}, " : string.Empty)}";

                if (form == "deny-terminate")
                {
                    RefusedEnd.End(learned);
                }
                else
                {
                    child.Kill();
                }

                said += $"gone {child.WaitForExit(TestBound.Hang.Span)}\n";

                bool May(uint right)
                {
                    var handle = OpenProcess(right, inheritHandle: false, child.Id);
                    return handle != 0 && CloseHandle(handle);
                }
            }
            finally
            {
                if (!child.HasExited)
                {
                    child.Kill();
                }
            }
        }

        return said;
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
