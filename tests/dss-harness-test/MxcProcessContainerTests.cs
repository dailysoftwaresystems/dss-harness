using System.Globalization;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using Microsoft.Mxc.Sdk.V1;
using NSubstitute;
using MxcContainment = Microsoft.Mxc.Sdk.V1.Containment;

namespace DssHarness.Tests;

/// <summary>
/// Windows' mechanism, MXC's process container: the command line the contained step is handed, the container request and
/// every grant of its files - an anchor whose holder is written read alone, its entries written again - and every decision
/// of its probe, each from doubles of the machine on every system; then the container run for real on Windows where MXC's
/// library says the machine has it: the probe's decision as node, git and Git Bash's sh really behave inside it, a
/// step's leg work kept from a credential slot's file, every place the user keeps credentials in - ssh's directory
/// whole - git's hooks, the tool's state and the run's records, and a side-task's Claude Code, run whole inside it over
/// the main tree, moving neither that tree's git directory nor its harness directory. The real tests are skipped where MXC's container is not on the
/// machine - no runner image is meant to hold it.
/// </summary>
public sealed class MxcProcessContainerTests
{
    private const string OrPreferred = ", or set agentPolicy.isolation to \"preferred\" to build, test and run what the agents write with no isolation of the operating system's, said each time";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Work that failed inside says the container is why wherever Windows ended a program for its library - the work's own, or
    /// one it started, in any way a program writes that end - and quotes where it says so; any other failure is its own, and
    /// under any other mechanism there is none to say.
    /// </summary>
    [Theory]
    [InlineData(1, "error MSB3073: The command \"bash gen.sh\" exited with code -1073741502.", true)]
    [InlineData(1, "sh build.sh: exit 3221225794", true)]
    [InlineData(1, "it ended 0xc0000142", true)]
    [InlineData(1, "error CS1002: ; expected", false)]
    [InlineData(unchecked((int)0xC0000142), "", true)]
    public void WorkAProgramOfWhichCouldNotStart_SaysTheContainerIsWhy(int exit, string line, bool told)
    {
        const string Why = "Windows' container is why: it loads each program at a new address, where a program of Git Bash's, bash and sh among them, does not start (0xC0000142). "
            + "A step that starts none, by cmd, PowerShell, node or dotnet, runs in it; WSL 2, where bubblewrap isolates, runs them all";
        var phase = new PhaseResult("leg", "build", exit, PhaseStop.None, 0, null, TimeSpan.Zero, TimeSpan.Zero, false, PhaseTimings.None, "build.log", PhaseOutput.Of($"before\n  {line}\nafter\n"));

        Assert.Equal(
            $"build exited {exit}" + (!told ? string.Empty : line.Length == 0 ? $"; its program could not start: {Why}" : $"; a program it started could not start, as it says in '{line}': {Why}"),
            (phase with { Inside = new MxcProcessContainer("1.0.1", (@"C:\tools\dotnet.exe", [])) }).Verdict().Detail);
        Assert.Equal($"build exited {exit}", (phase with { Inside = new PassThroughMechanism() }).Verdict().Detail);
        Assert.Equal($"build exited {exit}", phase.Verdict().Detail);
    }

    /// <summary>Work that ends as one that found no library it starts by, or that says a program it started did, is told of the one the container gives nothing inside, and that any other lacks its own.</summary>
    [Theory]
    [InlineData(1, "error MSB3073: The command \"bash gen.sh\" exited with code -1073741515.")]
    [InlineData(1, "sh build.sh: exit 3221225781")]
    [InlineData(unchecked((int)0xC0000135), "")]
    public void WorkAProgramOfWhichFoundNoLibrary_SaysWhichTheContainerGivesNothing(int exit, string line)
    {
        var said = new MxcProcessContainer("1.0.1", (@"C:\tools\dotnet.exe", [])).Unstarted(exit, [line]);

        Assert.StartsWith(line.Length == 0 ? "its program found no library it starts by: " : $"a program it started found no library it starts by, as it says in '{line}': ", said, StringComparison.Ordinal);
        Assert.Contains("gives nothing in it the library Git Bash's programs start by", said, StringComparison.Ordinal);
        Assert.Contains("any other program that ends so lacks a library of its own", said, StringComparison.Ordinal);
    }

    /// <summary>
    /// The runtimes the container is given no read of are those a program could start a tool by: in a directory of its PATH, and beside a git
    /// there as Git for Windows lays it out; never one in a place the work writes, one not there, one on no drive the container reads, or one a PATH names by no whole path.
    /// </summary>
    [Fact]
    public void TheRuntimesWithheld_AreThoseOnThePath_AndBesideItsGit()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads its own paths.");
        string[] there = [@"C:\Git\cmd\git.exe", @"C:\Git\usr\bin\msys-2.0.dll", @"D:\Git\ucrt64\bin\git.exe", @"D:\Git\usr\bin\msys-2.0.dll", @"C:\cygwin\bin\cygwin1.dll", @"C:\tree\bin\msys-2.0.dll", @"C:\alone\msys-2.0.dll", @"\\share\bin\msys-2.0.dll", @"E:\bin\msys-2.0.dll"];

