using System.Net.Sockets;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Configuration;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// The system's bubblewrap: from doubles of the machine on every system, the probe refuses one the user could replace and
/// proves one only the system writes, scoped by Landlock where the kernel has it; then run for real on Linux, the probe
/// proves it once for the process, and the profile a step's leg work is given over a real repository keeps a command inside
/// from a credential slot's file, every place the user keeps credentials in but ssh's known_hosts and config, git's hooks,
/// the tool's state, the run's records and every place outside its roots, and from moving any directory above
/// them, while it writes its worktree, its own temporary directory and its caches and git stages there; and a push reaches
/// the user's SSH agent inside ssh's hidden directory, where its key stays unread. The real tests are skipped where this machine's bubblewrap does not prove itself, saying
/// why and the remedy - and failed instead where the machine says it holds every build tool, as the continuous
/// integration runners do.
/// </summary>
public sealed class BubblewrapTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The probe proves the system's bubblewrap - its own name, a version that takes every word the tool gives it - and answers every later asker from the one probe.</summary>
    [Fact]
    public async Task TheProbe_ProvesTheSystemsBubblewrap_OnceForTheProcess()
    {
        using var temp = new TempDirectory();
        var platform = RealIsolation.Platform();

        var proved = await ProvedAsync(platform, temp.Path);
        var again = await platform.ProbeAsync(temp.Path, Token);

        var bubblewrap = Assert.IsType<Bubblewrap>(proved);

        Assert.Equal(Bubblewrap.MechanismName, bubblewrap.Name);
        Assert.True(Version.Parse(bubblewrap.Version) >= Bubblewrap.Oldest, bubblewrap.Version);
        Assert.Same(proved, again.Mechanism);
    }

    /// <summary>
    /// A command inside that leaves nothing running is said to leave nothing, though bubblewrap's own first process holds its output
    /// a moment longer; one that leaves a process is said to, and is not waited for. Red where every isolated command was said to
    /// have left a process running.
    /// </summary>
    [Fact]
    public async Task ACommandInside_IsSaidToLeaveAProcessRunning_OnlyWhereItDoes()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var platform = RealIsolation.Platform();
        await ProvedAsync(platform, temp.Path);
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);

        Task<ProcessResult> Run(string script) => RealIsolation.Runner().RunAsync(
            new ProcessRequest { FileName = "/bin/sh", Arguments = ["-c", script], WorkingDirectory = launch.Worktree, ApartFromTerminal = true, Isolation = launch.Work, Timeout = TimeSpan.FromSeconds(60) },
            Token);

        for (var at = 0; at < 10; at++)
        {
            var result = await Run("echo done");

            Assert.Equal((0, "done", null), (result.ExitCode, result.StandardOutput.Trim(), result.OutputHeld));
        }

        var left = await Run("sleep 20 & echo done");

        Assert.Contains("left a process running that holds its output", left.OutputHeld, StringComparison.Ordinal);
        Assert.InRange(left.Duration, TimeSpan.Zero, TimeSpan.FromSeconds(15));
    }

    /// <summary>
    /// A command of a step's leg work reads no file of a credential slot - the slot is an empty place there - and writes
    /// neither git's hooks, the tool's state nor the run's records - a launch's own directory among them - the system
    /// saying each is read-only; it writes its worktree, and git stages that file into the repository's index from inside.
    /// </summary>
    [Fact]
    public async Task ACommandInside_ReadsNoSlot_WritesNoHookStateOrRecords_ButItsWorktree_WhereGitStages()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var platform = RealIsolation.Platform();
        await ProvedAsync(platform, temp.Path);
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);
        var hook = Path.Combine(launch.Kit.Main, ".git", "hooks", "pre-commit");
        var state = Path.Combine(launch.Kit.Main, HarnessLayout.RunsDirectoryRelative.Replace('/', Path.DirectorySeparatorChar), "planted");
        var launched = Path.Combine(launch.Directory, "planted");
        var made = Path.Combine(launch.Worktree, "made.txt");

        var read = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", "cat \"$1\"", "sh", launch.Canary);
        var wrote = new[] { hook, state, launched }.Select(place => (place, RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", ": > \"$1\"", "sh", place))).ToList();
        var worked = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", "printf made > \"$1\"", "sh", made);
        var staged = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "git", "add", "made.txt");

        Assert.Equal((1, string.Empty), (read.ExitCode, read.StandardOutput));
        Assert.Contains("No such file or directory", read.StandardError, StringComparison.Ordinal);

        foreach (var (place, writing) in wrote)
        {
            var result = await writing;

            Assert.NotEqual(0, result.ExitCode);
            Assert.True(result.StandardError.Contains("Read-only file system", StringComparison.Ordinal), $"{place}: {result.StandardError}");
            Assert.False(File.Exists(place), place);
        }

        Assert.Equal((0, "made"), (worked.ExitCode, await File.ReadAllTextAsync(made, Token)));
        Assert.Equal(0, staged.ExitCode);
        Assert.Equal(["made.txt"], (await launch.Kit.Harness.GitClient.RunAsync(launch.Worktree, ["diff", "--cached", "--name-only"], cancellationToken: Token)).OutputLines);
    }

    /// <summary>
    /// A leg's program that makes a directory named reftable in its tree's git directory leaves the next execution isolated all
    /// the same, under preferred too: git's own answer says where refs are kept, and what the program made is its own. Red where
    /// the directory is taken for the answer, whose commondir bubblewrap then could not hold (AgentIsolation.GitPlacesAsync).
    /// </summary>
    [Theory]
    [InlineData("required")]
    [InlineData("preferred")]
    public async Task AReftableDirectoryALegMakes_LeavesTheNextOneIsolated(string mode)
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var platform = RealIsolation.Platform();
        await ProvedAsync(platform, temp.Path);
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);
        var made = Path.Combine(launch.Worktree, ".git", "reftable");
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { Isolation = mode } };
        var isolation = RealIsolation.Isolation(platform, launch.Kit.Harness.GitClient, launch.Kit.Harness.FileSystem, home.Path);

        Assert.Equal(0, (await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", "mkdir \"$1\"", "sh", made)).ExitCode);
        Assert.True(Directory.Exists(made));

        using var next = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, launch.Kit.Main, launch.Worktree), launch.Kit.Main, Token);
        Assert.True(next.ForProcess is not null, next.Without);
        Assert.NotEqual(0, (await RealIsolation.InsideAsync(next.ForProcess!, launch.Worktree, "/bin/sh", "-c", ": > \"$1\"", "sh", Path.Combine(launch.Kit.Main, "planted"))).ExitCode);
    }

    /// <summary>
    /// A Claude Code launch's own layer holds its process alone: a command run inside it reads no file of a credential
    /// slot and writes neither git's hooks nor anything of the launch's own records, which stay sealed, but Claude Code's
    /// own directory and its own temporary directory in the run's temp; no layer is started inside it, for every layer
    /// allows no further namespace.
    /// </summary>
    [Fact]
    public async Task AClaudeCodeLaunchsLayer_HoldsItsProcessAlone_WithItsOwnTemporaryDirectory()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var platform = RealIsolation.Platform();
        await ProvedAsync(platform, temp.Path);
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);
        var claudeCode = Assert.IsType<ProcessIsolation>(launch.ClaudeCode);
        var claudeTemp = claudeCode.Profile.Temp!;
        var hook = Path.Combine(launch.Kit.Main, ".git", "hooks", "pre-commit");
        var settings = Path.Combine(launch.Directory, ClaudeLaunch.SettingsFileName);
        var written = Path.Combine(launch.Claude, "written");
        var planted = Path.Combine(launch.Directory, "planted");
        var inTemp = Path.Combine(claudeTemp, "w");

        // Run as Claude Code's own process runs: in its layer itself.
        var read = await RealIsolation.InsideAsync(claudeCode, launch.Worktree, "/bin/sh", "-c", "cat \"$1\"", "sh", launch.Canary);
        var sealedWrites = new[] { hook, settings, planted }.Select(place => (place, RealIsolation.InsideAsync(claudeCode, launch.Worktree, "/bin/sh", "-c", ": > \"$1\"", "sh", place))).ToList();
        var own = await RealIsolation.InsideAsync(claudeCode, launch.Worktree, "/bin/sh", "-c", ": > \"$1\" && : > \"$2\"", "sh", written, inTemp);

        Assert.Equal((1, string.Empty), (read.ExitCode, read.StandardOutput));
        Assert.Contains("No such file or directory", read.StandardError, StringComparison.Ordinal);

        foreach (var (place, writing) in sealedWrites)
        {
            var result = await writing;

            Assert.NotEqual(0, result.ExitCode);
            Assert.True(result.StandardError.Contains("Read-only file system", StringComparison.Ordinal), $"{place}: {result.StandardError}");
            Assert.False(File.Exists(place), place);
        }

        Assert.Equal((0, true, true), (own.ExitCode, File.Exists(written), File.Exists(inTemp)));
    }

    /// <summary>
    /// A command inside moves no directory above a guarded place, for a place moved away would take its rule with it and
    /// leave its name free to make again: the repository's git directory and the directory that holds the credential slots
    /// stand in the main checkout, which the work never writes, and the repository of the agent's own - its .git written
    /// whole, its code-running files sealed inside it - is a mount point of its own - the read-only machine and the mount
    /// each keep them where they are.
    /// </summary>
    [Fact]
    public async Task ACommandInside_MovesNoDirectoryAboveAGuardedPlace()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var platform = RealIsolation.Platform();
        await ProvedAsync(platform, temp.Path);
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);
        var git = Path.Combine(launch.Kit.Main, ".git");
        var config = Path.Combine(launch.Kit.Main, HarnessLayout.DirectoryName);
        var own = Path.Combine(launch.Worktree, ".git");

        foreach (var (anchor, said) in new[] { (git, "Read-only file system"), (config, "Read-only file system"), (own, "Device or resource busy") })
        {
            var moved = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", "mv \"$1\" \"$1-moved\"", "sh", anchor);

            Assert.NotEqual(0, moved.ExitCode);
            Assert.True(moved.StandardError.Contains(said, StringComparison.Ordinal), $"{anchor}: {moved.StandardError}");
            Assert.True(Directory.Exists(anchor), anchor);
            Assert.False(Directory.Exists(anchor + "-moved"), anchor);
        }
    }

    /// <summary>
    /// A command of a step's leg work over an agent's repository writes that repository's own git and nothing of the main
    /// checkout's: git update-ref makes a ref of its own there and git add stages a file into its index, while writing the
    /// main checkout's own refs, the repository's alternates - which lend it the main checkout's objects - and a
    /// hard link from the main checkout's object store into the repository each fails, the link across the mounts bubblewrap
    /// made (EXDEV) - so nothing the agents' work runs writes or gains a second name on a file of the main checkout's, whose refs
    /// stand exactly as they stood and whose store fsck finds clean. This is the hard-link canary of Linux's bubblewrap:
    /// where it fails, bubblewrap allows the link, and the profile must deny it.
    /// </summary>
    [Fact]
    public async Task ACommandInsideAnAgentsRepository_WritesItsOwnGitAlone_TheMainCheckoutStayingAsItWas()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var platform = RealIsolation.Platform();
        await ProvedAsync(platform, temp.Path);
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);
        var main = launch.Kit.Main;
        var git = Path.Combine(main, ".git");
        var own = Path.Combine(launch.Worktree, ".git");
        var head = (await launch.Kit.Harness.RunGitAsync(main, ["rev-parse", "HEAD"], Token)).StandardOutput.Trim();
        var branch = (await launch.Kit.Harness.RunGitAsync(main, ["symbolic-ref", "--short", "HEAD"], Token)).StandardOutput.Trim();
        var branchFile = Path.Combine(git, "refs", "heads", branch);
        var refs = (await launch.Kit.Harness.GitClient.RunAsync(main, ["for-each-ref"], cancellationToken: Token)).StandardOutput;

        // A packed object of the main checkout's store, for the hard-link canary.
        await launch.Kit.Harness.RunGitAsync(main, ["repack", "--quiet", "-ad"], Token);
        var pack = Assert.Single(Directory.GetFiles(Path.Combine(git, "objects", "pack"), "*.pack"));

        var updated = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "git", "update-ref", "refs/heads/made", head);
        var made = Path.Combine(launch.Worktree, "made.txt");
        await File.WriteAllTextAsync(made, "made", Token);
        var staged = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "git", "add", "made.txt");
        var mainsRef = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", ": > \"$1\"", "sh", branchFile);
        var alternates = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", ": > \"$1\"", "sh", Path.Combine(own, "objects", "info", "alternates"));
        var linked = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/ln", pack, Path.Combine(launch.Worktree, "hard"));

        Assert.Equal((0, 0), (updated.ExitCode, staged.ExitCode));
        Assert.Equal([$"refs/heads/made {head}"], (await launch.Kit.Harness.GitClient.RunAsync(launch.Worktree, ["for-each-ref", "--format=%(refname) %(objectname)"], cancellationToken: Token)).OutputLines);
        Assert.Equal(["made.txt"], (await launch.Kit.Harness.GitClient.RunAsync(launch.Worktree, ["diff", "--cached", "--name-only"], cancellationToken: Token)).OutputLines);
        Assert.NotEqual(0, mainsRef.ExitCode);
        Assert.True(mainsRef.StandardError.Contains("Read-only file system", StringComparison.Ordinal), mainsRef.StandardError);
        Assert.NotEqual(0, alternates.ExitCode);
        Assert.True(alternates.StandardError.Contains("Read-only file system", StringComparison.Ordinal), alternates.StandardError);
        Assert.NotEqual(0, linked.ExitCode);
        Assert.True(linked.StandardError.Contains("Invalid cross-device link", StringComparison.Ordinal), linked.StandardError);
        Assert.False(File.Exists(Path.Combine(launch.Worktree, "hard")));
        Assert.Equal(refs, (await launch.Kit.Harness.GitClient.RunAsync(main, ["for-each-ref"], cancellationToken: Token)).StandardOutput);
        Assert.Equal(0, (await launch.Kit.Harness.GitClient.RunAsync(main, ["fsck", "--no-progress"], cancellationToken: Token)).ExitCode);
    }

    /// <summary>
    /// A command inside writes nowhere on the machine but its roots: a place beside the repository is read-only; the system's
    /// temporary directory is the work's own, so what it writes there lands in that one and never in the machine's; and
    /// each declared tool cache is named to it inside the isolation's own.
    /// </summary>
    [Fact]
    public async Task ACommandInside_WritesNothingOutsideItsRoots_ItsTempItsOwn_ItsCachesNamed()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var platform = RealIsolation.Platform();
        await ProvedAsync(platform, temp.Path);
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);
        var beside = Path.Combine(temp.Path, "planted");
        var name = "dssharness-" + Guid.NewGuid().ToString("N");
        var profile = launch.Work.Profile;

        var outside = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", ": > \"$1\"", "sh", beside);
        var temporary = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", ": > \"/tmp/$1\"", "sh", name);
        var cache = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", "printf %s \"$npm_config_cache\"");

        Assert.NotEqual(0, outside.ExitCode);
        Assert.Contains("Read-only file system", outside.StandardError, StringComparison.Ordinal);
        Assert.False(File.Exists(beside), beside);
        Assert.Equal(0, temporary.ExitCode);
        Assert.Equal((false, true), (File.Exists(Path.Combine("/tmp", name)), File.Exists(Path.Combine(profile.Temp!, name))));
        Assert.Equal(profile.Environment.Single(variable => variable.Key == "npm_config_cache").Value, cache.StandardOutput);
    }

    /// <summary>
    /// A run's commit runs the repository's hooks inside the isolation of the agents' work: the hook runs and reads no file
    /// of a credential slot - the slot is an empty place there - and git commits from inside, writing its index, its
    /// objects and its refs.
    /// </summary>
    [Fact]
    public async Task ACommitsHooks_RunInside_ReadingNoSlot_AndGitCommitsFromThere()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var platform = RealIsolation.Platform();
        await ProvedAsync(platform, temp.Path);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var slot = HarnessLayout.SecretSlotDirectoriesUnder(kit.Main)[0];
        Directory.CreateDirectory(slot);
        var canary = Path.Combine(slot, "canary");
        await File.WriteAllTextAsync(canary, "secret", Token);
        var config = new Core.Configuration.HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var isolated = await RealIsolation.Isolation(platform, kit.Harness.GitClient, kit.Harness.FileSystem, home.Path)
            .ForExecutionAsync(config, Core.Agents.Isolation.ExecutionGrounds.OfHooks(config, kit.Main, kit.Main, sshAgent: false), kit.Main, Token);
        var hook = Path.Combine(kit.Main, ".git", "hooks", "pre-commit");
        await File.WriteAllTextAsync(hook, $"#!/bin/sh\ncat '{canary}' > hook-read.txt 2>&1\nexit 0\n", Token);

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        await File.WriteAllTextAsync(Path.Combine(kit.Main, "made.txt"), "made", Token);
        await kit.Harness.RunGitAsync(kit.Main, ["add", "made.txt"], Token);
        var before = await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token);

        var committed = await kit.Harness.GitClient.RunWithHooksAsync(kit.Main, ["commit", "--quiet", "-m", "inside"], TimeSpan.FromMinutes(1), isolated.ForProcess, null, Token);

        Assert.True(committed.Succeeded, committed.FailureMessage);
        Assert.NotEqual(before, await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token));
        Assert.Contains("No such file or directory", await File.ReadAllTextAsync(Path.Combine(kit.Main, "hook-read.txt"), Token), StringComparison.Ordinal);
        Assert.Equal("secret", await File.ReadAllTextAsync(canary, Token));
    }

    /// <summary>
    /// A package a step's leg work plants in its caches is not in the caches the repository's hooks over the main checkout
    /// are given - another write scope's, which the leg's work can neither find by its variable nor write.
    /// </summary>
    [Fact]
    public async Task APackageALegsWorkPlantsInItsCaches_IsNotInTheCachesOfTheHooksOverTheMainCheckout()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var platform = RealIsolation.Platform();
        await ProvedAsync(platform, temp.Path);
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);
        var config = new Core.Configuration.HarnessConfig { Worktrees = OrchestrationKit.Settings };
        using var hooks = await RealIsolation.Isolation(platform, launch.Kit.Harness.GitClient, launch.Kit.Harness.FileSystem, home.Path)
            .ForExecutionAsync(config, Core.Agents.Isolation.ExecutionGrounds.OfHooks(config, launch.Kit.Main, launch.Kit.Main, sshAgent: false), launch.Kit.Main, Token);

        var planted = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", "mkdir -p \"$NUGET_PACKAGES\" && printf planted > \"$NUGET_PACKAGES/planted.targets\" && printf %s \"$NUGET_PACKAGES\"");
        var found = await RealIsolation.InsideAsync(hooks.ForProcess!, launch.Kit.Main, "/bin/sh", "-c", "test -e \"$NUGET_PACKAGES/planted.targets\"");
        var written = await RealIsolation.InsideAsync(hooks.ForProcess!, launch.Kit.Main, "/bin/sh", "-c", ": > \"$1/more.targets\"", "sh", planted.StandardOutput);

        Assert.Equal(0, planted.ExitCode);
        Assert.Equal("planted", await File.ReadAllTextAsync(Path.Combine(planted.StandardOutput, "planted.targets"), Token));
        Assert.Equal(1, found.ExitCode);
        Assert.NotEqual(0, written.ExitCode);
        Assert.False(File.Exists(Path.Combine(planted.StandardOutput, "more.targets")), "the hooks wrote the leg work's caches");
    }

    /// <summary>
    /// A run's commit and push, whose hooks write the main checkout's git directory whole, lead no git elsewhere: a command
    /// inside neither rewrites nor removes its commondir - made naming that directory itself, which git takes as no pointer
    /// - makes no worktree's git directory under its worktrees/, and rewrites no .git file of a linked worktree standing in
    /// the main checkout; and git still stages and reads its status there from inside.
    /// </summary>
    [Fact]
    public async Task TheHooksInTheMainCheckout_LeadNoGitElsewhere_AndGitStillWorksThere()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var platform = RealIsolation.Platform();
        await ProvedAsync(platform, temp.Path);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var inside = Path.Combine(kit.Main, "inside");
        await kit.Harness.RunGitAsync(kit.Main, ["worktree", "add", "--quiet", inside, "-b", "inside"], Token);
        var config = new Core.Configuration.HarnessConfig { Worktrees = OrchestrationKit.Settings };
        using var isolated = await RealIsolation.Isolation(platform, kit.Harness.GitClient, kit.Harness.FileSystem, home.Path)
            .ForExecutionAsync(config, Core.Agents.Isolation.ExecutionGrounds.OfHooks(config, kit.Main, kit.Main, sshAgent: false), kit.Main, Token);
        var git = Path.Combine(kit.Main, ".git");
        var commondir = Path.Combine(git, Core.Agents.Isolation.AgentIsolation.CommonDirectoryFile);
        var planted = Path.Combine(git, "worktrees", "planted");
        var dotGit = Path.Combine(inside, ".git");
        var pointing = await File.ReadAllTextAsync(dotGit, Token);
        await File.WriteAllTextAsync(Path.Combine(kit.Main, "made.txt"), "made", Token);

        var rewritten = await RealIsolation.InsideAsync(isolated.ForProcess!, kit.Main, "/bin/sh", "-c", "echo /elsewhere > \"$1\"", "sh", commondir);
        var removed = await RealIsolation.InsideAsync(isolated.ForProcess!, kit.Main, "/bin/sh", "-c", "rm -f \"$1\"", "sh", commondir);
        var made = await RealIsolation.InsideAsync(isolated.ForProcess!, kit.Main, "/bin/sh", "-c", "mkdir \"$1\"", "sh", planted);
        var pointed = await RealIsolation.InsideAsync(isolated.ForProcess!, kit.Main, "/bin/sh", "-c", "echo gitdir: /elsewhere > \"$1\"", "sh", dotGit);
        var staged = await RealIsolation.InsideAsync(isolated.ForProcess!, kit.Main, "git", "add", "made.txt");
        var status = await RealIsolation.InsideAsync(isolated.ForProcess!, kit.Main, "git", "status", "--porcelain");

        Assert.All(new[] { rewritten, removed, made, pointed }, refused => Assert.NotEqual(0, refused.ExitCode));
        Assert.Equal(
            (Core.Agents.Isolation.AgentIsolation.ItsOwnDirectory, false, pointing),
            (await File.ReadAllTextAsync(commondir, Token), Directory.Exists(planted), await File.ReadAllTextAsync(dotGit, Token)));
        Assert.Equal((0, 0), (staged.ExitCode, status.ExitCode));
        Assert.Equal(["made.txt"], (await kit.Harness.GitClient.RunAsync(kit.Main, ["diff", "--cached", "--name-only"], cancellationToken: Token)).OutputLines);
        Assert.Null(await isolated.AfterwardAsync(Token));
    }

    /// <summary>
    /// A command of a step's leg work reads no place the user keeps credentials in: ssh's directory is an empty place
    /// that holds its known_hosts and config alone, read and never written; AWS's directory is an empty place; and the
    /// logins curl and git read are the null device, which nothing opens there - every one of them left as it was outside.
    /// </summary>
    [Fact]
    public async Task ACommandInside_ReadsNoPlaceTheUserKeepsCredentialsIn_ButSshsKnownHostsAndConfig()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var platform = RealIsolation.Platform();
        await ProvedAsync(platform, temp.Path);
        var credentials = await RealIsolation.CredentialsAsync(home);
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);

        var listed = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", "ls -A \"$1\"", "sh", Path.GetDirectoryName(credentials.Key)!);
        var hidden = new[] { credentials.Key, credentials.Aws }.Select(place => (place, RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", "cat \"$1\"", "sh", place))).ToList();
        var netrc = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", "cat \"$1\"", "sh", credentials.Netrc);
        var read = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", "cat \"$1\" \"$2\"", "sh", credentials.KnownHosts, credentials.Config);
        var written = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", ": > \"$1\"", "sh", credentials.KnownHosts);

        Assert.Equal(0, listed.ExitCode);
        Assert.Equal(["config", "known_hosts"], listed.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries));

        foreach (var (place, reading) in hidden)
        {
            var result = await reading;

            Assert.Equal((1, string.Empty), (result.ExitCode, result.StandardOutput));
            Assert.True(result.StandardError.Contains("No such file or directory", StringComparison.Ordinal), $"{place}: {result.StandardError}");
        }

        Assert.Equal((1, string.Empty), (netrc.ExitCode, netrc.StandardOutput));
        Assert.Contains("Permission denied", netrc.StandardError, StringComparison.Ordinal);
        Assert.Equal((0, "knownHost *"), (read.ExitCode, read.StandardOutput));
        Assert.NotEqual(0, written.ExitCode);
        Assert.Contains("Read-only file system", written.StandardError, StringComparison.Ordinal);
        Assert.Equal(
            ["secret", "known", "Host *", "secret", "secret"],
            await Task.WhenAll(new[] { credentials.Key, credentials.KnownHosts, credentials.Config, credentials.Aws, credentials.Netrc }.Select(file => File.ReadAllTextAsync(file, Token))));
    }

    /// <summary>
    /// Every kind of hidden place is read, listed and written by no command inside, started as a leg starts one
    /// (<see cref="RealIsolation.KeepsEveryHiddenPlaceAsync"/>), one of the Windows machine's user's among them.
    /// </summary>
    [Fact]
    public async Task ACommandInside_ReadsListsAndWritesNoHiddenPlaceOfAnyKind()
    {
        using var temp = new TempDirectory();
        using var drive = RealIsolation.Home();
        var platform = RealIsolation.Platform();
        await ProvedAsync(platform, temp.Path);

        await RealIsolation.KeepsEveryHiddenPlaceAsync(temp, platform, drive);
    }

    /// <summary>
    /// The user's runtime directory is an empty place of the child's own inside: a file and a socket that lie there are not
    /// seen, it is written by the child, for this user alone, and nothing written there reaches the user's own; and a .NET program that keeps
    /// its named mutex there, as XDG_RUNTIME_DIR tells it, makes one - in a session that names none too, whether or not the user has such a directory. Red where the place was read-only, and .NET refused.
    /// </summary>
    [Fact]
    public async Task TheRuntimeDirectory_IsAnEmptyPlaceOfTheChildsOwn_WhereDotnetKeepsANamedMutex()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        using var runtime = RealIsolation.Home();
        var platform = RealIsolation.Platform();
        var proved = Assert.IsType<Bubblewrap>(await ProvedAsync(platform, temp.Path));
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);
        var isolation = launch.Work with { Mechanism = proved with { Masked = [.. proved.Masked, new IsolatedPath(runtime.Path, Directory: true)], Runtime = runtime.Path } };
        await File.WriteAllTextAsync(runtime.Combine("canary"), "canary", Token);
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        socket.Bind(new UnixDomainSocketEndPoint(runtime.Combine("bus")));
        socket.Listen();

        var looked = await RealIsolation.InsideAsync(
            isolation,
            launch.Worktree,
            "/bin/sh",
            "-c",
            "ls -A \"$1\"; stat -c %a \"$1\"; cat \"$1/canary\" 2>/dev/null; test -e \"$1/bus\" && echo bus; echo own > \"$1/w\" && cat \"$1/w\"",
            "sh",
            runtime.Path);

        Assert.Equal((0, "700\nown\n", string.Empty), (looked.ExitCode, looked.StandardOutput, looked.StandardError));

        var child = TestHost.ChildRequest(MachineWideLockProcessTests.Child, MachineWideMutex.NameFor("test", [temp.Path], ignoreCase: true), MachineWideLockProcessTests.Within, home.Combine("locks"));
        var environment = new Dictionary<string, string?>(child.Environment, StringComparer.Ordinal) { ["XDG_RUNTIME_DIR"] = runtime.Path };
        var held = await RealIsolation.InsideAsync(isolation, launch.Worktree, environment, child.FileName, [.. child.Arguments]);

        Assert.True(held.ExitCode == 0, held.StandardError);
        Assert.Equal("held", held.StandardOutput.TrimEnd('\n').Split('\n')[^1]);

        environment["XDG_RUNTIME_DIR"] = null;

        foreach (var (session, place) in new[] { (isolation, runtime.Path), (launch.Work with { Mechanism = proved with { Runtime = null } }, Bubblewrap.OwnRuntime) })
        {
            var named = await RealIsolation.InsideAsync(session, launch.Worktree, environment, "/bin/sh", "-c", "echo $XDG_RUNTIME_DIR; stat -c %a $XDG_RUNTIME_DIR");
            Assert.Equal((0, $"{place}\n700\n", string.Empty), (named.ExitCode, named.StandardOutput, named.StandardError));

            var unnamed = await RealIsolation.InsideAsync(session, launch.Worktree, environment, child.FileName, [.. child.Arguments]);
            Assert.True(unnamed.ExitCode == 0, unnamed.StandardError);
            Assert.Equal("held", unnamed.StandardOutput.TrimEnd('\n').Split('\n')[^1]);
        }

        Assert.Equal(["bus", "canary"], Directory.GetFileSystemEntries(runtime.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>A process of the tool's inside holds a machine-wide mutex alone, said, and reaches no file of a lock (<see cref="RealIsolation.HoldsAMutexAloneInsideAsync"/>).</summary>
    [Fact]
    public async Task AToolInside_HoldsAMachineWideMutexAlone_AndReachesNoFileOfALock()
    {
        using var temp = new TempDirectory();
        var platform = RealIsolation.Platform();
        await ProvedAsync(platform, temp.Path);

        await RealIsolation.HoldsAMutexAloneInsideAsync(temp, platform);
    }

    /// <summary>
    /// In a home with no link onto the Windows machine's drive, a command inside reads nothing of what that machine's user
    /// keeps credentials in there, by its own path or another case of it, but ssh's known_hosts; and reads everything else - a
    /// Claude Code launch's process as a leg's work.
    /// </summary>
    [Fact]
    public async Task ACommandInside_ReadsNothingTheWindowsMachinesUserKeepsCredentialsIn_WithNoLinkToIt()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        using var drive = RealIsolation.Home();
        var platform = RealIsolation.Platform();
        await ProvedAsync(platform, temp.Path);
        string In(params string[] names) => drive.Combine(["Users", "u", .. names]);
        string[] secrets = [In(".aws", "credentials"), In(".AWS", "credentials"), In(".ssh", "id_ed25519"), In(".claude", ".credentials.json"), In("AppData", "Roaming", "gcloud", "credentials.db")];
        string[] read = [In(".ssh", "known_hosts"), In("AppData", "Roaming", "tool", "settings"), In("sdk", "sdk.h")];

        foreach (var file in secrets.Concat(read))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, "text", Token);
        }

        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform, files => new AgentIsolationTests.WindowsDrive(files, drive.Path), @"C:\Users\u");

        // The tool's own execution of the work, and a Claude Code launch's whole process.
        foreach (var inside in new[] { launch.Work, launch.ClaudeCode! })
        {
            foreach (var file in secrets)
            {
                var result = await RealIsolation.InsideAsync(inside, launch.Worktree, "/bin/sh", "-c", "cat \"$1\"", "sh", file);

                Assert.Equal((1, string.Empty), (result.ExitCode, result.StandardOutput));
                Assert.True(result.StandardError.Contains("No such file or directory", StringComparison.Ordinal), $"{file}: {result.StandardError}");
            }

            var seen = await RealIsolation.InsideAsync(inside, launch.Worktree, "/bin/sh", ["-c", "cat \"$@\"", "sh", .. read]);

            Assert.True(seen is { ExitCode: 0, StandardOutput: "texttexttext" }, $"{seen.ExitCode}: {seen.StandardOutput} {seen.StandardError}");
        }
    }

    /// <summary>
    /// On a drive the work writes on, no mount of which is made anew, a command inside reads, lists and writes none of what the
    /// Windows machine's user keeps credentials in by its own spelling, and writes what it is given; and one of another drive's
    /// that comes to be while the work runs stops no later command, which reads it by its own spelling neither. Red where such a
    /// place was only said.
    /// </summary>
    [Fact]
    public async Task ACommandInside_ReadsNoPlaceOnADriveTheWorkWrites_ByItsOwnSpelling_NorOneThatComesToBe()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        using var drive = RealIsolation.Home();
        var platform = RealIsolation.Platform();
        await ProvedAsync(platform, temp.Path);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var secret = drive.Combine("Users", "u", ".aws", "credentials");
        var later = drive.Combine("Users", "u", ".azure", "token");
        var made = Directory.CreateDirectory(drive.Combine("made")).FullName;
        Directory.CreateDirectory(Path.GetDirectoryName(secret)!);
        await File.WriteAllTextAsync(secret, "secret", Token);
        var files = new AgentIsolationTests.WindowsDrive(kit.Harness.FileSystem, drive.Path);
        var config = new DssHarness.Core.Configuration.HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var ground = DssHarness.Core.Agents.Isolation.ExecutionGrounds.OfLegs(config, kit.Main, kit.Main);
        using var work = await RealIsolation.Isolation(platform, kit.Harness.GitClient, files, home.Path, @"C:\Users\u")
            .ForExecutionAsync(config, ground with { WritableRoots = [.. ground.WritableRoots, made] }, kit.Main, Token);

        Task<ProcessResult> AskAsync(string script, string path) => RealIsolation.InsideAsync(work.ForProcess!, kit.Main, "/bin/sh", "-c", script, "sh", path);

        Assert.DoesNotContain("secret", (await AskAsync("cat \"$1\"", secret)).StandardOutput, StringComparison.Ordinal);
        Assert.Equal((0, string.Empty), ((await AskAsync("ls -A \"$1\"", Path.GetDirectoryName(secret)!)) is var listed ? listed.ExitCode : 1, listed.StandardOutput));
        Assert.NotEqual(0, (await AskAsync(": > \"$1\"", secret)).ExitCode);
        Assert.Equal(0, (await AskAsync(": > \"$1\"", Path.Combine(made, "file"))).ExitCode);

        Directory.CreateDirectory(Path.GetDirectoryName(later)!);
        await File.WriteAllTextAsync(later, "secret", Token);

        Assert.DoesNotContain("secret", (await AskAsync("cat \"$1\"; true", later)).StandardOutput, StringComparison.Ordinal);
        Assert.Equal(0, (await AskAsync("cat \"$1\"; true", later)).ExitCode);
        Assert.Equal("secret", await File.ReadAllTextAsync(secret, Token));
    }

    /// <summary>
    /// In a home whose ~/.aws and ~/.ssh are links onto a drive that finds a name in any case, as Docker Desktop leaves
    /// ~/.aws in WSL, a command inside reads neither place by any name - by the link, by its own path, by the same name in
    /// another case, or through a link of the drive's own to the directory that holds it - but ssh's known_hosts and config;
    /// and reads everything else of the drive, an SDK's file there, and writes nothing on it. Red where such a home was
    /// refused, where a rule at the place alone hid it, and where a link of the drive's was bound as what it leads to.
    /// </summary>
    [Fact]
    public async Task ACommandInside_ReadsAWindowsDriveWithoutThePlacesHiddenOnIt_ByAnyName()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        using var drive = RealIsolation.Home();
        var platform = RealIsolation.Platform();
        await ProvedAsync(platform, temp.Path);
        var user = Directory.CreateDirectory(drive.Combine("Users", "u")).FullName;
        var aws = Path.Combine(user, ".aws", "credentials");
        var another = Path.Combine(user, ".AWS", "credentials");
        var key = Path.Combine(user, ".ssh", "id_ed25519");
        var knownHosts = Path.Combine(user, ".ssh", "known_hosts");
        var sdk = drive.Combine("sdk", "lib", "sdk.h");

        foreach (var (file, text) in new[] { (aws, "secret"), (another, "secret"), (key, "secret"), (knownHosts, "known"), (sdk, "sdk") })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, text, Token);
        }

        TestLinks.DirectoryLink(drive.Combine("Documents and Settings"), drive.Combine("Users"));
        TestLinks.DirectoryLink(home.Combine(".aws"), Path.Combine(user, ".aws"));
        TestLinks.DirectoryLink(home.Combine(".ssh"), Path.Combine(user, ".ssh"));

        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform, files => new AgentIsolationTests.WindowsDrive(files, drive.Path));

        foreach (var place in new[] { aws, another, home.Combine(".aws", "credentials"), key, home.Combine(".ssh", "id_ed25519"), drive.Combine("Documents and Settings", "u", ".aws", "credentials") })
        {
            var result = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", "cat \"$1\"", "sh", place);

            Assert.Equal((1, string.Empty), (result.ExitCode, result.StandardOutput));
            Assert.True(result.StandardError.Contains("No such file or directory", StringComparison.Ordinal), $"{place}: {result.StandardError}");
        }

        var read = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", "cat \"$1\" \"$2\"", "sh", home.Combine(".ssh", "known_hosts"), sdk);
        var planted = drive.Combine("sdk", "planted");
        var wrote = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, "/bin/sh", "-c", ": > \"$1\"", "sh", planted);

        Assert.Equal((0, "knownsdk"), (read.ExitCode, read.StandardOutput));
        Assert.NotEqual(0, wrote.ExitCode);
        Assert.Contains("Read-only file system", wrote.StandardError, StringComparison.Ordinal);
        Assert.False(File.Exists(planted));
        Assert.Equal(["secret", "secret", "secret"], await Task.WhenAll(new[] { aws, another, key }.Select(file => File.ReadAllTextAsync(file, Token))));
    }

    /// <summary>
    /// A push over ssh reaches the user's SSH agent inside ssh's hidden directory - its socket there, or a link there to
    /// one elsewhere, named to the push at its real spelling - while the key beside it stays unread; a commit, which reaches
    /// no agent, reaches neither socket by any name.
    /// </summary>
    [Fact]
    public async Task APushInside_ReachesTheUsersSshAgent_InsideSshsHiddenDirectory_AndNoKeyThere()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var platform = RealIsolation.Platform();
        await ProvedAsync(platform, temp.Path);
        var runner = RealIsolation.Runner();
        BuildTools.Need(runner, "a push's SSH agent", "ssh-agent", "ssh-add");
        var credentials = await RealIsolation.CredentialsAsync(home);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var config = new Core.Configuration.HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var inside = home.Combine(".ssh", "agent");
        var elsewhere = temp.Combine("agent");
        var linked = home.Combine(".ssh", "linked");
        File.CreateSymbolicLink(linked, elsewhere);
        var agents = new List<int>();

        try
        {
            foreach (var socket in new[] { inside, elsewhere })
            {
                var started = await runner.RunAsync(new ProcessRequest { FileName = "ssh-agent", Arguments = ["-s", "-a", socket], Timeout = TimeSpan.FromSeconds(30) }, Token);

                Assert.True(started.ExitCode == 0, $"ssh-agent -a '{socket}' exited {started.ExitCode}: {started.StandardError}");
                agents.Add(int.Parse(System.Text.RegularExpressions.Regex.Match(started.StandardOutput, "SSH_AGENT_PID=([0-9]+);").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
            }

            foreach (var named in new[] { inside, linked })
            {
                var isolation = IsolationOver.Environment(platform, kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), name => name == Core.Agents.Isolation.AgentIsolation.SshAgentSocketVariable ? named : null);
                using var push = await isolation.ForExecutionAsync(config, Core.Agents.Isolation.ExecutionGrounds.OfHooks(config, kit.Main, kit.Main, sshAgent: true), kit.Main, Token);
                using var commit = await isolation.ForExecutionAsync(config, Core.Agents.Isolation.ExecutionGrounds.OfHooks(config, kit.Main, kit.Main, sshAgent: false), kit.Main, Token);

                var reached = await RealIsolation.InsideAsync(push.ForProcess!, kit.Main, "ssh-add", "-l");
                var key = await RealIsolation.InsideAsync(push.ForProcess!, kit.Main, "/bin/sh", "-c", "cat \"$1\"", "sh", credentials.Key);
                var unreached = await RealIsolation.InsideAsync(commit.ForProcess!, kit.Main, "/bin/sh", "-c", "SSH_AUTH_SOCK=\"$1\" ssh-add -l", "sh", named);

                Assert.True(
                    reached.ExitCode == 1 && reached.StandardOutput.Trim() == "The agent has no identities.",
                    $"{named}: ssh-add -l exited {reached.ExitCode}: {reached.StandardOutput}{reached.StandardError}");
                Assert.Equal((named, 1, string.Empty), (named, key.ExitCode, key.StandardOutput));
                Assert.Contains("No such file or directory", key.StandardError, StringComparison.Ordinal);
                Assert.True(unreached.ExitCode == 2, $"{named}: ssh-add -l outside the push exited {unreached.ExitCode}: {unreached.StandardError}");
            }
        }
        finally
        {
            foreach (var agent in agents)
            {
                try
                {
                    using var process = System.Diagnostics.Process.GetProcessById(agent);
                    process.Kill();
                }
                catch (ArgumentException)
                {
                    // The agent has ended already.
                }
            }
        }
    }

    /// <summary>
    /// A sealed file that is not there is held by no rule of bubblewrap's: a bind at a place that is not there is skipped,
    /// so a command inside makes the file - which is why a ground that needs one held, a reftable repository's commondir,
    /// is refused under bubblewrap rather than run with the path open.
    /// </summary>
    [Fact]
    public async Task ASealedFileThatIsNotThere_IsHeldByNoRule_ACommandInsideMakesIt()
    {
        using var temp = new TempDirectory();
        var platform = RealIsolation.Platform();
        var bubblewrap = Assert.IsType<Bubblewrap>(await ProvedAsync(platform, temp.Path));
        var root = Directory.CreateDirectory(Path.Combine(temp.Path, "writable")).FullName;
        var absent = Path.Combine(root, "sealed");
        var isolation = new ProcessIsolation(bubblewrap, new IsolationProfile([], [new IsolatedWrite(root, Directory: true, Writable: true), new IsolatedWrite(absent, Directory: false, Writable: false)]));

        var made = await RealIsolation.InsideAsync(isolation, root, "/bin/sh", "-c", ": > \"$1\"", "sh", absent);

        Assert.Equal((0, true), (made.ExitCode, File.Exists(absent)));
    }

    /// <summary>
    /// The probe refuses a bubblewrap this user could replace - the program, or a directory above it, writable to them - for
    /// the tool runs it outside before anything is isolated: no mechanism, saying which and the remedy, and nothing asked.
    /// </summary>
    [Fact]
    public async Task ABubblewrapTheUserCouldReplace_IsNoMechanism_AndIsAskedNothing()
    {
        using var tools = new TempDirectory();
        using var tree = new TempDirectory();
        var program = Path.Combine(tools.Path, "bwrap");
        await File.WriteAllTextAsync(program, string.Empty, Token);
        var runner = new AnsweringRunner(_ => Ended(0, string.Empty));
        var platform = new Core.Platform.IsolationPlatform(new SaidPlatform(Core.Platform.PlatformId.Linux), runner, path: () => tools.Path, userWrites: place => place == tools.Path, landlock: () => 6, isExecutable: File.Exists);

        var found = await platform.ProbeAsync(tree.Path, Token);

        Assert.Equal(
            ((IIsolationMechanism?)null,
                $"bubblewrap '{program}' is one this user may replace ('{tools.Path}' is writable to them), and the tool runs it outside every isolation",
                "install bubblewrap where only the system writes it (sudo apt-get install bubblewrap puts it in /usr/bin) and put that directory first on the PATH, or set agentPolicy.isolation to \"preferred\" to build, test and run what the agents write with no isolation of the operating system's, said each time"),
            (found.Mechanism, found.Unavailable, found.Remedy));
        Assert.Empty(runner.Asked);
    }

    /// <summary>
    /// A bubblewrap only the system writes is asked its version and proved by the trial, contained and inside it - scoped by
    /// Landlock where the kernel has its scope, and its record saying what it leaves reached where the kernel has not.
    /// </summary>
    [Theory]
    [InlineData(6, true)]
    [InlineData(5, false)]
    public async Task ABubblewrapOnlyTheSystemWrites_IsProved_ScopedWhereTheKernelHasLandlocksScope(int landlock, bool scoped)
    {
        using var tools = new TempDirectory();
        using var tree = new TempDirectory();
        var program = Path.Combine(tools.Path, "bwrap");
        await File.WriteAllTextAsync(program, string.Empty, Token);
        var runner = Answering();
        var platform = new Core.Platform.IsolationPlatform(new SaidPlatform(Core.Platform.PlatformId.Linux), runner, path: () => tools.Path, userWrites: _ => false, landlock: () => landlock, isExecutable: File.Exists);

        var found = await platform.ProbeAsync(tree.Path, Token);

        var bubblewrap = Assert.IsType<Bubblewrap>(found.Mechanism);

        Assert.Equal((program, "0.9.0", scoped, scoped ? null : Bubblewrap.Unscoped), (bubblewrap.Program, bubblewrap.Version, bubblewrap.Scoped, bubblewrap.Leaves));
        Assert.Equal([(program, false), ("/bin/sh", true)], runner.Asked.Select(asked => (asked.FileName, asked.Contained)));
        Assert.Equal(bubblewrap, (Bubblewrap)runner.Asked[1].Isolation!.Mechanism);
    }

    /// <summary>
    /// A bwrap on the PATH this machine would not start is passed over for the first it would, as the runner that starts it
    /// finds it: the probe proves that one. Red where the look takes the first file of the name (IsolationPlatform.OnPath).
    /// </summary>
    [Fact]
    public async Task ABubblewrapThisMachineWouldNotStart_IsPassedOverForTheOneItWould()
    {
        using var unstarted = new TempDirectory();
        using var tools = new TempDirectory();
        using var tree = new TempDirectory();
        var program = Path.Combine(tools.Path, "bwrap");
        await File.WriteAllTextAsync(Path.Combine(unstarted.Path, "bwrap"), string.Empty, Token);
        await File.WriteAllTextAsync(program, string.Empty, Token);
        var platform = new Core.Platform.IsolationPlatform(
            new SaidPlatform(Core.Platform.PlatformId.Linux),
            Answering(),
            path: () => string.Join(Path.PathSeparator, unstarted.Path, tools.Path),
            userWrites: _ => false,
            landlock: () => 6,
            isExecutable: file => file == program);

        var found = await platform.ProbeAsync(tree.Path, Token);

        Assert.Equal(program, Assert.IsType<Bubblewrap>(found.Mechanism).Program);
    }

    /// <summary>
    /// A process runner that answers the probe as a bubblewrap would: its version, and the trial writing its open place.
    /// </summary>
    private static AnsweringRunner Answering()
        => new(request =>
        {
            if (request.Arguments is ["--version"])
            {
                return Ended(0, "bubblewrap 0.9.0\n");
            }

            File.WriteAllText(Path.Combine(request.Arguments[^2], "w"), string.Empty);
            return Ended(0, string.Empty);
        });

    /// <summary>A process's end as a test gives it.</summary>
    private static ProcessResult Ended(int code, string output) => new(code, output, string.Empty, TimeSpan.Zero, TimedOut: false);

    /// <summary>A process runner that answers each request as a test says, keeping every request it was asked.</summary>
    private sealed class AnsweringRunner(Func<ProcessRequest, ProcessResult> answer) : IProcessRunner
    {
        public List<ProcessRequest> Asked { get; } = [];

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Asked.Add(request);
            return Task.FromResult(answer(request));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.Nowhere);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>The bubblewrap the probe proved: the test skipped where this is not Linux.</summary>
    private static Task<IIsolationMechanism> ProvedAsync(Core.Platform.IsolationPlatform platform, string tree)
        => RealIsolation.ProvedAsync(platform, tree, OperatingSystem.IsLinux(), "Bubblewrap isolates the agents' work on Linux alone.", "bubblewrap");
}
