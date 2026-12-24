using System.Diagnostics;
using System.Runtime.Versioning;

namespace DssHarness.Tests;

/// <summary>What the witness of a pipe counts (<see cref="TestLinks.Witness"/>), which every row that holds no git opens one is told by.</summary>
public sealed class PipeWitnessTests
{
    /// <summary>
    /// An open by a program this process started is counted, and one by a program of the machine's own - here one its parent
    /// left behind, as an indexer is no child of the suite's - is not; each is named. Red where every open is taken for git's,
    /// or where a child's is passed over.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [UnsupportedOSPlatform("windows")]
    public async Task AnOpen_IsCounted_WhereAProcessOfTheSuitesMadeIt_AndNamedEitherWay(bool ours)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "An open of a pipe waits for ever on Linux and macOS alone.");

        using var temp = new TempDirectory();
        var (pipe, read) = (temp.Combine("p"), temp.Combine("read"));
        TestLinks.Fifo(pipe);

        // The reader waits on the pipe until the witness opens it: the one left behind, only once its parent has gone.
        var start = new ProcessStartInfo("/bin/sh") { ArgumentList = { "-c", $"(cat \"$1\"; : > \"$2\") > /dev/null 2>&1{(ours ? string.Empty : " &")}", "sh", pipe, read } };
        using var shell = Process.Start(start)!;

        if (!ours)
        {
            await shell.WaitForExitAsync(TestContext.Current.CancellationToken);
        }

        var witness = new TestLinks.Witness(pipe);
        int opened;

        try
        {
            while (!File.Exists(read))
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
        }
        finally
        {
            opened = witness.Release();
        }

        Assert.Equal(ours, opened > 0);
        Assert.Contains(witness.Told, line => line.Contains("cat", StringComparison.Ordinal) && line.Contains(ours ? "of this suite" : "none of this suite's", StringComparison.Ordinal));
    }
}