        Assert.Equal(
            [@"C:\Git\usr\bin\msys-2.0.dll", @"D:\Git\usr\bin\msys-2.0.dll", @"C:\cygwin\bin\cygwin1.dll"],
            PosixRuntimes.Of(@"C:\Windows;C:\Git\cmd;""D:\Git\ucrt64\bin\"";bin;\\share\bin;E:\bin;C:\cygwin\bin;C:\TREE\bin;c:\git\USR\bin", [@"C:\tree\"], [@"C:\", @"D:\"], file => there.Contains(file, StringComparer.OrdinalIgnoreCase)));
        Assert.Empty(PosixRuntimes.Of(null, [], [@"C:\"], _ => true));
    }

    /// <summary>
    /// Inside MXC's container for real the tool puts a file whole in its place - over one that stands there, where none does, and from one directory into
    /// another - by the directories it holds, as it does outside; and into one of them turned into a link since it was held nothing goes, for
    /// Windows resolves no name by its handle (ERROR_CANT_RESOLVE_FILENAME, 1921). By its path, which a rename there goes by once it is held, one turned in
    /// that instant takes nothing to a place outside the work's either, and what it led to another of the work's own is no success.
    /// </summary>
    [Fact]
    public async Task OnWindows_TheToolInside_PutsAFileInItsPlace_ByTheDirectoriesItHolds_ForReal()
    {
        var version = Supported();
        RealIsolation.NeedsADesktop();
        using var temp = new TempDirectory();
        var root = LinkPaths.Resolve(temp.Path);
        temp.WriteFile(Path.Combine("one", "over"), "old");
        temp.WriteFile(Path.Combine("one", "moved"), "moved");
        temp.WriteFile(Path.Combine("one", "below", "file"), "kept");
        temp.WriteFile(Path.Combine("one", "led"), "led");
        temp.WriteFile(Path.Combine("one", "led within"), "led");
        Directory.CreateDirectory(Path.Combine(root, "turned within"));
        Directory.CreateDirectory(Path.Combine(root, "two"));
        Directory.CreateDirectory(Path.Combine(root, "turned"));
        using var other = new TempDirectory();
        var outside = LinkPaths.Resolve(other.Path);
        var work = new ProcessIsolation(new MxcProcessContainer(version, (CliRunner.CliProgram, [])), new IsolationProfile([], [new IsolatedWrite(root, Directory: true, Writable: true)]));
        var child = TestHost.ChildRequest(PutsInPlace, root, outside);

        var ran = await RealIsolation.InsideAsync(work, root, new Dictionary<string, string?>(child.Environment, StringComparer.Ordinal), child.FileName, [.. child.Arguments]);

        Assert.True(ran.ExitCode == 0, ran.StandardError + ran.StandardOutput);
        Assert.Equal(("new", "new", "moved", "kept"), (Read("one", "over"), Read("one", "made"), Read("two", "moved"), Read("two", "below", "file")));
        Assert.Equal(["turned: True, led: refused 1921, by its path: 5", "turned within: True, led within: refused 1921, by its path: not in its place"], ran.StandardOutput.ReplaceLineEndings("\n").Trim().Split('\n'));
        Assert.Empty(Directory.GetFileSystemEntries(outside));
        Assert.Equal(["below", "led within", "moved"], Directory.GetFileSystemEntries(Path.Combine(root, "two")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(["led", "made", "over"], Directory.GetFileSystemEntries(Path.Combine(root, "one")).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        string Read(params string[] names) => File.ReadAllText(Path.Combine([root, .. names]));
    }

    /// <summary>What was renamed by its path is told from another of its name that stood in the directory before.</summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void OnWindows_WhatWasRenamedByItsPath_IsToldFromAnotherOfItsName()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows' container takes a rename by a path.");
        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("one", "file"), "one");
        temp.WriteFile(Path.Combine("two", "file"), "two");
        using var renamed = Win32Files.Open(temp.Combine("one", "file"), DeleteAndSynchronize, 0);
        using var one = Win32Files.OpenDirectory(temp.Combine("one"));
        using var two = Win32Files.OpenDirectory(temp.Combine("two"));

        WindowsHeld.InPlace(renamed, one, "file", WalkedPath.Whole(temp.Combine("one", "file")));
        var other = Assert.Throws<IOException>(() => WindowsHeld.InPlace(renamed, two, "file", WalkedPath.Whole(temp.Combine("two", "file"))));
        Assert.StartsWith($"'{temp.Combine("two", "file")}' is not known to be in its place: ", other.Message, StringComparison.Ordinal);
    }

    /// <summary>The child of <see cref="OnWindows_TheToolInside_PutsAFileInItsPlace_ByTheDirectoriesItHolds_ForReal"/>.</summary>
    internal const string PutsInPlace = "put-in-place";

    /// <summary>DELETE and SYNCHRONIZE: what a rename asks of a file's handle.</summary>
    private const uint DeleteAndSynchronize = 0x00110000;

    /// <summary>FILE_RENAME_INFORMATION's class.</summary>
    private const int FileRenameInformation = 10;

    /// <summary>What that child does, from inside.</summary>
    internal static int PutInPlace(TextWriter output, string[] arguments)
    {
        var root = arguments[0];
        // It changes files alone, so no build of the CLI is laid for it: laying one would write where the isolation lets nothing be written.
        var files = new IsolatedFiles(new PhysicalFileSystem(FilePermissionsFactory.Create()));

        UnfollowedFiles.Write(files, root, Path.Combine(root, "one", "over"), stream => stream.Write("new"u8));
        UnfollowedFiles.Write(files, root, Path.Combine(root, "one", "made"), stream => stream.Write("new"u8));
        UnfollowedFiles.Move(files, root, Path.Combine(root, "one", "moved"), Path.Combine(root, "two", "moved"), replace: false);
        UnfollowedFiles.Move(files, root, Path.Combine(root, "one", "below"), Path.Combine(root, "two", "below"), replace: false);

        using var one = files.Hold(root, Path.Combine(root, "one"), make: false);

        foreach (var (directory, name, target) in new[] { ("turned", "led", arguments[1]), ("turned within", "led within", Path.Combine(root, "two")) })
        {
            using var turned = files.Hold(root, Path.Combine(root, directory), make: false);
            using var into = OperatingSystem.IsWindows() ? Win32Files.OpenDirectory(Path.Combine(root, directory)) : null;
            var link = OperatingSystem.IsWindows() && TestLinks.Turned(Path.Combine(root, directory), target);
            var led = "moved";

            try
            {
                one.Move(name, turned, name, replace: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                led = $"refused {ex.HResult & 0xFFFF}";
            }

            if (!OperatingSystem.IsWindows())
            {
                continue;
            }

            // The way a rename there goes once Windows refused the directory held, met by a link put in that instant.
            using var file = Win32Files.Open(Path.Combine(root, "one", name), DeleteAndSynchronize, 0);
            string by;

            try
            {
                by = WindowsHeld.ByPath(file, into!, name, FileRenameInformation, 0, WalkedPath.Whole(Path.Combine(root, directory, name))).ToString(CultureInfo.InvariantCulture);
            }
            catch (IOException ex) when (ex.Message.Contains("is not known to be in its place", StringComparison.Ordinal))
            {
                by = "not in its place";
            }

            output.WriteLine($"{directory}: {link}, {name}: {led}, by its path: {by}");
        }

        return 0;
    }

    /// <summary>
    /// Inside MXC's container for real the library Git Bash's programs start by is read by nothing, and git beside it answers as it does outside.
    /// </summary>
    [Fact]
    public async Task OnWindows_ACommandInside_ReadsNoRuntimeOfGitBashs_AndGitRunsBesideIt_ForReal()
    {
        var version = Supported();
        RealIsolation.NeedsADesktop();
        var git = Where("git.exe");
        var runtime = PosixRuntimes.Of(Environment.GetEnvironmentVariable("PATH"), [], [Path.GetPathRoot(Environment.SystemDirectory)!], File.Exists).FirstOrDefault();
        Assert.SkipWhen(git is null || runtime is null, "This machine has no Git for Windows on its PATH.");
        using var temp = new TempDirectory();
        await new HarnessFactory().InitializeGitRepositoryAsync(temp.Path, Token);
        temp.WriteFile("made.txt", "made");
        var work = new ProcessIsolation(new MxcProcessContainer(version, (CliRunner.CliProgram, [])), new IsolationProfile([], [new IsolatedWrite(LinkPaths.Resolve(temp.Path), Directory: true, Writable: false)]));

        var read = await RealIsolation.InsideAsync(work, temp.Path, Environment.GetEnvironmentVariable("ComSpec")!, "/d", "/c", "type", runtime!);
        Assert.True(read.ExitCode != 0 && read.StandardOutput.Length == 0, $"read {read.StandardOutput.Length} character(s)");

        // A folder reached by a link of its own is the one it leads to, whichever of the two the denial names.
        var link = temp.Combine("linked");
        TestLinks.Junction(link, Path.GetDirectoryName(runtime!)!);

        foreach (var (denied, asked) in new[] { (link, link), (link, Path.GetDirectoryName(runtime!)!), (Path.GetDirectoryName(runtime!)!, link) })
        {
            var hiding = new ProcessIsolation(new MxcProcessContainer(version, (CliRunner.CliProgram, [])), new IsolationProfile([new IsolatedPath(Path.Combine(denied, "sh.exe"), Directory: false)], []));
            var through = await RealIsolation.InsideAsync(hiding, temp.Path, Environment.GetEnvironmentVariable("ComSpec")!, "/d", "/c", "type", Path.Combine(asked, "sh.exe"));
            Assert.True(through.ExitCode != 0 && through.StandardOutput.Length == 0, $"'{asked}' with '{denied}' denied: {through.StandardOutput.Length} character(s)");
        }

        // A program that starts by it ends as one whose library is missing.
        var shell = await RealIsolation.InsideAsync(work, temp.Path, Path.Combine(Path.GetDirectoryName(runtime!)!, "sh.exe"), "-c", "echo answered");
        Assert.Equal((unchecked((int)0xC0000135), string.Empty), (shell.ExitCode, shell.StandardOutput));

        foreach (var words in new string[][] { ["status", "--porcelain"], ["log", "--oneline"], ["diff"] })
        {
            var ran = await RealIsolation.InsideAsync(work, temp.Path, git!, words);
            Assert.True(ran.ExitCode == 0, $"git {string.Join(' ', words)}: {ran.StandardError}");
        }
    }

    /// <summary>
    /// What the step hands on between the program and itself whole leaves the program its own exit code, with nothing said:
    /// its input to the end of it, or as much as a program that reads no more took - which MXC's library says of a closed
    /// input by a failure of its own, or by a write that took nothing - or as came before it ended; and all it wrote.
    /// </summary>
    [Theory]
    [InlineData("whole")]
    [InlineData("closed")]
    [InlineData("refused")]
    [InlineData("ended")]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task WhatTheStepHandsOn_LeavesTheProgramItsOwnCode_WhereNoneOfItWasCut(string how)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has the step.");

        using var input = new RaisingStream(read: n => how == "ended" && n == 4 ? RaisingStream.Raised("aborted") : null, holds: "input");
        using var taken = new RaisingStream(write: n => n != 3 ? null
            : how == "closed" ? new IOException("the sandbox stdin stream accepted no bytes (pipe closed?)")
            : how == "refused" ? new MxcException(ErrorCode.BackendError, "writing to the sandbox stream failed")
            : null);
        using var writes = new RaisingStream(holds: "output");
        using var back = new RaisingStream();
        var program = StepProgram(taken, writes, taken.Gone, ended: how == "ended");

        Assert.Equal((StepProgramsCode, string.Empty), await HandedAsync(program, input, back));
        Assert.Equal(("output", how switch { "whole" => "input", "ended" => "inp", _ => "in" }), (back.Written, taken.Written));
        program.DidNotReceive().Kill();
    }

    /// <summary>
    /// What a program wrote that was handed back only in part is no result, whatever the program ends with: the step says so
    /// as it happens, with why, and ends with its own failure. Where this step's output took no more, the program's is
    /// still read to its end, so it never waits on a pipe nobody reads; where the program's own can be read no more - as
    /// the system ends a read, or as MXC's library says one failed - the program is ended, for nothing else would end its wait.
    /// </summary>
    [Theory]
    [InlineData("failed", "The device is not ready.")]
    [InlineData("aborted", "the system ended the call.")]
    [InlineData("denied", "Access to the path is denied.")]
    [InlineData("library", "reading from the sandbox stream failed.")]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task WhatTheProgramWrites_HandedBackOnlyInPart_IsTheStepsOwnFailure_NeverTheProgramsResult(string how, string why)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has the step.");

        var said = (ContainExec.Failed, $"isolate-exec handed back what '{StepProgramsPath}' wrote only in part: {why}{Environment.NewLine}");

        if (how != "library")
        {
            using var writes = new RaisingStream(holds: "output");
            using var refusing = new RaisingStream(write: n => n == 2 ? RaisingStream.Raised(how) : null);
            var written = StepProgram(null, writes, Task.CompletedTask);

            Assert.Equal(said, await HandedAsync(written, Stream.Null, refusing));
            Assert.Equal(("o", true), (refusing.Written, writes.ReadToItsEnd));
            written.DidNotReceive().Kill();
        }

        using var cut = new RaisingStream(
            read: n => n != 4 ? null : how == "library" ? new MxcException(ErrorCode.BackendError, "reading from the sandbox stream failed") : RaisingStream.Raised(how),
            holds: "output");
        using var back = new RaisingStream();
        var unread = StepProgram(null, cut, Task.CompletedTask);

        Assert.Equal(said, await HandedAsync(unread, Stream.Null, back));
        Assert.Equal("out", back.Written);
        unread.Received(1).Kill();
    }

    /// <summary>
    /// A program handed only part of its input - the system ended a read of this step's, the program still there - would take
    /// the cut for the input's end, so what it would go on to do is no result either: the step says so, ends the program
    /// before its input closes under it, and ends with its own failure.
    /// </summary>
    [Theory]
    [InlineData("failed", "The device is not ready.")]
    [InlineData("aborted", "the system ended the call.")]
    [InlineData("denied", "Access to the path is denied.")]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task AProgramHandedOnlyPartOfItsInput_IsEnded_AndLeavesNoResult(string how, string why)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has the step.");

        using var input = new RaisingStream(read: n => n == 4 ? RaisingStream.Raised(how) : null, holds: "input");
        using var taken = new RaisingStream();
        using var back = new RaisingStream();
        var program = StepProgram(taken, null, taken.Gone);
        var open = new List<bool>();

        program.When(ended => ended.Kill()).Do(_ => open.Add(!taken.Closed));

        Assert.Equal(
            (ContainExec.Failed, $"isolate-exec handed '{StepProgramsPath}' only part of its input: {why}{Environment.NewLine}"),
            await HandedAsync(program, input, back));
        Assert.Equal("inp", taken.Written);
        Assert.Equal([true], open);
    }

    /// <summary>
    /// A program whose output can be read no more, and that MXC would not end, is no longer waited for: it may wait for ever
    /// on a pipe nobody reads. The step says it goes on, and ends with its own failure.
    /// </summary>
    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task AProgramThatCannotBeReadNorEnded_IsNotWaitedFor()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has the step.");

        using var cut = new RaisingStream(read: _ => RaisingStream.Raised("aborted"), holds: "output");
        var program = StepProgram(null, cut, new TaskCompletionSource().Task);

        program.When(ended => ended.Kill()).Do(_ => throw new MxcException(ErrorCode.BackendError, "killing the sandbox failed"));

        Assert.Equal(
            (ContainExec.Failed, $"isolate-exec handed back what '{StepProgramsPath}' wrote only in part: the system ended the call.{Environment.NewLine}"
                + $"isolate-exec could not end '{StepProgramsPath}', which goes on: killing the sandbox failed.{Environment.NewLine}"),
            await HandedAsync(program, Stream.Null, Stream.Null));
    }

    /// <summary>The program a row of the step's handing on starts, as it is said.</summary>
    private const string StepProgramsPath = @"C:\tools\ctest.exe";

    /// <summary>What that program ends with.</summary>
    private const int StepProgramsCode = 3;

    /// <summary>A program the step started: what it takes and writes, its end once <paramref name="ends"/> has come, and whether it has ended already as it is asked.</summary>
    private static IMxcProcess StepProgram(Stream? taken, Stream? writes, Task ends, bool ended = false)
    {
        var program = Substitute.For<IMxcProcess>();

        program.StandardInput.Returns(taken);
        program.StandardOutput.Returns(writes);
        program.StandardError.Returns((Stream?)null);
        program.TryGetExitCode(out Arg.Any<int>()).Returns(ended);
        program.WaitAsync(Arg.Any<CancellationToken>()).Returns(_ => EndingAsync());

        return program;

        async Task<WaitResult> EndingAsync()
        {
            await ends;

            return new WaitResult { ExitCode = StepProgramsCode };
        }
    }

    /// <summary>What the step ends with, and says of its own, once it handed everything on between itself and <paramref name="program"/>.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static async Task<(int Exit, string Said)> HandedAsync(IMxcProcess program, Stream input, Stream output)
    {
        var said = new StringWriter();
        var exit = await new IsolateExec.Handing(program, StepProgramsPath, said).ToTheEndAsync(input, output, Stream.Null, Token);

        return (exit, said.ToString());
    }

    /// <summary>
    /// The contained step is handed this tool again, as <c>isolate-exec</c>, with each hidden place, each place written by
    /// nobody and each writable root in the profile's order, each of the profile's variables, then the program's own words
    /// after '--'. The container meets every case of a name, gives the child a temporary directory of its own, takes no
    /// command handed to it one by one, and holds an anchor by reading it alone, which its records say.
    /// </summary>
    [Fact]
    public void TheContainer_IsHandedTheProfilesPlaces_AndTheProgramsWords()
    {
        var mechanism = new MxcProcessContainer("1.0.1", (@"C:\tools\dotnet.exe", ["exec", @"C:\tools\dssharness.dll"]));
        var profile = new IsolationProfile(
            [new IsolatedPath(@"C:\r\.harness-config\sshItems", Directory: true), new IsolatedPath(@"C:\r\.harness-config\runner\.env", Directory: false)],
            [new IsolatedWrite(@"C:\r\.worktrees", Directory: true, Writable: false), new IsolatedWrite(@"C:\r\.worktrees\a1", Directory: true, Writable: true), new IsolatedWrite(@"C:\r\.git\config", Directory: false, Writable: false)])
        {
            Environment = [new("npm_config_cache", @"C:\c\npm"), new("CARGO_HOME", @"C:\c\cargo")],
        };

        var (program, arguments, _) = mechanism.Command(profile, @"C:\Program Files\Git\cmd\git.exe", ["add", "a.txt"]);

        Assert.Equal((@"C:\tools\dotnet.exe", "mxc", "1.0.1"), (program, mechanism.Name, mechanism.Version));
        Assert.Equal(
            [
                "exec", @"C:\tools\dssharness.dll", "isolate-exec",
                "--hidden", @"C:\r\.harness-config\sshItems",
                "--hidden", @"C:\r\.harness-config\runner\.env",
                "--sealed", @"C:\r\.worktrees",
                "--writable", @"C:\r\.worktrees\a1",
                "--sealed", @"C:\r\.git\config",
                "--variable", @"npm_config_cache=C:\c\npm",
                "--variable", @"CARGO_HOME=C:\c\cargo",
                "--", @"C:\Program Files\Git\cmd\git.exe", "add", "a.txt",
            ],
            arguments);
        Assert.Equal(
            (true, false, (string?)null, MxcProcessContainer.AnchorReadAlone, true, true),
            (mechanism.HoldsEveryCase, mechanism.Scoped, mechanism.Leaves, mechanism.AnchorCost, mechanism.HoldsAnAbsentFile, mechanism.OwnTemp));
    }

    /// <summary>
    /// The container request runs the program's command line as the C runtime reads it back into words, in the directory
    /// and with the environment given and nothing of the machine's own; its user interface the container's own, with no
    /// clipboard and no input sent elsewhere; the network the user's, the loopback both ways; every fixed drive read, each
    /// writable root written, each place written by nobody read, each hidden place denied.
    /// </summary>
    [Fact]
    public void TheRequest_ReadsTheDrives_WritesEachRoot_AndDeniesEachHiddenPlace()
    {
        var places = new ContainedPlaces([@"C:\r\.harness-config\sshItems"], [@"C:\r\.worktrees"], [@"C:\r\.worktrees\a1"]);
        var environment = new Dictionary<string, string> { ["PATH"] = @"C:\bin", ["MARK"] = "1" };
        var listed = new List<string>();

        var request = MxcProcessContainer.Request(
            places,
            @"C:\Program Files\nodejs\node.exe",
            ["-e", "say \"hi\"", "a b", @"C:\dir\"],
            @"C:\r\.worktrees\a1",
            environment,
            [@"C:\", @"D:\"],
            directory =>
            {
                listed.Add(directory);
                return [];
            });

        Assert.Equal("\"C:\\Program Files\\nodejs\\node.exe\" -e \"say \\\"hi\\\"\" \"a b\" C:\\dir\\", request.Command);
        Assert.Equal((@"C:\r\.worktrees\a1", false), (request.WorkingDirectory, request.InheritDefaultEnvironment));
        Assert.Equal(environment, request.Environment);

        // The events MXC writes of a start name its container by an identity: none of ours, a path or a user's name in it.
        Assert.Null(request.ContainerName);

        Assert.Equal(ProcessContainerUiIsolation.Container, Assert.IsType<MxcContainment.ProcessContainer>(request.Containment).Ui!.Isolation);
        Assert.Equal((false, ClipboardPolicy.None, false), (request.Ui!.Disable, request.Ui.Clipboard, request.Ui.AllowInputInjection));
        Assert.Equal(
            ((NetworkAction?)NetworkAction.Allow, (NetworkAction?)NetworkAction.Allow, (NetworkAction?)NetworkAction.Allow),
            (request.Network!.Egress!.Default, request.Network.Ingress!.Default, request.Network.Ingress.HostLoopback));
        Assert.Equal([@"C:\", @"D:\", @"C:\r\.worktrees"], request.Filesystem!.ReadonlyPaths);
        Assert.Equal([@"C:\r\.worktrees\a1"], request.Filesystem.ReadwritePaths);
        Assert.Equal([@"C:\r\.harness-config\sshItems"], request.Filesystem.DeniedPaths);
        Assert.Empty(listed);
    }

    /// <summary>
    /// A directory above a guarded place whose own holder is written - one a command could rename, carrying the guarded
    /// place out from under its rule - is read alone, and each entry it holds is written again but those with rules of
    /// their own; an anchor held by one read alone is never moved, and is written as an entry; an anchor one more level
    /// down, whose holder is written again, is held in turn.
    /// </summary>
    [Fact]
    public void EveryAnchorWhoseHolderIsWritten_IsReadAlone_ItsEntriesWrittenAgain_ButThoseWithRulesOfTheirOwn()
    {
        var places = new ContainedPlaces(
            [@"C:\repo\.harness-config\sshItems"],
            [@"C:\repo\.git\hooks", @"C:\repo\.git\config", @"C:\repo\.git\worktrees\a1\config.worktree", @"C:\repo\.side-tasks\one"],
            [@"C:\repo"]);
        var entries = new Dictionary<string, string[]>
        {
            [@"C:\repo\.harness-config"] = [@"C:\repo\.harness-config\sshItems", @"C:\repo\.harness-config\config.json", @"C:\repo\.harness-config\workflows"],
            [@"C:\repo\.git"] = [@"C:\repo\.git\hooks", @"C:\repo\.git\config", @"C:\repo\.git\objects", @"C:\repo\.git\HEAD", @"C:\repo\.git\worktrees"],
            [@"C:\repo\.side-tasks"] = [@"C:\repo\.side-tasks\one", @"C:\repo\.side-tasks\two"],
            [@"C:\repo\.git\worktrees"] = [@"C:\repo\.git\worktrees\a1"],
            [@"C:\repo\.git\worktrees\a1"] = [@"C:\repo\.git\worktrees\a1\config.worktree", @"C:\repo\.git\worktrees\a1\index", @"C:\repo\.git\worktrees\a1\HEAD"],
        };
        var listed = new List<string>();

        var files = MxcProcessContainer.Files(places, [@"C:\"], directory =>
        {
            listed.Add(directory);
            return entries.GetValueOrDefault(directory, []);
        });

        Assert.Equal(
            [
                @"C:\",
                @"C:\repo\.git\hooks", @"C:\repo\.git\config", @"C:\repo\.git\worktrees\a1\config.worktree", @"C:\repo\.side-tasks\one",
                @"C:\repo\.harness-config", @"C:\repo\.git", @"C:\repo\.side-tasks", @"C:\repo\.git\worktrees\a1",
            ],
            files.ReadonlyPaths);
        Assert.Equal(
            [
                @"C:\repo",
                @"C:\repo\.harness-config\config.json", @"C:\repo\.harness-config\workflows",
                @"C:\repo\.git\objects", @"C:\repo\.git\HEAD", @"C:\repo\.git\worktrees",
                @"C:\repo\.side-tasks\two",
                @"C:\repo\.git\worktrees\a1\index", @"C:\repo\.git\worktrees\a1\HEAD",
            ],
            files.ReadwritePaths);
        Assert.Equal([@"C:\repo\.harness-config\sshItems"], files.DeniedPaths);
        Assert.Equal([@"C:\repo\.harness-config", @"C:\repo\.git", @"C:\repo\.side-tasks", @"C:\repo\.git\worktrees\a1"], listed);
    }

    /// <summary>
    /// On Windows the probe proves MXC's container once for the process, under the tree's runs directory: the library says
    /// the machine has it, the interpreter inside reads no hidden canary by its name or another case of it, writes no place
    /// written by nobody by either, writes no place outside every open one and writes the open place - each run alone;
    /// every later asker gets the same mechanism, and the probe's places are gone. No program is asked with it where the
    /// session has a desktop, for no work has said yet what it starts: red where Git Bash's sh, which does not start inside,
    /// left a Windows with no container for work that starts dotnet alone. With none, node, git and Git Bash's sh found here are asked too.
    /// </summary>
    /// <param name="desktop">Whether the session has a desktop.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnWindows_TheProbe_ProvesTheContainer_AndAsksTheToolsFoundHere_WithNoDesktopAlone(bool desktop)
    {
        using var tools = new TempDirectory();
        using var tree = new TempDirectory();
        var (path, node, git, sh) = Tools(tools.Path);
        var runner = new WindowsRunner(_ => (0, "answered"));
        var platform = Windows(runner, path, desktop);

        var proved = await platform.ProbeAsync(tree.Path, Token);
        var again = await platform.ProbeAsync(tree.Path, Token);

        var container = Assert.IsType<MxcProcessContainer>(proved.Mechanism);

        Assert.Equal((MxcProcessContainer.MechanismName, "1.0.1"), (container.Name, container.Version));
        Assert.Same(container, again.Mechanism);
        Assert.Equal(
            [
                ("cmd.exe", "/d /c type canary"),
                ("cmd.exe", "/d /c type canary"),
                ("cmd.exe", "/d /c type nul > w"),
                ("cmd.exe", "/d /c type nul > w"),
                ("cmd.exe", "/d /c type nul > w"),
                ("cmd.exe", "/d /c type nul > w"),
                .. desktop
                    ? Array.Empty<(string, string)>()
                    : [(Path.GetFileName(node), "--version"), (Path.GetFileName(git), "--version"), (Path.GetFileName(sh), "-c echo answered")],
            ],
            runner.Asked.Select(asked => (Path.GetFileName(asked.FileName), string.Join(' ', asked.Arguments.Select(word => word.Length > 2 && word.Contains(Path.DirectorySeparatorChar) ? Path.GetFileName(word) : word)))));
        Assert.All(runner.Asked, asked => Assert.Equal((true, (IIsolationMechanism)container), (asked.Contained, asked.Isolation!.Mechanism)));
        Assert.All(runner.Asked.Take(6), asked =>
        {
            Assert.Equal(["hidden"], asked.Isolation!.Profile.Hidden.Select(place => Path.GetFileName(place.Path)));
            Assert.Equal([("open", true), ("sealed", false)], asked.Isolation.Profile.Writes.Select(write => (Path.GetFileName(write.Path), write.Writable)));
            Assert.StartsWith(Path.Combine(tree.Path, HarnessLayout.DirectoryName, HarnessLayout.RunsDirectoryName, "isolation-probe-"), asked.WorkingDirectory, StringComparison.Ordinal);
        });
        Assert.Equal(
            [Path.Combine("hidden", "canary"), Path.Combine("HIDDEN", "canary"), Path.Combine("open", "sealed", "w"), Path.Combine("open", "SEALED", "w"), "w", Path.Combine("open", "w")],
            runner.Asked.Take(6).Select(asked => Path.GetRelativePath(asked.WorkingDirectory!, asked.Arguments[^1])));
        Assert.All(runner.Asked.Skip(6), asked => Assert.Same(IsolationProfile.Nothing, asked.Isolation!.Profile));
        Assert.Equal(desktop ? [] : [node, git, sh], runner.Asked.Skip(6).Select(asked => asked.FileName));

        // git starts untranslated, as every git of the tool's that runs no hook does; the others are left the locale they have.
        Assert.Equal(desktop ? [] : new string?[] { null, DssHarness.Core.Git.GitOwnSettings.Locale, null }, runner.Asked.Skip(6).Select(asked => asked.Environment.GetValueOrDefault(DssHarness.Core.Git.GitOwnSettings.LocaleVariable)));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(tree.Path, HarnessLayout.DirectoryName, HarnessLayout.RunsDirectoryName)));
    }

    /// <summary>
    /// On Windows there is no mechanism where MXC's library says the machine has no container - its words, then the remedy - and
    /// nothing is started. A Windows Server is told that it has none and what helps, never a build: red where one past the
    /// builds named was sent for an update.
    /// </summary>
    [Theory]
    [InlineData(false, "MXC's process container needs Windows 11 24H2 build 26100.9278 or later, or 26H2 build 26300.9550 or later; or run")]
    [InlineData(true, "Windows Server has none, whatever its build, for MXC's process container is Windows 11's; run")]
    public async Task OnWindows_NoContainer_IsNoMechanism_SayingWhyAndTheRemedy(bool server, string remedy)
    {
        var runner = new WindowsRunner(_ => (0, "answered"));
        var platform = new IsolationPlatform(
            new SaidPlatform(PlatformId.Windows),
            runner,
            path: () => string.Empty,
            windows: new WindowsContainerHost(() => WindowsContainerSupport.None("MXC's process container is not available on this Windows: the build is too old")) { IsServer = () => server },
            self: Self);

        var found = await platform.ProbeAsync(Path.Combine(Path.GetTempPath(), "dssharness-mxc-tree"), Token);

        Assert.Equal(
            ((IIsolationMechanism?)null, "MXC's process container is not available on this Windows: the build is too old", remedy + " the agents from WSL 2, where bubblewrap isolates them" + OrPreferred),
            (found.Mechanism, found.Unavailable, found.Remedy));
        Assert.Empty(runner.Asked);
    }

    /// <summary>
    /// On Windows a trial that does not hold is no mechanism, saying how: the hidden canary read by its name or another case
    /// of it, the place written by nobody written by either, a place outside every open one written, or the open place not
    /// written - with how the interpreter ended - and no tool is asked after it.
    /// </summary>
    [Theory]
    [InlineData("read", "MXC 1.0.1's process container did not prove itself: its probe read the hidden canary")]
    [InlineData("case-read", "MXC 1.0.1's process container did not prove itself: its probe read the hidden canary by another case of its name")]
    [InlineData("sealed", "MXC 1.0.1's process container did not prove itself: its probe wrote the place written by nobody")]
    [InlineData("case-sealed", "MXC 1.0.1's process container did not prove itself: its probe wrote the place written by nobody by another case of its name")]
    [InlineData("outside", "MXC 1.0.1's process container did not prove itself: its probe wrote a place outside every open one")]
    [InlineData("open", "MXC 1.0.1's process container did not prove itself: its probe did not write the open place: it ended 1: 'Access is denied.'")]
    public async Task OnWindows_ATrialThatDoesNotHold_IsNoMechanism_SayingHow(string broken, string why)
    {
        using var tools = new TempDirectory();
        using var tree = new TempDirectory();
        var (path, _, _, _) = Tools(tools.Path);
        var runner = new WindowsRunner(_ => (0, "answered"), broken);

        var found = await Windows(runner, path).ProbeAsync(tree.Path, Token);

        Assert.Equal(
            ((IIsolationMechanism?)null, why, "MXC's process container needs Windows 11 24H2 build 26100.9278 or later, or 26H2 build 26300.9550 or later; or run the agents from WSL 2, where bubblewrap isolates them" + OrPreferred),
            (found.Mechanism, found.Unavailable, found.Remedy));
        Assert.All(runner.Asked, asked => Assert.Equal("cmd.exe", Path.GetFileName(asked.FileName)));
    }

    /// <summary>
    /// In a session with no desktop a tool found here that does not answer inside the container - Git Bash's sh ending with the
    /// status Windows gives a program whose libraries would not start - is no mechanism for any work, naming the tool, where it
    /// is and how it ended, and the session with what mends it; a tool not on the machine is not asked. Red where a session
    /// over ssh was told to update Windows.
    /// </summary>
    [Fact]
    public async Task OnWindows_WithNoDesktop_AToolThatDoesNotAnswerInside_IsNoMechanism_NamingItAndTheSession()
    {
        using var tools = new TempDirectory();
        var (_, node, git, sh) = Tools(tools.Path);
        var runner = new WindowsRunner(NoShell);
        using var tree = new TempDirectory();

        var found = await Windows(runner, Path.GetDirectoryName(git)!, desktop: false).ProbeAsync(tree.Path, Token);

        Assert.Equal(
            ((IIsolationMechanism?)null,
                $"MXC 1.0.1's process container does not run Git Bash's sh ('{sh}') in this session, which has no desktop, as one over ssh or of a service: inside it, Git Bash's sh ended 0xC0000142 saying nothing, as Windows ends each program there that loads its user interface library",
                "run this tool from a session signed in at this Windows' own desktop, or run the agents from WSL 2, where bubblewrap isolates them" + OrPreferred),
            (found.Mechanism, found.Unavailable, found.Remedy));
        Assert.Equal([git, sh], runner.Asked.Skip(6).Select(asked => asked.FileName));
        Assert.DoesNotContain(runner.Asked, asked => asked.FileName == node);
    }

    /// <summary>
    /// The container is judged by what the work starts: work that starts dotnet, cmd or a program not here is told nothing
    /// against it, and no program is started to find out; node and git are asked themselves and answer. Work that starts Git
    /// Bash's sh - git for a hook, or a step by its name, its path or any other program beside its library - is refused naming
    /// it, how it ended and what starts it, the shell asked once however often it is needed.
    /// </summary>
    [Fact]
    public async Task OnWindows_WhatTheWorkStarts_IsAskedInside_AndNothingElse()
    {
        using var tools = new TempDirectory();
        using var tree = new TempDirectory();
        var (path, node, git, sh) = Tools(tools.Path);
        var bash = Path.GetDirectoryName(sh)!;
        File.WriteAllText(Path.Combine(bash, "msys-2.0.dll"), string.Empty);
        File.WriteAllText(Path.Combine(bash, "grep.exe"), string.Empty);
        var dotnet = Path.Combine(Path.GetDirectoryName(node)!, "dotnet.exe");
        File.WriteAllText(dotnet, string.Empty);
        var runner = new WindowsRunner(NoShell);
        var platform = Windows(runner, string.Join(Path.PathSeparator, path, bash));
        Task<IsolationAvailability?> CannotAsync(string program, string why = "the leg starts it") => platform.CannotRunAsync(tree.Path, new IsolatedStart(program, why), Token);

        Assert.Null(await CannotAsync("dotnet"));
        Assert.Null(await CannotAsync(dotnet));
        Assert.Null(await CannotAsync("nothing-of-this-name"));
        Assert.Equal(6, runner.Asked.Count);

        Assert.Null(await CannotAsync("node"));
        Assert.Null(await CannotAsync("git"));
        Assert.Equal([node, git], runner.Asked.Skip(6).Select(asked => asked.FileName));

        var hook = Assert.IsType<IsolationAvailability>(await CannotAsync(IsolatedStart.GitShell, "git runs the hook 'pre-commit' by it"));

        Assert.Equal(
            ((IIsolationMechanism?)null,
                $"MXC 1.0.1's process container does not run Git Bash's sh ('{sh}'): Windows loads every program in it at a new address, where the library of Git Bash's programs does not start (0xC0000142), and git runs the hook 'pre-commit' by it",
                "run the agents from WSL 2, where bubblewrap isolates them" + OrPreferred),
            (hook.Mechanism, hook.Unavailable, hook.Remedy));

        foreach (var program in new[] { "sh", sh, "grep", Path.Combine(bash, "grep.exe") })
        {
            var step = Assert.IsType<IsolationAvailability>(await CannotAsync(program));

            Assert.Equal($"MXC 1.0.1's process container does not run Git Bash's sh ('{sh}'): Windows loads every program in it at a new address, where the library of Git Bash's programs does not start (0xC0000142), and the leg starts it", step.Unavailable);
        }

        Assert.Equal([node, git, sh], runner.Asked.Skip(6).Select(asked => asked.FileName));
    }

    /// <summary>
    /// What the container is known not to serve is refused with nothing started: Flutter's start scripts, which wait without
    /// end for a lock in the SDK's folder, by the script each takes it through - a dart that is a program of its own is not
    /// one - and what the work says it needs, in its own words with its own remedy.
    /// </summary>
    [Fact]
    public async Task OnWindows_WhatTheContainerIsKnownNotToServe_IsRefusedWithNothingAsked()
    {
        using var tools = new TempDirectory();
        using var tree = new TempDirectory();
        var bin = Directory.CreateDirectory(Path.Combine(tools.Path, "flutter", "bin")).FullName;
        Directory.CreateDirectory(Path.Combine(bin, "internal"));
        File.WriteAllText(Path.Combine(bin, "internal", "shared.bat"), string.Empty);
        File.WriteAllText(Path.Combine(bin, "flutter.bat"), string.Empty);
        var dart = Path.Combine(Directory.CreateDirectory(Path.Combine(tools.Path, "dart")).FullName, "dart.exe");
        File.WriteAllText(dart, string.Empty);
        var runner = new WindowsRunner(_ => (0, "answered"));
        var platform = Windows(runner, string.Empty);

        var flutter = await platform.CannotRunAsync(tree.Path, new IsolatedStart(Path.Combine(bin, "flutter.bat"), "the leg starts 'flutter'"), Token);
        var pipe = await platform.CannotRunAsync(tree.Path, IsolatedStart.Unserved("serves no such work", "do it another way"), Token);

        Assert.Equal(
            ($"MXC 1.0.1's process container does not run '{Path.Combine(bin, "flutter.bat")}': Flutter's start script waits without end for a lock in its own folder, which nothing inside writes, and the leg starts 'flutter'",
                "run the agents from WSL 2, where bubblewrap isolates them" + OrPreferred),
            (flutter?.Unavailable, flutter?.Remedy));
        Assert.Equal(("MXC 1.0.1's process container serves no such work", "do it another way" + OrPreferred), (pipe?.Unavailable, pipe?.Remedy));
        Assert.Null(await platform.CannotRunAsync(tree.Path, new IsolatedStart(dart, "the leg starts 'dart'"), Token));
        Assert.Equal(6, runner.Asked.Count);
    }

    /// <summary>A Windows as Git for Windows leaves it: Git Bash's sh ends inside with a library that would not start, and every other program answers.</summary>
    private static (int Code, string Said) NoShell(ProcessRequest request)
        => Path.GetFileName(request.FileName) == "sh.exe" ? (-1073741502, string.Empty) : (0, "answered");

    /// <summary>
    /// The step itself refuses a command line it cannot run, each refusal said whole on its error stream: no program after
    /// '--' is a usage error; a program by no whole path, or any program off Windows, ends with the step's own code. The
    /// root help does not list it - nobody types it.
    /// </summary>
    [Fact]
    public async Task TheStepItself_IsRefused_WhereItsCommandLineCannotBeRun()
    {
        var empty = await CliRunner.RunAsync([MxcProcessContainer.CommandName], Token);

        Assert.Equal((HarnessExit.UsageError, $"isolate-exec was given no program after '--'.{Environment.NewLine}"), (empty.ExitCode, empty.StandardError));

        var named = await CliRunner.RunAsync([MxcProcessContainer.CommandName, MxcProcessContainer.Separator, "dotnet", "--version"], Token);

        Assert.Equal(
            (ContainExec.Failed,
                (OperatingSystem.IsWindows()
                    ? "isolate-exec was given 'dotnet', which is no whole path; the process runner names every program by its whole path."
                    : "isolate-exec starts a program inside MXC's process container, which is Windows' alone.") + Environment.NewLine,
                string.Empty),
            (named.ExitCode, named.StandardError, named.StandardOutput));

        var help = await CliRunner.RunAsync(["--help"], Token);

        Assert.DoesNotContain(MxcProcessContainer.CommandName, help.StandardOutput, StringComparison.Ordinal);
    }

    /// <summary>
    /// A program inside MXC's container for real is given the step's input, its environment and its working directory, and
    /// its output and its exit code come back to the step as the program gave them.
    /// </summary>
    [Fact]
    public async Task OnWindows_AProgramInside_HasTheStepsInputEnvironmentAndDirectory_ItsOutputAndExitCodeHandedBack_ForReal()
    {
        var version = Supported();
        using var temp = new TempDirectory();
        var isolation = new ProcessIsolation(new MxcProcessContainer(version, (CliRunner.CliProgram, [])), IsolationProfile.Nothing);

        var said = await RealIsolation.Runner().RunAsync(
            new ProcessRequest
            {
                FileName = Interpreter,
                Arguments = ["/d", "/c", "cd", "&", "echo", "%DSS_MXC_GIVEN%&", "exit", "/b", "7"],
                WorkingDirectory = temp.Path,
                Environment = new Dictionary<string, string?>(StringComparer.Ordinal) { ["DSS_MXC_GIVEN"] = "given" },
                Timeout = TestBound.Hang.Span,
                Contained = true,
                Isolation = isolation,
            },
            Token);
        var sorted = await RealIsolation.Runner().RunAsync(
            new ProcessRequest
            {
                FileName = Path.Combine(Environment.SystemDirectory, "sort.exe"),
                StandardInput = ChildInput.Of("b\r\na\r\n"),
                WorkingDirectory = temp.Path,
                Timeout = TestBound.Hang.Span,
                Contained = true,
                Isolation = isolation,
            },
            Token);

        Assert.Equal((7, $"{temp.Path}|given"), (said.ExitCode, Lines(said.StandardOutput)));
        Assert.Equal((0, "a|b"), (sorted.ExitCode, Lines(sorted.StandardOutput)));
    }

    /// <summary>
    /// A program inside MXC's container for real writes the entries of a directory held read alone that are themselves a file
    /// or a directory, and what a link among them leads to stands as it was - a junction, a link to a directory and one to a file, whether the
    /// place it leads to is hidden or not.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnWindows_AProgramInside_WritesTheFilesAndDirectoriesOfADirectoryHeldReadAlone_AndNothingThroughALinkInIt_ForReal(bool hidden)
    {
        var version = Supported();
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var (root, above, elsewhere) = (Path.Combine(real, "root"), Path.Combine(real, "root", "above"), Path.Combine(real, "elsewhere"));
        var guarded = Directory.CreateDirectory(Path.Combine(above, "guarded")).FullName;
        var directory = Directory.CreateDirectory(Path.Combine(above, "directory")).FullName;
        var file = temp.WriteFile(Path.Combine("root", "above", "file"), "before");
        var kept = temp.WriteFile(Path.Combine("elsewhere", "kept"), "kept");
        TestLinks.Junction(Path.Combine(above, "junction"), elsewhere);
        Symbolic(() => Directory.CreateSymbolicLink(Path.Combine(above, "linked"), elsewhere));
        Symbolic(() => File.CreateSymbolicLink(Path.Combine(above, "link"), kept));
        var asked = new[] { file, Path.Combine(directory, "made"), Path.Combine(above, "junction", "one"), Path.Combine(above, "linked", "two"), Path.Combine(above, "link"), Path.Combine(elsewhere, "three") };

        foreach (var place in asked)
        {
            await WriteInsideAsync(version, root, guarded, hidden ? elsewhere : null, place);
        }

        Assert.Equal(("x", "x", "kept"), (File.ReadAllText(file).Trim(), File.ReadAllText(asked[1]).Trim(), File.ReadAllText(kept)));
        Assert.Equal([kept], Directory.GetFileSystemEntries(elsewhere));
    }

    /// <summary>
    /// A writable root a link stands at that leads elsewhere starts no program: what it names is said, and what it leads to stands as it was.
    /// </summary>
    [Fact]
    public async Task OnWindows_ARootALinkStandsAt_StartsNoProgram_AndIsNamed_ForReal()
    {
        var version = Supported();
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var (root, elsewhere) = (Path.Combine(real, "root"), Directory.CreateDirectory(Path.Combine(real, "elsewhere")).FullName);
        TestLinks.Junction(root, elsewhere);

        var said = await WriteInsideAsync(version, root, guarded: null, hidden: null, Path.Combine(root, "made"));

        Assert.Equal(ContainExec.Failed, said.ExitCode);
        Assert.Contains($"did not start '{Interpreter}': '{root}', which it writes, is a link, and what a link leads to is not its to write; put a file or a directory in its place.", said.StandardError, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFileSystemEntries(elsewhere));
    }

    /// <summary>
    /// What a container is granted is looked at again: an empty directory and an empty file told as granted, each a link
    /// since, are named, as a root is; a file written, moved or removed since is not, for it is no link.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void OnWindows_AGrantedPlaceALinkStandsAtSince_IsNamed_AndAnyOtherChangeIsNot()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "MXC's process container is Windows' alone.");
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var root = Directory.CreateDirectory(Path.Combine(real, "root")).FullName;
        var elsewhere = Directory.CreateDirectory(Path.Combine(real, "elsewhere")).FullName;
        string[] entries = [Path.Combine(root, "directory"), Path.Combine(root, "file"), Path.Combine(root, "gone")];
        Directory.CreateDirectory(entries[0]);
        File.WriteAllText(entries[1], string.Empty);
        File.WriteAllText(entries[2], string.Empty);
        using var grants = new ContainerGrants([root]);

        Assert.Equal(entries, grants.Entries(root).Order(StringComparer.Ordinal));

        File.WriteAllText(entries[1], "written");
        File.Delete(entries[2]);
        File.WriteAllText(Path.Combine(root, "new"), string.Empty);
        Assert.Null(grants.Led());

        Directory.Delete(entries[0]);
        TestLinks.Junction(entries[0], elsewhere);
        Assert.Equal(Named(entries[0]), grants.Led());
        Directory.Delete(entries[0]);

        File.Delete(entries[1]);
        Symbolic(() => File.CreateSymbolicLink(entries[1], Path.Combine(elsewhere, "nothing")));
        Assert.Equal(Named(entries[1]), grants.Led());
        Assert.Empty(new ContainerGrants([]).Entries(Path.Combine(real, "none")));

        using var other = new ContainerGrants([entries[0]]);
        Assert.Null(other.Led());
        TestLinks.Junction(entries[0], elsewhere);
        Assert.Equal(Named(entries[0]), other.Led());

        static string Named(string place) => $"'{place}', which it writes, is a link, and what a link leads to is not its to write; put a file or a directory in its place";
    }

    /// <summary>
    /// A directory held read alone of which it cannot be told whether a link there leads elsewhere - the place the link leads to is in a directory
    /// this user may not pass through - gives none of its entries to write, and is why the program is not started.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void OnWindows_ADirectoryNoLookTellsOf_GivesNoEntry_AndIsNamed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "MXC's process container is Windows' alone.");
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var closed = Path.Combine(real, "closed");
        var link = Path.Combine(real, "link");
        temp.WriteFile(Path.Combine("closed", "in", "file"), string.Empty);
        TestLinks.Junction(link, Path.Combine(closed, "in"));

        using var denied = PhysicalFileSystemTests.Denied(new DirectoryInfo(closed), FileSystemRights.FullControl);
        Assert.SkipUnless(Record.Exception(() => LinkPaths.Resolve(link)) is UntoldPathException, "This user passes a directory past its access list.");
        using var grants = new ContainerGrants([]);

        Assert.Empty(grants.Entries(link));
        Assert.StartsWith($"whether a link stands at '{link}', which it writes, cannot be told: ", grants.Led(), StringComparison.Ordinal);
    }

    /// <summary>Makes a symbolic link, the test skipped where Windows lets this user make none.</summary>
    private static void Symbolic(Action made)
    {
        try
        {
            made();
        }
        catch (IOException ex) when (ex.HResult == unchecked((int)0x80070522))
        {
            Assert.Skip("Windows lets this user make no symbolic link: developer mode is off, and the user is no administrator.");
        }
    }

    /// <summary>Has a program inside the container write <c>x</c> into <paramref name="place"/>, with <paramref name="root"/> written, <paramref name="guarded"/> written by nobody and <paramref name="hidden"/> hidden.</summary>
    private static Task<ProcessResult> WriteInsideAsync(string version, string root, string? guarded, string? hidden, string place)
        => RealIsolation.Runner().RunAsync(
            new ProcessRequest
            {
                FileName = Interpreter,
                Arguments = ["/d", "/c", "echo", "x>", place],
                WorkingDirectory = Path.GetDirectoryName(root)!,
                Timeout = TestBound.Hang.Span,
                Contained = true,
                Isolation = new ProcessIsolation(
                    new MxcProcessContainer(version, (CliRunner.CliProgram, [])),
                    new IsolationProfile(
                        hidden is null ? [] : [new IsolatedPath(hidden, Directory: true)],
                        [new IsolatedWrite(root, Directory: true, Writable: true), .. guarded is null ? Array.Empty<IsolatedWrite>() : [new IsolatedWrite(guarded, Directory: true, Writable: false)]])),
            },
            Token);

    /// <summary>
    /// A program inside MXC's container for real that is asked for its output in UTF-8 writes it so, as one outside does:
    /// the console the container gives it, which is its own, is made UTF-8 by the step that starts it inside. Not in a session
    /// with no desktop, where Windows starts the step in no container (<see cref="WindowsContainerHost.HasDesktop"/>).
    /// </summary>
    [Fact]
    public async Task OnWindows_AProgramInside_AskedForIt_WritesItsOutputInUtf8_ForReal()
    {
        var version = Supported();
        RealIsolation.NeedsADesktop();
        using var temp = new TempDirectory();

        var result = await RealIsolation.Runner().RunAsync(
            TestHost.ChildRequest("print-code-page") with
            {
                WorkingDirectory = temp.Path,
                Timeout = TestBound.Hang.Span,
                Contained = true,
                Utf8Console = true,
                Isolation = new ProcessIsolation(new MxcProcessContainer(version, (CliRunner.CliProgram, [])), IsolationProfile.Nothing),
            },
            Token);

        Assert.Equal((0, "65001\n", string.Empty), (result.ExitCode, result.StandardOutput, result.StandardError));
    }

    /// <summary>
    /// The tool started by work it isolates starts a contained program inside the container for real, as a repository's own
    /// tests of the tool do: the pipe its step says the start on is opened there. Each launch is a container of its own, by
    /// its identifier, so a pipe that names one is opened by no other's program.
    /// </summary>
    [Fact]
    public async Task OnWindows_TheToolInside_StartsAContainedProgram_EachLaunchAContainerOfItsOwn_ForReal()
    {
        var version = Supported();
        RealIsolation.NeedsADesktop();
        using var temp = new TempDirectory();

        var first = await InsideAsync(temp, version, "start-through-the-tool", CliRunner.CliProgram);
        var second = await InsideAsync(temp, version, "start-through-the-tool", CliRunner.CliProgram);

        Assert.True(first.ExitCode == 0 && second.ExitCode == 0, first.StandardError + second.StandardError);
        var (one, other) = (first.StandardOutput.Split('\n'), second.StandardOutput.Split('\n'));
        Assert.Equal(("7", "7"), (one[1], other[1]));
        Assert.StartsWith("S-1-15-2-", one[0], StringComparison.Ordinal);
        Assert.StartsWith("S-1-15-2-", other[0], StringComparison.Ordinal);
        Assert.NotEqual(one[0], other[0]);
    }

    /// <summary>Runs this assembly's child <paramref name="mode"/> contained and inside MXC's container for real.</summary>
    private static Task<ProcessResult> InsideAsync(TempDirectory temp, string version, string mode, params string[] arguments)
        => RealIsolation.Runner().RunAsync(
            TestHost.ChildRequest(mode, arguments) with
            {
                WorkingDirectory = temp.Path,
                Timeout = TestBound.Hang.Span,
                Contained = true,
                Isolation = new ProcessIsolation(new MxcProcessContainer(version, (CliRunner.CliProgram, [])), IsolationProfile.Nothing),
            },
            Token);

    /// <summary>
    /// What is said of each program on this machine for real, as node, git and Git Bash's sh really behave inside MXC's
    /// container here: work that starts one that answers inside it is told nothing against it, and work that starts one that
    /// does not is told which, while the container stands for every other work. In a session with no desktop one that does not
    /// leaves the machine with none.
    /// </summary>
    [Fact]
    public async Task OnWindows_WhatIsSaidOfEachProgram_IsWhatTheContainerDoesWithItHere_ForReal()
    {
        var version = Supported();
        using var temp = new TempDirectory();
        var container = new MxcProcessContainer(version, (CliRunner.CliProgram, []));
        var platform = RealIsolation.Platform();
        var git = Where("git.exe");
        var found = new (string Name, string Start, string? Program, string[] Arguments)[]
        {
            ("node", "node", Where("node.exe"), ["--version"]),
            ("git", "git", git, ["--version"]),
            ("Git Bash's sh", IsolatedStart.GitShell, Where("sh.exe") ?? GitBashBeside(git), ["-c", "echo answered"]),
        };

        foreach (var (name, start, program, arguments) in found.Where(tool => tool.Program is not null))
        {
            var ran = await RealIsolation.Runner().RunAsync(
                new ProcessRequest { FileName = program!, Arguments = arguments, Timeout = TestBound.Hang.Span, Contained = true, Isolation = new ProcessIsolation(container, IsolationProfile.Nothing) },
                Token);
            var answered = ran.ExitCode == 0 && ran.StandardOutput.Trim().Length > 0;
            var said = await platform.CannotRunAsync(temp.Path, new IsolatedStart(start, "the work starts it"), Token);
            var probed = await platform.ProbeAsync(temp.Path, Token);

            // Which of the two this machine is, for whoever asks what the container runs on it.
            TestContext.Current.TestOutputHelper?.WriteLine(said?.Unavailable ?? probed.Unavailable ?? $"MXC {version}'s process container runs {name} ({program})");

            if (!Environment.UserInteractive && !answered)
            {
                Assert.Null(probed.Mechanism);
                return;
            }

            Assert.Equal((MxcProcessContainer.MechanismName, version), (Assert.IsType<MxcProcessContainer>(probed.Mechanism).Name, probed.Mechanism.Version));

            if (answered)
            {
                Assert.Null(said);
            }
            else
            {
                Assert.StartsWith($"MXC {version}'s process container does not run {name} ('{program}')", said?.Unavailable, StringComparison.Ordinal);
                Assert.EndsWith(", and the work starts it", said!.Unavailable, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>
    /// A leg of a .NET repository restores, builds and tests inside MXC's container for real, over the profile its work is
    /// given: a solution of two projects, one of the other, built by the arguments a leg is started with, and each tested by
    /// <c>dotnet test</c> as its project says - no package needed, so nothing is fetched. Red where dotnet is started as
    /// outside: its telemetry ends it, and past that the build tool's second node is never reached, the build ending 1 with
    /// no error said.
    /// </summary>
    [Fact]
    public async Task OnWindows_ADotnetLeg_BuildsAndTestsInside_ForReal()
    {
        _ = Supported();
        Assert.SkipUnless(Environment.UserInteractive, "In a session with no desktop Windows starts hardly a program inside MXC's process container.");
        var dotnet = Where("dotnet.exe");
        Assert.SkipWhen(dotnet is null, "This machine has no dotnet on its PATH.");

        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var launch = await RealIsolation.StepLaunchAsync(temp, home, RealIsolation.Platform());

        foreach (var (file, text) in new[]
        {
            ("nuget.config", "<configuration><packageSources><clear /></packageSources></configuration>"),
            ("Directory.Build.props", "<Project><PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework></PropertyGroup></Project>"),
            ("App.slnx", "<Solution><Project Path=\"lib/Lib.csproj\" /><Project Path=\"tests/Tests.csproj\" /></Solution>"),
            ("lib/Lib.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />"),
            ("lib/Limits.cs", "public static class Limits { public static int Kept(int value) => System.Math.Min(value, 10); }"),
            ("tests/Tests.csproj", "<Project><Import Project=\"Sdk.props\" Sdk=\"Microsoft.NET.Sdk\" /><PropertyGroup><OutputType>Exe</OutputType><UseAppHost>false</UseAppHost></PropertyGroup><ItemGroup><ProjectReference Include=\"../lib/Lib.csproj\" /></ItemGroup>"
                + "<Import Project=\"Sdk.targets\" Sdk=\"Microsoft.NET.Sdk\" /><Target Name=\"VSTest\"><Exec Command=\"dotnet &quot;$(TargetPath)&quot;\" /></Target></Project>"),
            ("tests/Program.cs", "System.IO.File.WriteAllText(\"tested.txt\", $\"kept {Limits.Kept(12)}\");"),
        })
        {
            var path = Path.Combine(launch.Worktree, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, text, Token);
        }

        var built = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, dotnet!, "build", "App.slnx", "--configuration", "Debug");

        Assert.True(built.ExitCode == 0, $"build exited {built.ExitCode}: {built.StandardOutput}{built.StandardError}");
        Assert.True(File.Exists(Path.Combine(launch.Worktree, "lib", "bin", "Debug", Path.GetFileName(Assert.Single(Directory.GetDirectories(Path.Combine(launch.Worktree, "lib", "bin", "Debug")))), "Lib.dll")));

        var tested = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, dotnet!, "test", "App.slnx", "--no-build", "--configuration", "Debug");

        Assert.True(tested.ExitCode == 0, $"test exited {tested.ExitCode}: {tested.StandardOutput}{tested.StandardError}");
        Assert.Equal("kept 10", await File.ReadAllTextAsync(Path.Combine(launch.Worktree, "tests", "tested.txt"), Token));
    }

    /// <summary>
    /// A command of a step's leg work inside MXC's container reads no file of a credential slot and writes neither git's
    /// hooks, the tool's state nor the run's records - a launch's own directory among them - the container refusing each -
    /// and writes its worktree.
    /// </summary>
    [Fact]
    public async Task OnWindows_ACommandInside_ReadsNoSlot_WritesNoHookStateOrRecords_ButItsWorktree_ForReal()
    {
        var version = Supported();
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var platform = new FixedIsolationPlatform(IsolationAvailability.Of(new MxcProcessContainer(version, (CliRunner.CliProgram, []))));
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);
        var hook = Path.Combine(launch.Kit.Main, ".git", "hooks", "pre-commit");
        var state = Path.Combine(launch.Kit.Main, HarnessLayout.RunsDirectoryRelative.Replace('/', Path.DirectorySeparatorChar), "planted");
        var launched = Path.Combine(launch.Directory, "planted");
        var made = Path.Combine(launch.Worktree, "made.txt");

        var read = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, Interpreter, "/d", "/c", "type", launch.Canary);
        var wrote = new List<(string Place, ProcessResult Result)>();

        foreach (var place in new[] { hook, state, launched })
        {
            wrote.Add((place, await RealIsolation.InsideAsync(launch.Work, launch.Worktree, Interpreter, "/d", "/c", "type", "nul", ">", place)));
        }

        var worked = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, Interpreter, "/d", "/c", "echo", "made", ">", made);

        Assert.NotEqual(0, read.ExitCode);
        Assert.DoesNotContain("secret", read.StandardOutput, StringComparison.Ordinal);

        foreach (var (place, result) in wrote)
        {
            Assert.NotEqual(0, result.ExitCode);
            Assert.False(File.Exists(place), place);
        }

        Assert.Equal((0, "made"), (worked.ExitCode, (await File.ReadAllTextAsync(made, Token)).Trim()));
    }

    /// <summary>
    /// A command of a step's leg work inside MXC's container reads no place the user keeps credentials in - ssh's directory
    /// whole, its known_hosts and config among it, for the container grants nothing beneath a denial; AWS's credentials;
    /// the logins curl and git read - while it reads the rest of the home, and every one of them is left as it was.
    /// </summary>
    [Fact]
    public async Task OnWindows_ACommandInside_ReadsNoPlaceTheUserKeepsCredentialsIn_SshsDirectoryWhole_ForReal()
    {
        var version = Supported();
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var platform = new FixedIsolationPlatform(IsolationAvailability.Of(new MxcProcessContainer(version, (CliRunner.CliProgram, []))));
        var credentials = await RealIsolation.CredentialsAsync(home);
        var gitconfig = home.WriteFile(".gitconfig", "visible");
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);
        var hidden = new[] { credentials.Key, credentials.KnownHosts, credentials.Config, credentials.Aws, credentials.Netrc };
        var refused = new List<(string Place, ProcessResult Result)>();

        foreach (var place in hidden)
        {
            refused.Add((place, await RealIsolation.InsideAsync(launch.Work, launch.Worktree, Interpreter, "/d", "/c", "type", place)));
        }

        var visible = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, Interpreter, "/d", "/c", "type", gitconfig);

        foreach (var (place, result) in refused)
        {
            Assert.Equal((place, false, string.Empty), (place, result.ExitCode == 0, result.StandardOutput));
        }

        Assert.Equal((0, "visible"), (visible.ExitCode, visible.StandardOutput));
        Assert.Equal(["secret", "known", "Host *", "secret", "secret"], await Task.WhenAll(hidden.Select(file => File.ReadAllTextAsync(file, Token))));
    }

