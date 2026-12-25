using System.Diagnostics;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>How the one process the tool starts and never waits for is started.</summary>
public sealed class DetachedProcessLauncherTests
{
    /// <summary>
    /// On Windows the process a hold runs in is started from one command line, which the program started splits
    /// again: every argument must come back as it went in, above all a path with a space in it, as a tool installed
    /// for a user whose name holds one has.
    /// </summary>
    [Fact]
    public async Task AWindowsCommandLine_IsReadBackAsTheArgumentsItWasMadeFrom()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        string[] arguments =
        [
            "host-hold", "with space", "", "quote\"inside", "trailing\\", "space and trailing\\",
            "backslashes\\\\\"then a quote", "tab\there", @"C:\Users\A User\.dotnet\tools\dssharness.dll",
        ];

        var start = new ProcessStartInfo(TestHost.DotnetExecutable)
        {
            // Given as one string, the command line reaches the program as it is written.
            Arguments = $"exec \"{TestHost.AssemblyPath}\" {DetachedProcessLauncher.CommandLine(arguments)}",
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        start.Environment[TestHost.ChildModeVariable] = "echo-args";

        using var child = Process.Start(start)!;
        var output = await child.StandardOutput.ReadToEndAsync(cancellationToken);
        await child.WaitForExitAsync(cancellationToken);

        Assert.Equal([.. arguments.Select(argument => $"[{argument}]")], output.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n'));
    }

    /// <summary>
    /// A process started detached is read by the process that started it to its end: its exit code, and the last line it
    /// wrote on its standard error that held anything - a line of white space after it never taking its place - so the agent
    /// that started a keeper can tell how it ended. On Windows it is read up to the line the starter writes once the process
    /// has ended, so a process it starts in turn that outlives it, inheriting its standard error, never holds the end back.
    /// </summary>
    [Fact]
    public async Task AProcessStartedDetached_IsReadToItsEnd_ItsExitCodeAndTheLastLineItSaid()
    {
        var (program, arguments) = OperatingSystem.IsWindows()
            ? (Path.Combine(Environment.SystemDirectory, "cmd.exe"), new[] { "/d", "/c", "echo first 1>&2 & echo the last it said 1>&2 & echo. 1>&2 & exit /b 7" })
            : ("/bin/sh", new[] { "-c", "echo first >&2; echo the last it said >&2; echo '   ' >&2; exit 7" });

        using var started = DetachedProcessLauncher.Start(program, arguments);

        Assert.Equal(new DetachedEnd(7, "the last it said"), await started.EndedAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A detached process's standard error is cut into lines by the one rule for a child's output, as it arrives in whatever
    /// pieces: a carriage return before a line feed is the line's ending, one anywhere else the line's own, and a last line
    /// with no line feed after it still a line - never what a mark its starter writes is followed by.
    /// </summary>
    /// <param name="mark">The line the reading ends at, or empty to read to the end.</param>
    /// <param name="said">The last line it said.</param>
    /// <param name="arrived">What arrived, in the pieces it arrived in.</param>
    [Theory]
    [InlineData("", "before\rthe last it said", new[] { "first\n", "before\rthe last it", " said\r", "\n   \r\n" })]
    [InlineData("", "unended", new[] { "first\r\n", "unen", "ded" })]
    [InlineData("MARK", "unended", new[] { "first\r\nunended", "\nMA", "RK\nafter the mark\n" })]
    public void ADetachedProcessesStandardError_IsCutByTheOneRuleForAChildsOutput(string mark, string said, string[] arrived)
    {
        var lines = new DetachedErrorLines(mark.Length > 0 ? mark : null);

        foreach (var piece in arrived)
        {
            lines.Add(piece);
        }

        lines.End();

        Assert.Equal((said, mark.Length > 0), (lines.Said, lines.Marked));
    }

    /// <summary>
    /// The mark that ends the reading of a process's standard error raises nothing where it cannot be written - it is
    /// written on a thread of the system's, which a raise would end this whole process on - whatever the system ended its
    /// write by; and the stream is closed then, so the reading ends with it rather than wait for a mark that never comes.
    /// </summary>
    [Theory]
    [InlineData("failed")]
    [InlineData("denied")]
    [InlineData("aborted")]
    public void AMarkThatCannotBeWritten_RaisesNothing_AndClosesTheStream(string how)
    {
        using var written = new RaisingStream();
        using var unwritten = new RaisingStream(write: _ => RaisingStream.Raised(how));

        DetachedErrorLines.Mark(written, "MARK");
        DetachedErrorLines.Mark(unwritten, "MARK");

        Assert.Equal(("\nMARK\n", false), (written.Written, written.Closed));
        Assert.Equal((string.Empty, true), (unwritten.Written, unwritten.Closed));
    }

    /// <summary>
    /// A detached process whose standard error the system ends the reading of is told by what was read of it, however the
    /// system ended it, and its exit code is still its own: on Windows, where it is read up to the mark, and elsewhere.
    /// </summary>
    [Theory]
    [InlineData("failed")]
    [InlineData("denied")]
    [InlineData("aborted")]
    public async Task AReadingTheSystemEnds_TellsWhatWasReadOfIt_AndTheExitCodeIsStillItsOwn(string how)
    {
        const string Whole = "first\nlast\n";

        Assert.Equal("last", DetachedErrorLines.LastLine(Cut(), "MARK"));

        var exits = OperatingSystem.IsWindows()
            ? new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c exit /b 7")
            : new ProcessStartInfo("/bin/sh", "-c \"exit 7\"");

        exits.CreateNoWindow = true;

        using var process = Process.Start(exits)!;
        using var reader = new StreamReader(Cut());

        Assert.Equal(new DetachedEnd(7, "last"), await DetachedProcessLauncher.EndOfAsync(reader, process, TestContext.Current.CancellationToken));

        // Its reading ends past its last whole line.
        RaisingStream Cut() => new(read: n => n > Whole.Length ? RaisingStream.Raised(how) : null, holds: Whole + "unread");
    }
}
