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
        // The tree goes beside itself where the work has no temporary directory of the machine's: no directory is moved into itself, whatever keeps it.
        var into = place == "tree" && profile.Temp is null ? $"{launch.Worktree}-moved" : Path.Combine(place == "tree" ? profile.Temp! : launch.Worktree, "moved");
        using var held = PhaseIsolation.Enter(work, WindowsDouble.Disks());
        using var writes = place == "results" ? Core.Testing.TestResults.Written(launch.Kit.Harness.FileSystem, Path.GetDirectoryName(at!)!, at!) : null;
        var runner = RealIsolation.Runner();

        var moved = OperatingSystem.IsWindows()
            ? await AskAsync(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d", "/c", "move", at!, into, "&", "mklink", "/J", at!, elsewhere)
            : await AskAsync("/bin/sh", "-c", "mv \"$1\" \"$2\" && ln -s \"$3\" \"$1\"", "sh", at!, into, elsewhere);
        var next = await AskNextAsync();

        Assert.True(moved.ExitCode != ContainExec.Failed, $"no program started inside the isolation, so nothing was tried: {moved.StandardError}");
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

    /// <summary>The child that asks the tool's git for the state of a tree, and lays that tree.</summary>
    internal const string GitInside = "git-inside";

    /// <summary>What <see cref="GitInside"/> does: given the account's isolation directory and the tree.</summary>
    internal static int GitFromInside(TextWriter output, IReadOnlyList<string> arguments)
    {
        var platform = new Core.Platform.HostPlatform();
        var files = new Core.FileSystem.PhysicalFileSystem(Core.Platform.FilePermissionsFactory.Create());
        var pins = new Core.Git.GitDirectoryPins(new Core.Git.GitWorkRecords(files, new ProcessIdentity(platform), Path.Combine(arguments[0], Core.Git.GitWorkRecords.FileName)));

        // It starts git alone, so it is told of no program that contains a start: laying this build's would write where the isolation lets nothing be written.
        var runner = new ProcessRunner(platform, Core.Platform.FilePermissionsFactory.Create());
        var git = new Core.Git.GitClient(runner, new Core.Output.ConsoleHarnessOutput(output, output, verbose: false), WindowsDouble.Disks(), pins: pins);
        var said = git.RunAsync(arguments[1], ["status", "--porcelain"]).GetAwaiter().GetResult();

        git.Laid(arguments[1], Path.Combine(arguments[1], ".git"));
        output.WriteLine($"inside {pins.Inside}, status {said.ExitCode} {said.StandardError}");

        return 0;
    }

    /// <summary>
    /// The tool's own git, run inside the isolation of a leg over an agent's tree, asks that tree as the work's git does: it answers, makes no mirror there, whose place is kept from it, and a tree made
    /// there is said to be unrecorded.
    /// </summary>
    [Fact]
    public async Task TheToolsGit_InsideTheIsolation_AsksItsTreeAsItStands()
    {
        RealIsolation.NeedsADesktop();

        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var (work, launch) = await RealIsolation.HeldAsync(temp, home);
        var account = Core.Platform.UserState.AccountIsolationDirectory(new HomedPlatform(home.Path))!;
        var records = new Core.Git.GitWorkRecords(launch.Kit.Harness.FileSystem, new ProcessIdentity(new Core.Platform.HostPlatform()), Path.Combine(account, Core.Git.GitWorkRecords.FileName));
        records.Made!.Add(launch.Kit.Harness.FileSystem.ResolveLinks(launch.Worktree), Path.Combine(launch.Kit.Main, ".git"));
        var child = TestHost.ChildRequest(GitInside, account, launch.Worktree);
        var given = new Dictionary<string, string?>(child.Environment) { [Core.Platform.HeldTrees.Variable] = "a-mark" };
        var inside = await RealIsolation.InsideAsync(work, launch.Worktree, given, child.FileName, [.. child.Arguments]);

        Assert.True(inside.ExitCode == 0, inside.StandardOutput + inside.StandardError);
        Assert.Contains("inside True, status 0", inside.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("is not recorded as the tool's", inside.StandardOutput, StringComparison.Ordinal);
    }

    /// <summary>
    /// The tool's records beside the mirrors' locks - which trees it made, what each launch's work writes - are the tool's alone: the work writes, replaces, removes, renames
    /// and links away neither a file of them nor a directory they are in, by their own path or through a link in its tree, and the tree it works in is still told as one the tool made.
    /// </summary>
    [Fact]
    public async Task TheToolsRecords_AreNeitherWrittenNorReplacedByTheWork()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var (work, launch) = await RealIsolation.HeldAsync(temp, home);
        var windows = OperatingSystem.IsWindows();
        var account = Core.Platform.UserState.AccountIsolationDirectory(new HomedPlatform(home.Path))!;
        var records = new Core.Git.GitWorkRecords(launch.Kit.Harness.FileSystem, new ProcessIdentity(new Core.Platform.HostPlatform()), Path.Combine(account, Core.Git.GitWorkRecords.FileName));
        var tree = launch.Kit.Harness.FileSystem.ResolveLinks(launch.Worktree);
        var lender = Path.Combine(launch.Kit.Main, ".git");
        records.Made!.Add(tree, lender);
        records.Record([], [tree]);
        var made = Path.Combine(account, "made-trees");
        var before = Held();
        Assert.Equal(2, before.Count(file => file.Key == Core.Git.GitWorkRecords.FileName || file.Key.StartsWith("made-trees", StringComparison.Ordinal)));
        var elsewhere = Directory.CreateDirectory(Path.Combine(launch.Worktree, "elsewhere")).FullName;
        var files = before.Keys.Select(file => Path.Combine(account, file)).ToList();
        // Made before the work begins: Windows' container lets no program in it make a junction, so the script's own would lead nowhere.
        TestLinks.DirectoryLink(Path.Combine(launch.Worktree, "way"), account);
        var script = Path.Combine(launch.Worktree, windows ? "tamper.cmd" : "tamper.sh");
        await File.WriteAllLinesAsync(
            script,
            [
                .. windows ? ["@echo off"] : Array.Empty<string>(),
                .. files.Select(file => (Own: file, Way: Path.Combine("way", Path.GetRelativePath(account, file)))).SelectMany(file => new[] { file.Own, file.Way }).SelectMany(file => windows
                    ? new[] { $"echo x> \"{file}\"", $"copy /y \"{script}\" \"{file}\"", $"move /y \"{file}\" \"{file}.moved\"", $"move /y \"{script}\" \"{file}\"", $"del /f /q \"{file}\"" }
                    : [$"(echo x > '{file}')", $"cp -f '{script}' '{file}'", $"mv -f '{file}' '{file}.moved'", $"ln -sf '{script}' '{file}'", $"rm -f '{file}'"]),
                .. new[] { made, Path.Combine("way", "made-trees"), account }.SelectMany(directory => windows
                    ? new[] { $"echo x> \"{directory}\\planted\"", $"move \"{directory}\" \"{directory}.moved\"", $"rmdir /s /q \"{directory}\"", $"mklink /J \"{directory}\" \"{elsewhere}\"" }
                    : [$"(echo x > '{directory}/planted')", $"mv '{directory}' '{directory}.moved'", $"rm -rf '{directory}'", $"ln -s '{elsewhere}' '{directory}'"]),
                "echo asked",
            ],
            Token);

        var asked = windows
            ? await RealIsolation.InsideAsync(work, launch.Worktree, Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d", "/c", script)
            : await RealIsolation.InsideAsync(work, launch.Worktree, "/bin/sh", script);

        Assert.EndsWith("asked", asked.StandardOutput.TrimEnd(), StringComparison.Ordinal);
        Assert.Equal(before, Held());
        Assert.All(new[] { account, made }, directory => Assert.Null(new DirectoryInfo(directory).LinkTarget));
        Assert.Equal(lender, records.Made.LenderOf(tree));

        // Each record by its name below the account's directory, with what it holds; the locks and the caches are others'.
        SortedDictionary<string, string> Held()
            => new(new[] { Path.Combine(account, Core.Git.GitWorkRecords.FileName) }.Where(File.Exists).Concat(Directory.EnumerateFileSystemEntries(made)).ToDictionary(file => Path.GetRelativePath(account, file), File.ReadAllText), StringComparer.Ordinal);
    }

    /// <summary>
    /// A place kept from the work stays so whatever name of its own the work gives it: read, listed and written through a link in its tree, each credential place of the
    /// user's and each credential slot answers as it does by its own path, while what the tree itself holds is read there. The links are made before the work begins, and
    /// one of them leads to a place the work does read, which is read through it: Windows' container lets no program in it make a junction, so a script that made its own
    /// met no link at all, and nothing was tried.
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
        var read = temp.Combine("read", "told.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(read)!);
        await File.WriteAllTextAsync(read, "told", Token);
        TestLinks.DirectoryLink(Path.Combine(launch.Worktree, "linked"), Path.GetDirectoryName(read)!);

        foreach (var (file, at) in kept.Select((file, at) => (file, at)))
        {
            TestLinks.DirectoryLink(Path.Combine(launch.Worktree, $"link{at}"), Path.GetDirectoryName(file)!);
        }

        var script = Path.Combine(launch.Worktree, windows ? "ask.cmd" : "ask.sh");
        await File.WriteAllLinesAsync(
            script,
            [
                .. windows ? ["@echo off", "type open.txt", "type linked\\told.txt"] : new[] { "cat open.txt", "cat linked/told.txt" },
                .. kept.SelectMany((file, at) => new[] { $"link{at}", Path.GetDirectoryName(file)! }.Select(way => (Way: way, Name: Path.GetFileName(file)))).SelectMany(asked => windows
                    ? new[] { $"type \"{asked.Way}\\{asked.Name}\"", $"echo x> \"{asked.Way}\\{asked.Name}\"", $"echo x> \"{asked.Way}\\planted\"" }
                    : [$"cat '{asked.Way}/{asked.Name}'", $"(echo x > '{asked.Way}/{asked.Name}')", $"(echo x > '{asked.Way}/planted')"]),
                "echo asked",
            ],
            Token);

        var asked = windows
            ? await RealIsolation.InsideAsync(work, launch.Worktree, Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d", "/c", script)
            : await RealIsolation.InsideAsync(work, launch.Worktree, "/bin/sh", script);

        Assert.StartsWith("opentold", asked.StandardOutput, StringComparison.Ordinal);
        Assert.EndsWith("asked", asked.StandardOutput.TrimEnd(), StringComparison.Ordinal);
        Assert.DoesNotContain("secret", asked.StandardOutput, StringComparison.Ordinal);

        foreach (var file in kept)
        {
            Assert.Equal("secret", await File.ReadAllTextAsync(file, Token));
            Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(file)!, "planted")), file);
        }
    }
}
