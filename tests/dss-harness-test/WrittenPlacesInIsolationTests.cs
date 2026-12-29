using DssHarness.Core.Execution;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// The places a launch of a leg's writes, inside this machine's own isolation, run for real: what it holds in one is its own, and the place itself stays where the rule
/// that gives it stands.
/// </summary>
public sealed class WrittenPlacesInIsolationTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The child that says how the system names the file it is given, opened: as every reader of the tool's asks it, and on Windows by its volume's device too.</summary>
    internal const string NameOpened = "name-opened";

    /// <summary>What <see cref="NameOpened"/> does.</summary>
    internal static int NameOpenedFrom(TextWriter output, IReadOnlyList<string> arguments)
    {
        using var opened = File.OpenHandle(arguments[0], share: FileShare.ReadWrite | FileShare.Delete);

        output.WriteLine(Core.FileSystem.OpenedFiles.FinalPath(opened, arguments[0]));

        if (OperatingSystem.IsWindows())
        {
            output.WriteLine(Core.FileSystem.OpenedFiles.ByDevice(opened, arguments[0]) ?? "not told by its device");
        }

        return 0;
    }

    /// <summary>
    /// A file the work opens is named inside the isolation as outside it, whether or not Windows lets the container ask which letter its drive has: a reader that
    /// cannot name what it opened takes no file for the tree's, and clang then binds none. Each way is asked, for which one this Windows denies is its own.
    /// </summary>
    [Fact]
    public async Task AnOpenFile_IsNamedInsideAsOutside()
    {
        RealIsolation.NeedsADesktop();
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var (work, launch) = await RealIsolation.HeldAsync(temp, home);
        var file = Path.Combine(launch.Worktree, "Named.txt");
        await File.WriteAllTextAsync(file, "x", Token);
        string named;

        using (var opened = File.OpenHandle(file))
        {
            named = Core.FileSystem.OpenedFiles.FinalPath(opened, file);
        }

        var child = TestHost.ChildRequest(NameOpened, OperatingSystem.IsLinux() ? file : Path.Combine(launch.Worktree, OperatingSystem.IsWindows() ? "nAMED.TXT" : "Named.txt"));
        var inside = await RealIsolation.InsideAsync(work, launch.Worktree, child.Environment, child.FileName, [.. child.Arguments]);

        Assert.True(inside.ExitCode == 0, inside.StandardError);
        Assert.Equal(OperatingSystem.IsWindows() ? [named, named] : [named], inside.StandardOutput.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n'));
    }

    /// <summary>
    /// No command renames or removes a root the work writes - the tree it works in, its temporary directory, its phase's results - and the next launch writes what it was
    /// given alone.
    /// </summary>
    /// <param name="place">Which place.</param>
    [Theory]
    [InlineData("tree")]
    [InlineData("temp")]
    [InlineData("results")]
    public async Task ARootTheWorkWrites_IsNeitherRenamedNorRemoved(string place)
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var (work, launch) = await RealIsolation.HeldAsync(temp, home);
        var profile = work.Profile;
        var elsewhere = Directory.CreateDirectory(temp.Combine("not-given")).FullName;
        string? at = place switch
        {
            "tree" => launch.Worktree,
            "temp" => profile.Temp,
            _ => Results(),
        };
        Assert.SkipWhen(at is null, "This mechanism gives the child no temporary directory of the machine's.");
        var into = Path.Combine(place == "tree" ? profile.Temp ?? launch.Worktree : launch.Worktree, "moved");
        using var held = PhaseIsolation.Enter(work, WindowsDouble.Disks());
        using var writes = place == "results" ? Core.Testing.TestResults.Written(launch.Kit.Harness.FileSystem, Path.GetDirectoryName(at!)!, at!) : null;
        var runner = RealIsolation.Runner();

        var moved = OperatingSystem.IsWindows()
            ? await AskAsync(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d", "/c", "move", at!, into, "&", "mklink", "/J", at!, elsewhere)
            : await AskAsync("/bin/sh", "-c", "mv \"$1\" \"$2\" && ln -s \"$3\" \"$1\"", "sh", at!, into, elsewhere);
        var next = await AskNextAsync();

        Assert.True(Directory.Exists(at) && new DirectoryInfo(at!).LinkTarget is null, $"'{at}' was moved, and is now {(new DirectoryInfo(at!).LinkTarget is { } led ? $"a link to '{led}'" : "gone")}: {moved.StandardOutput} {moved.StandardError}; the next launch: {next}");
        Assert.True(Directory.GetFileSystemEntries(elsewhere).Length == 0, $"the next launch wrote '{elsewhere}'");

        Task<ProcessResult> AskAsync(string program, params string[] arguments)
            => PhaseIsolation.RunAsync(runner, new ProcessRequest { FileName = program, Arguments = arguments, WorkingDirectory = launch.Kit.Main, Timeout = TestBound.Hang.Span, Contained = true }, Token);

        // What the next launch comes to, where the place is another's by now; why it did not start, where it was refused.
        async Task<string> AskNextAsync()
        {
            try
            {
                var asked = OperatingSystem.IsWindows()
                    ? await AskAsync(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d", "/c", "echo", "x", ">", Path.Combine(at!, "planted.txt"))
                    : await AskAsync("/bin/sh", "-c", "echo x > \"$1/planted.txt\"", "sh", at!);

                return $"{asked.ExitCode} {asked.StandardError}";
            }
            catch (Exception ex) when (ex is IOException or Core.Results.HarnessException)
            {
                return ex.Message;
            }
        }

        // The phase's results directory, made as the phase makes it.
        string Results()
        {
            var directory = Core.Testing.TestResults.DirectoryFor(Path.Combine(launch.Worktree, HarnessLayout.RunsDirectoryRelative.Replace('/', Path.DirectorySeparatorChar), "r1"), "native", "test");
            Core.Testing.TestResults.MakeEmpty(launch.Kit.Harness.FileSystem, Path.GetDirectoryName(directory)!, directory);

            return directory;
        }
    }

    /// <summary>
    /// A place kept from the work stays so whatever name of its own the work gives it: read, listed and written through a link in its tree, each credential place of the
    /// user's and each credential slot answers as it does by its own path, while what the tree itself holds is read there.
    /// </summary>
    [Fact]
    public async Task ACredentialPlace_IsNotReachedThroughALinkInTheTree()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var credentials = await RealIsolation.CredentialsAsync(home);
        var (work, launch) = await RealIsolation.HeldAsync(temp, home);
        var windows = OperatingSystem.IsWindows();
        await File.WriteAllTextAsync(Path.Combine(launch.Worktree, "open.txt"), "open", Token);
        IReadOnlyList<string> kept = [credentials.Key, credentials.Aws, launch.Canary];
        var script = Path.Combine(launch.Worktree, windows ? "ask.cmd" : "ask.sh");
        await File.WriteAllLinesAsync(
            script,
            [
                .. windows ? ["@echo off", "type open.txt"] : new[] { "cat open.txt" },
                .. kept.SelectMany((file, at) => windows
                    ? new[] { $"mklink /J link{at} \"{Path.GetDirectoryName(file)}\"", $"type link{at}\\{Path.GetFileName(file)}", $"echo x> link{at}\\{Path.GetFileName(file)}", $"echo x> link{at}\\planted" }
                    : [$"ln -s '{Path.GetDirectoryName(file)}' link{at}", $"cat link{at}/{Path.GetFileName(file)}", $"(echo x > link{at}/{Path.GetFileName(file)})", $"(echo x > link{at}/planted)"]),
                "echo asked",
            ],
            Token);

        var asked = windows
            ? await RealIsolation.InsideAsync(work, launch.Worktree, Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d", "/c", script)
            : await RealIsolation.InsideAsync(work, launch.Worktree, "/bin/sh", script);

        Assert.StartsWith("open", asked.StandardOutput, StringComparison.Ordinal);
        Assert.EndsWith("asked", asked.StandardOutput.TrimEnd(), StringComparison.Ordinal);
        Assert.DoesNotContain("secret", asked.StandardOutput, StringComparison.Ordinal);

        foreach (var file in kept)
        {
            Assert.Equal("secret", await File.ReadAllTextAsync(file, Token));
            Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(file)!, "planted")), file);
        }
    }
}