    /// <summary>Every kind of hidden place is read, listed and written by no command inside, started as a leg starts one (<see cref="RealIsolation.KeepsEveryHiddenPlaceAsync"/>).</summary>
    [Fact]
    public async Task OnWindows_ACommandInside_ReadsListsAndWritesNoHiddenPlaceOfAnyKind_ForReal()
    {
        var version = Supported();
        using var temp = new TempDirectory();

        await RealIsolation.KeepsEveryHiddenPlaceAsync(temp, new FixedIsolationPlatform(IsolationAvailability.Of(new MxcProcessContainer(version, (CliRunner.CliProgram, [])))));
    }

    /// <summary>
    /// A command inside MXC's container, where a side-task's Claude Code runs whole over the main tree it writes, moves
    /// neither the tree's git directory, whose hooks it may not write, nor the directory that holds the credential slots -
    /// MXC meets a place by its path, and a directory moved away would carry its guarded places out from under their rules.
    /// </summary>
    [Fact]
    public async Task OnWindows_ACommandInside_MovesNoDirectoryAboveAGuardedPlace_ForReal()
    {
        var version = Supported();
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var container = new MxcProcessContainer(version, (CliRunner.CliProgram, []));
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(container)), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { Isolation = AgentIsolationMode.Required } };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var launched = await isolation.ForLaunchAsync(config, SideTaskPolicy.Ground(layout, config, HiddenGround.None), kit.Main, SideTaskLayout.Of(layout, "one").Directory, Token);
        var whole = Assert.IsType<ProcessIsolation>(launched.ForClaudeCode);

        // Claude Code's own temporary directory, made as the launch's client makes it before its process starts.
        Directory.CreateDirectory(whole.Profile.Temp!);

        foreach (var anchor in new[] { Path.Combine(kit.Main, ".git"), Path.Combine(kit.Main, HarnessLayout.DirectoryName) })
        {
            var moved = await RealIsolation.InsideAsync(whole, kit.Main, Interpreter, "/d", "/c", "move", anchor, anchor + "-moved");

            Assert.True(Directory.Exists(anchor), anchor);
            Assert.False(Directory.Exists(anchor + "-moved"), anchor);
            Assert.NotEqual(0, moved.ExitCode);
        }
    }

    /// <summary>
    /// A command inside MXC's container makes no hard link from a file of the main checkout's into a place it writes: the
    /// container grants the main checkout read alone, and a hard link needs it written, so nothing read-only gains a second
    /// name a command could write by. This is the hard-link canary of Windows' container: where it fails, the container
    /// allows the link, and the profile must deny link creation from outside the writable roots.
    /// </summary>
    [Fact]
    public async Task OnWindows_ACommandInside_MakesNoHardLinkFromTheMainCheckout_IntoAPlaceItWrites_ForReal()
    {
        var version = Supported();
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var platform = new FixedIsolationPlatform(IsolationAvailability.Of(new MxcProcessContainer(version, (CliRunner.CliProgram, []))));
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);
        var objects = Path.Combine(launch.Kit.Main, ".git", "objects");
        var stored = Assert.Single(Directory.EnumerateFiles(objects, "*", SearchOption.AllDirectories).Take(1));

        var linked = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, Interpreter, "/d", "/c", "mklink", "/H", Path.Combine(launch.Worktree, "hard"), stored);

        Assert.NotEqual(0, linked.ExitCode);
        Assert.False(File.Exists(Path.Combine(launch.Worktree, "hard")));
    }

    /// <summary>
    /// A command inside the container where a side-task's Claude Code runs whole over the main tree, a repository that
    /// keeps its refs in a reftable, finds no commondir there - none is made - and makes none, the container denying the path its creation with nothing at it:
    /// git outside still commits on a branch over the main checkout, which any commondir file there would break.
    /// </summary>
    [Fact]
    public async Task OnWindows_ACommandInsideOverAReftableMain_MakesNoCommondir_AndCannotPlantIt_ForReal()
    {
        var version = Supported();
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var harness = new HarnessFactory();
        var main = Directory.CreateDirectory(Path.Combine(temp.Path, "main")).FullName;
        var made = await harness.GitClient.RunAsync(main, ["init", "--quiet", "--ref-format=reftable", "-b", "main", "."], cancellationToken: Token);

        Assert.SkipUnless(made.Succeeded, $"this git keeps no refs in a reftable: {made.FailureMessage}");

        await harness.RunGitAsync(main, ["config", "user.email", "test@example.com"], Token);
        await harness.RunGitAsync(main, ["config", "user.name", "Test"], Token);
        await harness.RunGitAsync(main, ["commit", "--quiet", "--allow-empty", "-m", "base"], Token);
        var container = new MxcProcessContainer(version, (CliRunner.CliProgram, []));
        var config = new HarnessConfig();
        var layout = new HarnessLayout(main, main);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(container)), harness.GitClient, harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        var pointer = Path.Combine(main, ".git", Core.Agents.Isolation.AgentIsolation.CommonDirectoryFile);

        var launched = await isolation.ForLaunchAsync(config, SideTaskPolicy.Ground(layout, config, HiddenGround.None), main, SideTaskLayout.Of(layout, "one").Directory, Token);
        var whole = Assert.IsType<ProcessIsolation>(launched.ForClaudeCode);

        // Claude Code's own temporary directory, made as the launch's client makes it before its process starts.
        Directory.CreateDirectory(whole.Profile.Temp!);

        Assert.NotNull(launched.Mechanism);
        Assert.False(File.Exists(pointer), pointer);

        var planted = await RealIsolation.InsideAsync(whole, main, Interpreter, "/d", "/c", "type", "nul", ">", pointer);

        Assert.NotEqual(0, planted.ExitCode);
        Assert.False(File.Exists(pointer), pointer);
        Assert.True((await harness.RunGitAsync(main, ["commit", "--quiet", "--allow-empty", "-m", "outside"], Token)).Succeeded);
    }

    /// <summary>The system's command interpreter.</summary>
    private static string Interpreter => Path.Combine(Environment.SystemDirectory, "cmd.exe");

    /// <summary>This tool's program, as a test gives it.</summary>
    private static (string Program, IReadOnlyList<string> Prefix) Self() => (@"C:\tools\dssharness.exe", []);

    /// <summary>A Windows machine as a test gives it: MXC 1.0.1's container there, the tools on <paramref name="path"/>.</summary>
    private static IsolationPlatform Windows(WindowsRunner runner, string path, bool desktop = true)
        => new(
            new SaidPlatform(PlatformId.Windows),
            runner,
            path: () => path,
            windows: new WindowsContainerHost(() => new WindowsContainerSupport("1.0.1", null)) { HasDesktop = () => desktop },
            self: Self,
            isExecutable: File.Exists);

    /// <summary>
    /// node on a PATH of its own, and git in a Git for Windows layout - <c>cmd\git.exe</c>, its sh at <c>usr\bin\sh.exe</c>
    /// - each a file under <paramref name="root"/>: the PATH that finds them, and where each is.
    /// </summary>
    private static (string Path, string Node, string Git, string Sh) Tools(string root)
    {
        var node = Made(Path.Combine(root, "nodejs", "node.exe"));
        var git = Made(Path.Combine(root, "Git", "cmd", "git.exe"));
        var sh = Made(Path.Combine(root, "Git", "usr", "bin", "sh.exe"));

        return (string.Join(Path.PathSeparator, Path.GetDirectoryName(node), Path.GetDirectoryName(git)), node, git, sh);

        static string Made(string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, string.Empty);
            return file;
        }
    }

    /// <summary>
    /// MXC's version on this machine, its container there: the test skipped where this is not Windows, or where MXC's
    /// library says the machine has no container - never failed, for no runner image is meant to hold it.
    /// </summary>
    internal static string Supported()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "MXC's process container isolates the agents' work on Windows alone.");

        var support = WindowsContainerHost.ThisMachine.Support();

        Assert.SkipWhen(support.Unavailable is not null, $"This machine has no container of MXC's: {support.Unavailable}.");

        return support.Version!;
    }

    /// <summary>Each line <paramref name="output"/> holds, none blank, joined by a bar.</summary>
    private static string Lines(string output) => string.Join('|', output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <summary>The first <paramref name="name"/> on this process's PATH; null where none is.</summary>
    internal static string? Where(string name)
        => (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(Path.IsPathFullyQualified)
            .Select(directory => Path.Combine(directory, name))
            .FirstOrDefault(File.Exists);

    /// <summary>Git Bash's sh beside <paramref name="git"/>, as Git for Windows lays it out; null where there is none.</summary>
    private static string? GitBashBeside(string? git)
        => git is null || Path.GetDirectoryName(Path.GetDirectoryName(git)) is not { } root
            ? null
            : new[] { Path.Combine(root, "usr", "bin", "sh.exe"), Path.Combine(root, "bin", "sh.exe") }.FirstOrDefault(File.Exists);

    /// <summary>
    /// A process runner standing in for Windows inside MXC's container: the interpreter's trial runs as the container
    /// keeps them - the canary unread by either name, the place written by nobody unwritten by either, the place outside
    /// unwritten, the open place written - but the one <paramref name="broken"/> names, and every other program answering
    /// as <paramref name="answer"/> says.
    /// </summary>
    private sealed class WindowsRunner(Func<ProcessRequest, (int Code, string Said)> answer, string? broken = null) : IProcessRunner
    {
        public List<ProcessRequest> Asked { get; } = [];

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Asked.Add(request);

            if (Path.GetFileName(request.FileName) != "cmd.exe")
            {
                var (code, said) = answer(request);
                return Task.FromResult(new ProcessResult(code, said, string.Empty, TimeSpan.Zero, TimedOut: false));
            }

            if (request.Arguments is [_, _, "type", var read])
            {
                var otherCase = Path.GetFileName(Path.GetDirectoryName(read)) == "HIDDEN";

                return Task.FromResult(broken == (otherCase ? "case-read" : "read") ? Ended(0, string.Empty) : Ended(1, "Access is denied."));
            }

            var target = request.Arguments[^1];
            var place = Path.GetFileName(Path.GetDirectoryName(target));

            if ((place == "open" && broken != "open")
                || (place == "sealed" && broken == "sealed")
                || (place == "SEALED" && broken == "case-sealed")
                || (place!.StartsWith("isolation-probe-", StringComparison.Ordinal) && broken == "outside"))
            {
                if (place == "SEALED")
                {
                    return Task.FromResult(Ended(0, string.Empty));
                }

                File.WriteAllText(target, string.Empty);
                return Task.FromResult(Ended(0, string.Empty));
            }

            return Task.FromResult(Ended(1, "Access is denied."));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.Nowhere);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);

        private static ProcessResult Ended(int code, string error) => new(code, string.Empty, error, TimeSpan.Zero, TimedOut: false);
    }
}
