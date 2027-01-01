using System.Runtime.Versioning;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The operating system's isolation of the agents' work: the mechanism's command line, the profile's anchors and order,
/// the profile each ground's launch is given over a real repository - its places exact - the places made before a launch
/// and those never made, what keeps a launch from any isolation, and the mode's refusal and notice.
/// </summary>
public sealed class AgentIsolationTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A git directory whose common directory file names a place the system takes no file by - a name longer than it holds -
    /// leads nowhere it can be told, as one naming text no path holds or links that lead round does: the one rule of the
    /// asker's path (<see cref="KnownCauses.TheAskersPath"/>) tells it, never a spelling of its own that leaves such a name
    /// out and raises it as the machine's failure to look. Red where the reading spells the rule by hand.
    /// </summary>
    [Fact]
    public void ACommonDirectoryFileNamingANameTheSystemTakesNoFileBy_LeadsNowhere_ByTheOneRule()
    {
        using var temp = new TempDirectory();
        var git = temp.Combine("repo.git");
        Directory.CreateDirectory(git);
        File.WriteAllText(Path.Combine(git, AgentIsolation.CommonDirectoryFile), "far\n");
        var far = Path.Combine(git, "far");
        var files = new ResolvedRaising(new HarnessFactory().FileSystem, far, new PathTooLongException("the name is longer than this system holds."));

        Assert.False(AgentIsolation.LeadsToItself(files, git));
    }

    /// <summary>The real file system, save that resolving where <paramref name="path"/> leads raises <paramref name="raised"/>.</summary>
    private sealed class ResolvedRaising(IFileSystem inner, string path, Exception raised) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string asked)
            => string.Equals(Path.TrimEndingDirectorySeparator(asked), path, StringComparison.Ordinal) ? throw raised : base.ResolveLinks(asked);
    }

    /// <summary>
    /// A launch's gits run with a bare repository used only where it is named (<see cref="AgentIsolation.GitVariables"/>),
    /// a default, over the real git: a git given it and started in a bare repository - as a <c>-C</c> or a <c>cd</c> starts it
    /// - is refused and runs nothing that repository configures, an alias here; git given no such setting runs it, the
    /// scene's own proof.
    /// </summary>
    [Fact]
    public async Task AGitOfALaunch_StartedInABareRepositoryTheWorkMade_RunsNothingItConfigures_OverTheRealGit()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var bare = temp.Combine("made.git");
        var marker = temp.Combine("marker");
        await harness.RunGitAsync(temp.Path, ["init", "--quiet", "--bare", bare], token);
        File.AppendAllText(Path.Combine(bare, "config"), $"[alias]\n\tmark = !touch '{marker.Replace('\\', '/')}'\n");
        var launch = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (var (name, value) in AgentIsolation.GitVariables)
        {
            launch[name] = value;
        }

        var refused = await harness.ProcessRunner.RunAsync(new ProcessRequest { FileName = "git", Arguments = ["mark"], WorkingDirectory = bare, Environment = launch }, token);

        Assert.NotEqual(0, refused.ExitCode);
        Assert.False(File.Exists(marker), "a git of the launch ran what the bare repository configures");

        var ran = await harness.ProcessRunner.RunAsync(new ProcessRequest { FileName = "git", Arguments = ["mark"], WorkingDirectory = bare }, token);

        Assert.Equal(0, ran.ExitCode);
        Assert.True(File.Exists(marker), "git given no setting ran nothing: the scene proves nothing");
    }

    /// <summary>
    /// The launch's setting is counted after the person's own (<see cref="AgentIsolation.GitVariablesOver"/>): their pairs
    /// inherited as they are and one more after them, read last, so it stands over one of theirs - over the real git, a
    /// person's <c>safe.bareRepository=all</c> and <c>core.autocrlf</c> kept, the bare repository the work made still run
    /// nothing; and a count git refuses is named, which leaves the launch with no isolation: no number, more than a whole
    /// number holds, a minus, a pair it counts not set.
    /// </summary>
    [Fact]
    public async Task TheLaunchsGitSetting_IsCountedAfterThePersonsOwn_AndACountGitRefusesIsNamed_OverTheRealGit()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var person = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_COUNT"] = "2",
            ["GIT_CONFIG_KEY_0"] = "safe.bareRepository",
            ["GIT_CONFIG_VALUE_0"] = "all",
            ["GIT_CONFIG_KEY_1"] = "core.autocrlf",
            ["GIT_CONFIG_VALUE_1"] = "input",
        };

        var (variables, refused) = AgentIsolation.GitVariablesOver(name => person.GetValueOrDefault(name));

        Assert.Null(refused);
        Assert.Equal([new("GIT_CONFIG_COUNT", "3"), new("GIT_CONFIG_KEY_2", "safe.bareRepository"), new("GIT_CONFIG_VALUE_2", "explicit")], variables);

        var bare = temp.Combine("made.git");
        var marker = temp.Combine("marker");
        await harness.RunGitAsync(temp.Path, ["init", "--quiet", "--bare", bare], token);
        File.AppendAllText(Path.Combine(bare, "config"), $"[alias]\n\tmark = !touch '{marker.Replace('\\', '/')}'\n");
        var launch = new Dictionary<string, string?>(person, StringComparer.Ordinal);

        foreach (var (name, value) in variables)
        {
            launch[name] = value;
        }

        var autocrlf = await harness.ProcessRunner.RunAsync(new ProcessRequest { FileName = "git", Arguments = ["config", "--get", "core.autocrlf"], WorkingDirectory = temp.Path, Environment = launch }, token);
        var ran = await harness.ProcessRunner.RunAsync(new ProcessRequest { FileName = "git", Arguments = ["mark"], WorkingDirectory = bare, Environment = launch }, token);

        Assert.Equal("input", autocrlf.StandardOutput.Trim());
        Assert.NotEqual(0, ran.ExitCode);
        Assert.False(File.Exists(marker), "a git of the launch ran what the bare repository configures");

        Assert.Equal(
            new string?[]
            {
                "GIT_CONFIG_COUNT is 'two', which git reads as no count of the pairs it is set on its command line, and refuses to run",
                "GIT_CONFIG_COUNT is '2147483648', which git reads as no count of the pairs it is set on its command line, and refuses to run",
                "GIT_CONFIG_COUNT is '-1', which git reads as no count of the pairs it is set on its command line, and refuses to run",
                "GIT_CONFIG_COUNT is '3', and GIT_CONFIG_KEY_2, which it counts, is not set: git refuses to run",
                null,
            },
            new[] { "two", "2147483648", "-1", "3", " +2" }.Select(count => AgentIsolation.GitVariablesOver(name => name == "GIT_CONFIG_COUNT" ? count : person.GetValueOrDefault(name)).Refused).ToArray());
        Assert.Equal(
            [new("GIT_CONFIG_COUNT", "1"), new("GIT_CONFIG_KEY_0", "safe.bareRepository"), new("GIT_CONFIG_VALUE_0", "explicit")],
            AgentIsolation.GitVariablesOver(name => name == "GIT_CONFIG_COUNT" ? string.Empty : null).Variables);
    }

    /// <summary>
    /// A launch whose environment holds a count of git's own settings that git refuses is given no isolation - no git of it
    /// would run - saying the count and the remedy, and making no temporary directory.
    /// </summary>
    [Fact]
    public async Task ACountOfGitsSettingsGitRefuses_LeavesTheLaunchWithNoIsolation()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), name => name == "GIT_CONFIG_COUNT" ? "two" : null);

        using var isolated = await isolation.ForLaunchAsync(config, SideTaskPolicy.Ground(layout, config, HiddenGround.None), kit.Main, SideTaskLayout.Of(layout, "one").Directory, Token);

        Assert.Equal(
            (true, "GIT_CONFIG_COUNT is 'two', which git reads as no count of the pairs it is set on its command line, and refuses to run", "set GIT_CONFIG_COUNT and the pairs it counts as git reads them, or unset it, before the tool starts"),
            (isolated.Mechanism is null, isolated.Record.None, isolated.Remedy));
        Assert.False(Directory.Exists(Path.Combine(IsolationRoot(home.Path), IsolationCaches.TempDirectory)), "a launch keeps no temporary directory under the isolation's own");
    }

    /// <summary>
    /// Bubblewrap binds the machine read-only with a device directory and a /proc of its own, puts the child's temporary
    /// directory in the system's one's place and binds back each place read under it, then lays each write rule, the
    /// temporary directory and each anchor among them, parent first, every one skipped where its place has gone; then
    /// hides each hidden place - a directory under an empty tmpfs with what it reopens and each socket the child reaches
    /// there bound into it before it is made read-only, a file under /dev/null - and the machine's own escapes, binds every
    /// other socket it reaches, takes WSL's interoperation variable away, sets the profile's variables, and hands the
    /// program its own words after '--'. It asks no end with its parent.
    /// </summary>
    [Fact]
    public void Bubblewrap_BindsTheMachineReadOnly_ItsTempPrivate_LaysEachRuleAndAnchorInOrder_AndHidesLast()
    {
        var mechanism = new Bubblewrap("/usr/bin/bwrap", "0.9.0", [new IsolatedPath("/run/WSL", Directory: true), new IsolatedPath("/run/docker.sock", Directory: false), new IsolatedPath("/run/user/1000", Directory: true)]) { Runtime = "/run/user/1000" };
        var profile = new IsolationProfile(
            [new IsolatedPath("/home/me/.claude", Directory: true), new IsolatedPath("/r/w/c/slot", Directory: false)],
            [new IsolatedWrite("/r/w", Directory: true, Writable: true), new IsolatedWrite("/r/w/a/b/sealed", Directory: true, Writable: false)])
        {
            Temp = "/t/x",
            Reads = ["/tmp/repo", "/r", "/tmp/repo/wt"],
            Reopened = ["/home/me/.claude/shell-snapshots"],
            Environment = [new("TMPDIR", "/t/x"), new("npm_config_cache", "/c/npm")],
            Sockets = ["/tmp/ssh-x/agent.1", "/run/user/1000/keyring/ssh"],
        };

        var (program, arguments, _) = mechanism.Command(profile, "/usr/bin/git", ["add", "a.txt"]);

        Assert.Equal("/usr/bin/bwrap", program);
        Assert.Equal(
            [
                "--unshare-user", "--disable-userns", "--unshare-pid",
                "--ro-bind", "/", "/",
                "--dev", "/dev",
                "--proc", "/proc",
                "--bind", "/t/x", "/tmp",
                "--ro-bind-try", "/tmp/repo", "/tmp/repo",
                "--ro-bind-try", "/tmp/repo/wt", "/tmp/repo/wt",
                "--bind-try", "/r/w", "/r/w",
                "--bind-try", "/t/x", "/t/x",
                "--bind-try", "/r/w/c", "/r/w/c",
                "--bind-try", "/r/w/a", "/r/w/a",
                "--bind-try", "/r/w/a/b", "/r/w/a/b",
                "--ro-bind-try", "/r/w/a/b/sealed", "/r/w/a/b/sealed",
                "--tmpfs", "/home/me/.claude", "--ro-bind-try", "/home/me/.claude/shell-snapshots", "/home/me/.claude/shell-snapshots", "--remount-ro", "/home/me/.claude",
                "--ro-bind", "/dev/null", "/r/w/c/slot",
                "--tmpfs", "/run/WSL", "--remount-ro", "/run/WSL",
                "--ro-bind", "/dev/null", "/run/docker.sock",
                "--perms", "0700", "--tmpfs", "/run/user/1000", "--bind-try", "/run/user/1000/keyring/ssh", "/run/user/1000/keyring/ssh",
                "--bind-try", "/tmp/ssh-x/agent.1", "/tmp/ssh-x/agent.1",
                "--unsetenv", "WSL_INTEROP",
                "--setenv", "TMPDIR", "/t/x",
                "--setenv", "npm_config_cache", "/c/npm",
                "--", "/usr/bin/git", "add", "a.txt",
            ],
            arguments);
        Assert.Equal(("bubblewrap", "0.9.0", false, false, Bubblewrap.Unscoped), (mechanism.Name, mechanism.Version, mechanism.HoldsEveryCase, mechanism.Scoped, mechanism.Leaves));
        Assert.Equal((false, (string?)null, false), (mechanism.HoldsAnAbsentFile, mechanism.AnchorCost, mechanism.OwnTemp));
        Assert.Null((mechanism with { Scoped = true }).Leaves);

        // A user with no runtime directory: one of the child's own in its device directory.
        var without = mechanism with { Runtime = null, Masked = [] };
        Assert.Equal(["--proc", "/proc", "--perms", "0700", "--dir", "/dev/shm/dssharness-runtime", "--bind", "/t/x", "/tmp"], without.Command(profile, "/usr/bin/git", []).Arguments.Skip(8).Take(9));
        Assert.Equal(("/run/user/1000", "/dev/shm/dssharness-runtime"), (mechanism.SessionPlace, without.SessionPlace));
    }

    /// <summary>
    /// A profile's anchors are the directories above any place a rule stands at - a place written by nobody above a
    /// writable root inside it among them - each only where the directory holding it is written, and the writable roots
    /// themselves, the child's temporary directory among them, whatever holds them, parent first; the machine is written nowhere a rule does not write, the nearest rule above a place deciding
    /// it and the child's temporary directory among the rules.
    /// </summary>
    [Fact]
    public void TheAnchors_AreTheDirectoriesAboveAGuardedPlaceWhoseHolderIsWritten_TheMachineReadOnly()
    {
        var profile = new IsolationProfile(
            [new IsolatedPath("/home/me/.claude", Directory: true), new IsolatedPath("/r/w/c/slot", Directory: false)],
            [new IsolatedWrite("/r/w", Directory: true, Writable: true), new IsolatedWrite("/r/w/a/b/sealed", Directory: true, Writable: false), new IsolatedWrite("/r/w/a/b/sealed/root", Directory: true, Writable: true)])
        {
            Temp = "/t/x",
        };

        Assert.Equal(["/r/w", "/t/x", "/r/w/c", "/r/w/a", "/r/w/a/b", "/r/w/a/b/sealed", "/r/w/a/b/sealed/root"], profile.Anchors);
        Assert.Equal(
            (false, true, true, false, true, true, false),
            (profile.Writable("/r"), profile.Writable("/r/w"), profile.Writable("/r/w/a/b"), profile.Writable("/r/w/a/b/sealed/x"), profile.Writable("/r/w/a/b/sealed/root/x"), profile.Writable("/t/x/y"), profile.Writable("/t/xy")));
        Assert.Empty(IsolationProfile.Nothing.Anchors);
        Assert.False(IsolationProfile.Nothing.Writable("/"));
    }

    /// <summary>
    /// The write rules are laid with every place above another before it, whatever list it came from, so a place sealed
    /// inside a writable root stays sealed and a writable root inside a sealed place is written again; a place both sealed
    /// and writable stays sealed.
    /// </summary>
    [Fact]
    public void TheRules_LayEachPlaceAboveAnotherFirst_ASealedPlaceStayingSealed()
    {
        IReadOnlyList<IsolatedPath> sealedPlaces =
        [
            new IsolatedPath("/r/.worktrees/a1/.harness-config", Directory: true),
            new IsolatedPath("/r/.git/config", Directory: false),
            new IsolatedPath("/r/.orchestrators/o1/work/a1", Directory: true),
        ];

        Assert.Equal(
            [
                new IsolatedWrite("/r/.git/config", Directory: false, Writable: false),
                new IsolatedWrite("/r/.worktrees/a1", Directory: true, Writable: true),
                new IsolatedWrite("/r/.worktrees/a1/.harness-config", Directory: true, Writable: false),
                new IsolatedWrite("/r/.orchestrators/o1/work/a1", Directory: true, Writable: false),
            ],
            IsolationProfiles.Ordered(sealedPlaces, ["/r/.worktrees/a1", "/r/.orchestrators/o1/work/a1"], StringComparer.Ordinal));
    }

    /// <summary>
    /// A step working in its worktree is given, by its launch's profile: the machine read-only; written its worktree, its
    /// work directory, what git writes of a tree it writes - a worktree a repository of its own writes its .git whole - and
    /// the isolation's tool caches; hidden every credential slot there is and the Claude Code directory and its
    /// .claude.json; written by nobody, inside what it writes, the worktree's configuration directory, the tool's state in
    /// the worktree, and the git directory's own code-running files, pointers and submodules: its hooks, its configuration,
    /// its replacements, its alternates and its commondir, made naming the directory itself, and its worktrees/. A place not
    /// there inside what it writes is made first; the launch's own directory, which nothing inside writes, is not. No agent
    /// runs a command, so the launch keeps no temporary directory of its own. A Claude Code launch's whole process is given
    /// its one profile, as under every mechanism: the same profile, the slots still hidden, but Claude Code's own directory
    /// and file written, and a temporary directory of its own in the run's temp, named for the launch - named to it by
    /// TMPDIR and CLAUDE_CODE_TMPDIR, and made by its client - every rule parent first. Its
    /// records say the mechanism, its pins hold the git directories of the worktree and of the main checkout alike, with
    /// what the work writes - the worktree's own git directory among it, which its pin says - and nothing is said of a
    /// linked worktree.
    /// </summary>
    [Fact]
    public async Task AStepInItsWorktree_IsGivenTheMachineReadOnly_ItsRootsAndGitWritten_ItsGuardedPlacesSealed()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("a1");
        var claude = Directory.CreateDirectory(Path.Combine(home.Path, ".claude")).FullName;
        await File.WriteAllTextAsync(claude + ".json", "{}", Token);
        var work = kit.Layout.WorkDirectory("a1");
        Directory.CreateDirectory(work);
        var launch = Path.Combine(kit.Layout.Directory, "steps", "think");
        var platform = new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism()));
        var recordFile = Path.Combine(AccountRoot(home.Path), GitWorkRecords.FileName);
        var identity = new ProcessIdentity(new HostPlatform());
        var pins = new GitDirectoryPins(new GitWorkRecords(kit.Harness.FileSystem, identity, recordFile));
        var isolation = IsolationOver.Environment(platform, kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null, pins);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var ground = AgentStepGround.Of(
            config,
            definition: null,
            new WorkflowStep { Name = "think", Type = "reason" },
            new AgentWorkspace(worktree, work, kit.Main, [], worktree, kit.Layout.Directory) { Downloads = RunDownloads.OfRun(kit.Main, kit.Layout.Name, DateTimeOffset.UnixEpoch) },
            webSearchGiven: false,
            new HiddenGround([claude], [], []));

        // The lock an earlier git left of a place whose git directory is gone, and one of a place whose directory stands - in
        // the account's isolation directory an earlier launch made.
        var locks = GitWorkRecords.LocksIn(Directory.CreateDirectory(AccountRoot(home.Path)).FullName);
        var gone = Path.Combine(temp.Path, "gone", GitMirrors.PlaceName);
        var standing = Path.Combine(temp.Path, GitMirrors.PlaceName);

        foreach (var place in new[] { gone, standing })
        {
            using var left = await MirrorLock.TakeAsync(HeldDirectory.SystemNative, locks, place, shared: false, _ => { }, null, Token);
            left.Restamp(writes: true);
        }

        var isolated = await isolation.ForLaunchAsync(config, ground, kit.Main, launch, Token);

        // The launch's start swept the one, and kept the other.
        Assert.Equal((false, true), (File.Exists(MirrorLock.PathOf(locks, gone)), File.Exists(MirrorLock.PathOf(locks, standing))));

        var git = Path.Combine(kit.Main, ".git");
        var own = Path.Combine(worktree, ".git");
        var root = IsolationRoot(home.Path);

        // The caches of what the launch writes - its write scope - alone.
        var caches = Path.Combine(root, IsolationCaches.Directory, IsolationCaches.ScopeName([worktree, work, own], []));
        var settings = Path.Combine(worktree, HarnessLayout.DirectoryName);
        IReadOnlyList<IsolatedWrite> writes =
        [
            new(worktree, Directory: true, Writable: true),
            new(work, Directory: true, Writable: true),
            new(own, Directory: true, Writable: true),
            new(caches, Directory: true, Writable: true),
            new(settings, Directory: true, Writable: false),
            .. ground.StateDirectories
                .Where(state => IsolationProfile.Covers(worktree, state) && !IsolationProfile.Covers(settings, state) && Directory.Exists(state))
                .Select(state => new IsolatedWrite(state, Directory: true, Writable: false)),
            new(Path.Combine(own, "hooks"), Directory: true, Writable: false),
            new(Path.Combine(own, "config"), Directory: false, Writable: false),
            new(Path.Combine(own, "config.worktree"), Directory: false, Writable: false),
            new(Path.Combine(own, "info"), Directory: true, Writable: false),
            new(Path.Combine(own, "refs", "replace"), Directory: true, Writable: false),
            new(Path.Combine(own, "objects", "info"), Directory: true, Writable: false),
            new(Path.Combine(own, "modules"), Directory: true, Writable: false),
            new(Path.Combine(own, AgentIsolation.CommonDirectoryFile), Directory: false, Writable: false),
            new(Path.Combine(own, "worktrees"), Directory: true, Writable: false),
        ];
        IReadOnlyList<IsolatedPath> slots = [.. HarnessLayout.SecretSlotDirectoriesUnder(kit.Main).Where(Directory.Exists).Select(slot => new IsolatedPath(slot, Directory: true))];

        // Where mirrors are made, each tree's mirror's place in its git directory, made first: hidden, so nothing inside can
        // write what git over a mirror opens; and the directory every place's lock is kept in, the isolation's own, so nothing
        // inside can hold a lock - of these trees' places or another launch's.
        IReadOnlyList<IsolatedPath> mirrors =
        [
            new IsolatedPath(Path.Combine(own, GitMirrors.PlaceName), Directory: true), new IsolatedPath(Path.Combine(git, GitMirrors.PlaceName), Directory: true),
            new IsolatedPath(GitWorkRecords.LocksIn(AccountRoot(home.Path)), Directory: true),
        ];
        IReadOnlyList<IsolatedPath> hidden = [.. slots, new IsolatedPath(claude, Directory: true), new IsolatedPath(claude + ".json", Directory: false), .. mirrors];

        Assert.Equal((AgentIsolationMode.Required, false, null), (isolated.Mode, isolated.Mechanism is null, isolated.Notice));
        Assert.Equal([kit.Main], platform.Probed);

        // Claude Code's whole process, in its one profile: the slots still hidden, and Claude Code's own directory and file
        // written beside what the launch writes, with a temporary directory of its own in the run's temp, named for the
        // launch - its TMPDIR and its CLAUDE_CODE_TMPDIR both, put away with the run, and made by its client, not here - and
        // nothing of the launch's directory, where nothing of Claude Code's is kept.
        var claudeCode = isolated.ForClaudeCode!.Profile;
        var claudeTemp = claudeCode.Temp!;
        IReadOnlyList<IsolatedWrite> claudeCodeWrites =
        [
            .. writes,
            new(claudeTemp, Directory: true, Writable: true),
            new(claude, Directory: true, Writable: true),
            new(claude + ".json", Directory: false, Writable: true),
        ];

        Assert.Equal(kit.Layout.TempDirectory, Path.GetDirectoryName(claudeTemp));
        Assert.Matches($"^[0-9a-f]{{12}}-{AgentIsolation.ClaudeCodeTempDirectory}$", Path.GetFileName(claudeTemp));
        Assert.Equal([.. slots, .. mirrors], claudeCode.Hidden);
        Assert.Equal(claudeCodeWrites.OrderBy(write => write.Path, StringComparer.Ordinal), claudeCode.Writes.OrderBy(write => write.Path, StringComparer.Ordinal));
        Assert.Equal(claudeCode.Writes.OrderBy(write => IsolationProfile.Depth(write.Path)), claudeCode.Writes);

        // The run's inputs, the copies of the files its own file inputs named, and what its agents downloaded are read as the
        // agent's roots are, and written by nothing inside.
        var downloaded = RunDownloads.OfRun(kit.Main, kit.Layout.Name, DateTimeOffset.UnixEpoch).Directory;
        Assert.Equal([worktree, kit.Main, work, kit.Layout.InputsDirectory, downloaded], claudeCode.Reads);
        Assert.False(claudeCode.Writable(downloaded));
        Assert.Equal([new(IsolationCaches.TempVariable, claudeTemp), new(AgentIsolation.ClaudeCodeTempVariable, claudeTemp), .. IsolationCaches.Environment(caches), .. DotnetFirstRun.Settings, .. AgentIsolation.GitVariables, new(HeldTrees.Variable, HeldTrees.Said(new[] { worktree, kit.Main }.Select(pins.MarkOf)))], claudeCode.Environment);
        Assert.Empty(claudeCode.Reopened);
        Assert.True(Directory.Exists(Path.Combine(own, "modules")) && Directory.Exists(Path.Combine(own, "refs", "replace")) && Directory.Exists(Path.Combine(own, "worktrees")) && Directory.Exists(caches));
        Assert.False(Directory.Exists(claudeTemp), "the isolation made Claude Code's temporary directory, which is its client's to make");
        Assert.False(Directory.Exists(Path.Combine(root, IsolationCaches.TempDirectory)), "a launch keeps no temporary directory under the isolation's own");
        Assert.Equal(AgentIsolation.ItsOwnDirectory, await File.ReadAllTextAsync(Path.Combine(own, AgentIsolation.CommonDirectoryFile), Token));
        Assert.False(File.Exists(Path.Combine(git, "config.worktree")) || Directory.Exists(Path.Combine(git, "modules")), "a place in the main checkout's git directory, which nothing inside writes, is made");
        Assert.False(Directory.Exists(launch), launch);
        Assert.Empty(isolated.LinkedWorktrees);

        // Each pin carries the launch's hidden places - the Claude Code directory among them, which only Claude Code's own
        // layer writes - of which the mirror of its tree holds nothing, and the places its work writes - its caches among
        // them - which no alternate a sealed git directory's mirror keeps may name; the worktree's own git directory, which
        // its work writes, mirrored as one the work writes, its configuration the tool's, and the main checkout's sealed, its
        // configuration the person's; and of both, the file that names the stores they borrow from kept from the work. A pin is compared by what it holds, its hidden places and the places written as
        // sequences.
        IReadOnlyList<string> written = [worktree, work, own, caches];
        Assert.Equal(
            (
                new GitDirectoryPin(worktree, own, own) { Hidden = hidden, Written = written, GitMirrored = true, AlternatesSealed = true },
                new GitDirectoryPin(kit.Main, git, git) { Hidden = hidden, Written = written, AlternatesSealed = true }),
            (pins.Of(worktree), pins.Of(kit.Main)));

        // What every process reads of the launch, recorded before its work starts: this process's record, the main checkout's
        // git directory sealed and what the work writes - the worktree's own git directory among it.
        var record = Assert.Single(JsonStateFile.Read<GitWorkRecordFile>(kit.Harness.FileSystem, recordFile)!.Records);

        Assert.Equal((identity.CurrentId, identity.Current), (record.ProcessId, record.ProcessStamp));
        Assert.Equal([git], record.Sealed.ToArray());
        Assert.Equal(written, record.Writes!.ToArray());

        // And each tree the launch pins, as it pins them, which every other process's gits then meet as this one's do.
        (string, string, string, bool)[] pinnedHere = [(worktree, own, own, true), (kit.Main, git, git, false)];
        Assert.Equal(
            pinnedHere.OrderBy(pin => pin.Item1, StringComparer.Ordinal),
            record.Pins!.Select(pin => (pin.Tree, pin.GitDirectory, pin.CommonDirectory, pin.WritesGit)).OrderBy(pin => pin.Tree, StringComparer.Ordinal));
        Assert.All(record.Pins!, pin =>
        {
            Assert.Equal(hidden, pin.Hidden);
            Assert.Equal(written, pin.Written!);
        });
        Assert.Equal(new AgentIsolationRecord(AgentIsolationMode.Required) { Mechanism = "test", Version = "1.0" }, isolated.Record);

        // Every launch of the step's directory is known by the same name in the run's temp, however often it is set up again.
        using var again = await isolation.ForLaunchAsync(config, ground, kit.Main, launch, Token);

        Assert.Equal(claudeTemp, again.ForClaudeCode!.Profile.Temp);

        isolated.Dispose();
    }

    /// <summary>
    /// A step over one of git's linked worktrees writes, by its launch's profile, the worktree's
    /// own git directory alone - its directory under the main checkout's .git/worktrees/ - and nothing of the common
    /// directory it shares: no object, no ref, no log and no large-file store of the main checkout's is written or held by
    /// any rule, so git add and git fetch fail inside the isolation there, and the launch says so at its start; a
    /// replacement made in the main checkout while it ran is none of its decision's, for it writes no ref of that
    /// repository's.
    /// </summary>
    [Fact]
    public async Task ALinkedWorktree_WritesItsOwnGitDirectoryAlone_AndSaysSo_AMainsReplacementNotItsAnswer()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.LinkedWorktreeAsync("a1");
        var work = kit.Layout.WorkDirectory("a1");
        Directory.CreateDirectory(work);
        var launch = Path.Combine(kit.Layout.Directory, "steps", "think");
        var platform = new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism()));
        var isolation = IsolationOver.Environment(platform, kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var ground = AgentStepGround.Of(
            config,
            definition: null,
            new WorkflowStep { Name = "think", Type = "reason" },
            new AgentWorkspace(worktree, work, kit.Main, [], worktree, kit.Layout.Directory),
            webSearchGiven: false,
            HiddenGround.None);

        using var isolated = await isolation.ForLaunchAsync(config, ground, kit.Main, launch, Token);

        var git = Path.Combine(kit.Main, ".git");
        var linked = Assert.Single(Directory.GetDirectories(Path.Combine(git, "worktrees")));
        var root = IsolationRoot(home.Path);
        var caches = Path.Combine(root, IsolationCaches.Directory, IsolationCaches.ScopeName([worktree, work, linked], []));
        var settings = Path.Combine(worktree, HarnessLayout.DirectoryName);
        var claudeCode = isolated.ForClaudeCode!.Profile;
        IReadOnlyList<IsolatedWrite> writes =
        [
            new(worktree, Directory: true, Writable: true),
            new(work, Directory: true, Writable: true),
            new(linked, Directory: true, Writable: true),
            new(caches, Directory: true, Writable: true),
            new(Path.Combine(worktree, ".git"), Directory: false, Writable: false),
            new(settings, Directory: true, Writable: false),
            .. ground.StateDirectories
                .Where(state => IsolationProfile.Covers(worktree, state) && !IsolationProfile.Covers(settings, state) && Directory.Exists(state))
                .Select(state => new IsolatedWrite(state, Directory: true, Writable: false)),
            new(Path.Combine(linked, "config.worktree"), Directory: false, Writable: false),
            new(Path.Combine(linked, AgentIsolation.CommonDirectoryFile), Directory: false, Writable: false),
            new(Path.Combine(linked, "gitdir"), Directory: false, Writable: false),
            new(Path.Combine(linked, "modules"), Directory: true, Writable: false),
        ];

        // Claude Code's profile writes what the launch writes, and its own temporary directory beside.
        Assert.Equal(
            writes.Append(new(claudeCode.Temp!, Directory: true, Writable: true)).OrderBy(write => write.Path, StringComparer.Ordinal),
            claudeCode.Writes.OrderBy(write => write.Path, StringComparer.Ordinal));

        // The common directory the worktree shares with the main checkout: no rule of the launch's reaches its objects, its
        // refs, its logs or its large-file store, and none of them is made.
        Assert.DoesNotContain(claudeCode.Writes, write => write.Writable && IsolationProfile.Covers(git, write.Path) && !IsolationProfile.Covers(linked, write.Path));
        Assert.DoesNotContain(claudeCode.Writes, write => IsolationProfile.Covers(Path.Combine(git, "objects"), write.Path) || IsolationProfile.Covers(Path.Combine(git, "refs"), write.Path) || IsolationProfile.Covers(Path.Combine(git, "logs"), write.Path));
        Assert.False(Directory.Exists(Path.Combine(git, "refs", "replace")), "a place of the main checkout's git directory, read-only to the work, is made");
        Assert.Equal(
            [$"'{worktree}' is one of git's linked worktrees: git add and git fetch fail there inside the isolation"],
            isolated.LinkedWorktrees);

        // A replacement in the main checkout is not this launch's to answer: it writes no ref of that repository's.
        var replaced = (await kit.Harness.RunGitAsync(kit.Main, ["rev-parse", "HEAD"], Token)).StandardOutput.Trim();
        await kit.Harness.RunGitAsync(kit.Main, ["commit", "--quiet", "--allow-empty", "-m", "in its place"], Token);
        await kit.Harness.RunGitAsync(kit.Main, ["replace", replaced, "HEAD"], Token);

        Assert.Null(await isolated.AfterwardAsync(Token));
    }

    /// <summary>
    /// The places the isolation hides from every command are one list, which a read of the tool's that follows a link - a
    /// pull - is held to as every profile is: the main checkout's credential slots, every Claude Code directory, the
    /// file Claude Code keeps beside one named .claude, and every place the user keeps credentials in.
    /// </summary>
    [Fact]
    public async Task TheHiddenPlaces_AreTheSlots_AndEveryClaudeCodeDirectory_WithItsFile()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var claude = Directory.CreateDirectory(Path.Combine(home.Path, ".claude")).FullName;
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);

        var hidden = await isolation.HiddenAsync(new HarnessConfig { Worktrees = OrchestrationKit.Settings }, kit.Main, Token);

        Assert.Equal(
            [
                .. HarnessLayout.SecretSlotDirectoriesUnder(kit.Main).Select(slot => new IsolatedPath(slot, Directory: true)),
                new IsolatedPath(claude, Directory: true),
                new IsolatedPath(claude + ".json", Directory: false),
                .. UserCredentials.Of(new HarnessConfig(), home.Path, new HostPlatform().Current, _ => null, new SystemKept(null)).Cast<HiddenPlace>().Select(credential => new IsolatedPath(credential.Path, credential.Directory)),
            ],
            hidden.Places);
    }

    /// <summary>
    /// What the isolation hides is handed back by the spellings it judged each place by, the one owner's answer
    /// (<see cref="PlaceSpellings.All"/>), so whoever reads them - a pull, judging a host's mounts against them - spells none
    /// again: a place the user keeps credentials in through a link on its way is handed as the place the system opens, where
    /// the link leads, and never as the link spells it.
    /// </summary>
    [Fact]
    public async Task WhatTheIsolationHides_IsHandedBackByTheSpellingsItJudgedEachPlaceBy()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        using var kept = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var real = Directory.CreateDirectory(Path.Combine(kept.Path, "real")).FullName;
        var linked = Path.Combine(kept.Path, "linked");
        TestLinks.DirectoryLink(linked, real);
        await File.WriteAllTextAsync(Path.Combine(real, "credentials"), "secret", Token);
        var isolation = IsolationOver.Environment(
            new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())),
            kit.Harness.GitClient,
            kit.Harness.FileSystem,
            new HomedPlatform(home.Path),
            name => name == "AWS_SHARED_CREDENTIALS_FILE" ? Path.Combine(linked, "credentials") : null);

        var hidden = await isolation.HiddenAsync(new HarnessConfig { Worktrees = OrchestrationKit.Settings }, kit.Main, Token);

        Assert.Equal(
            [new IsolatedPath(Path.Combine(real, "credentials"), Directory: false)],
            hidden.Places.Where(place => place.Path.StartsWith(kept.Path + Path.DirectorySeparatorChar, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Under every mechanism - one that gives the child no temporary directory of its own, as bubblewrap and macOS's sandbox
    /// do, and one that gives it one and runs a program whole inside one placement of it, as MXC's container does - a Claude
    /// Code launch's whole process is given the one profile: the launch's, the slots still hidden, Claude Code's own
    /// directory and its file written, and a temporary directory of its own in the launch's records where the launch
    /// belongs to no run - named to it by TMPDIR and CLAUDE_CODE_TMPDIR, before the declared caches' variables - made by its
    /// client, not here; no temporary directory of the isolation's is made, and the records name the mechanism, with what
    /// holding an anchor costs there.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnderEveryMechanism_AClaudeCodeLaunchIsGivenTheOneProfile_ItsOwnPlacesAndTempWritten(bool ownTemp)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var claude = Directory.CreateDirectory(Path.Combine(home.Path, ".claude")).FullName;
        await File.WriteAllTextAsync(claude + ".json", "{}", Token);
        var mechanism = new PassThroughMechanism { OwnTemp = ownTemp, AnchorCost = "read alone" };
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(mechanism)), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var directory = SideTaskLayout.Of(layout, "one").Directory;

        using var isolated = await isolation.ForLaunchAsync(config, SideTaskPolicy.Ground(layout, config, new HiddenGround([claude], [], [])), kit.Main, directory, Token);

        var root = IsolationRoot(home.Path);
        var slots = HarnessLayout.SecretSlotDirectoriesUnder(kit.Main).Where(Directory.Exists).Select(slot => new IsolatedPath(slot, Directory: true)).ToList();
        var whole = isolated.ForClaudeCode!;
        var claudeTemp = whole.Profile.Temp!;
        IReadOnlyList<IsolatedWrite> own = [new(claudeTemp, Directory: true, Writable: true), new(claude, Directory: true, Writable: true), new(claude + ".json", Directory: false, Writable: true)];

        var caches = Path.Combine(root, IsolationCaches.Directory);
        var scope = IsolationCaches.ScopeName(whole.Profile.Writes.Where(write => write.Writable && Path.GetDirectoryName(write.Path) != caches && !own.Contains(write)).Select(write => write.Path), []);

        // Where mirrors are made, the main checkout's mirror place too, hidden from Claude Code's whole process.
        IsolatedPath[] mirror = [new IsolatedPath(Path.Combine(kit.Main, ".git", GitMirrors.PlaceName), Directory: true), new IsolatedPath(GitWorkRecords.LocksIn(AccountRoot(home.Path)), Directory: true)];

        Assert.Same(mechanism, whole.Mechanism);
        Assert.Equal((directory, AgentIsolation.ClaudeCodeTempDirectory), (Path.GetDirectoryName(claudeTemp), Path.GetFileName(claudeTemp)));
        Assert.Equal((false, false), (Directory.Exists(claudeTemp), Directory.Exists(Path.Combine(root, IsolationCaches.TempDirectory))));
        Assert.Equal([new(IsolationCaches.TempVariable, claudeTemp), new(AgentIsolation.ClaudeCodeTempVariable, claudeTemp), .. IsolationCaches.Environment(Path.Combine(caches, scope)), .. DotnetFirstRun.Settings, .. AgentIsolation.GitVariables], whole.Profile.Environment);
        Assert.Equal([.. slots, .. mirror], whole.Profile.Hidden);
        Assert.Equal(own, whole.Profile.Writes.Where(own.Contains).OrderBy(write => write.Path == claudeTemp ? 0 : 1).ThenBy(write => write.Path, StringComparer.Ordinal));
        Assert.Empty(whole.Profile.Reopened);
        Assert.Equal(("test", "read alone", (string?)null), (isolated.Record.Mechanism, isolated.Record.AnchorCost, isolated.Record.None));
    }

    /// <summary>
    /// A side-task works over the main checkout, which it writes with its git directory whole: inside it, its git's
    /// code-running files - the hooks core.hooksPath names and the git directory's own beside them - its submodules, its
    /// replacements, its alternates and a file its configuration includes only on another branch with the one that file
    /// includes in turn, its configuration
    /// directory and the tool's state are written by nobody, its slots hidden. Its records' directory, beneath the sealed
    /// side-tasks directory, is never made - so a claim of its name finds none there - and a state file that is not there
    /// is never made, for the tool reads it as meaning something.
    /// </summary>
    [Fact]
    public async Task ASideTask_WritesTheMainTree_ButItsGitsCodeItsConfigurationAndTheState_ItsRecordsNeverMade()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { Isolation = AgentIsolationMode.Preferred } };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var ground = SideTaskPolicy.Ground(layout, config, HiddenGround.None);
        var records = SideTaskLayout.Of(layout, "one").Directory;

        // Hooks run from elsewhere, and a file included only on another branch, which includes another in turn: the common
        // directory's own hooks and both files are held all the same.
        await kit.Harness.RunGitAsync(kit.Main, ["config", "core.hooksPath", ".husky"], Token);
        await kit.Harness.RunGitAsync(kit.Main, ["config", "includeIf.onbranch:elsewhere.path", "shared.config"], Token);
        await File.WriteAllTextAsync(Path.Combine(kit.Main, ".git", "shared.config"), "[include]\n\tpath = deeper.config\n", Token);
        await File.WriteAllTextAsync(Path.Combine(kit.Main, ".git", "deeper.config"), string.Empty, Token);

        using var isolated = await isolation.ForLaunchAsync(config, ground, kit.Main, records, Token);

        var writes = isolated.ForClaudeCode!.Profile.Writes;

        Assert.Equal(new IsolatedWrite(kit.Main, Directory: true, Writable: true), writes[0]);
        Assert.Contains(new IsolatedWrite(Path.Combine(kit.Main, ".git"), Directory: true, Writable: true), writes);
        Assert.Contains(new IsolatedWrite(Path.Combine(kit.Main, ".git", "hooks"), Directory: true, Writable: false), writes);
        Assert.Contains(new IsolatedWrite(Path.Combine(kit.Main, ".husky"), Directory: true, Writable: false), writes);
        Assert.Contains(new IsolatedWrite(Path.Combine(kit.Main, ".git", "modules"), Directory: true, Writable: false), writes);
        Assert.Contains(new IsolatedWrite(Path.Combine(kit.Main, ".git", "refs", "replace"), Directory: true, Writable: false), writes);
        Assert.Contains(new IsolatedWrite(Path.Combine(kit.Main, ".git", "objects", "info"), Directory: true, Writable: false), writes);
        Assert.Contains(new IsolatedWrite(Path.Combine(kit.Main, ".git", "shared.config"), Directory: false, Writable: false), writes);
        Assert.Contains(new IsolatedWrite(Path.Combine(kit.Main, ".git", "deeper.config"), Directory: false, Writable: false), writes);
        Assert.Contains(new IsolatedWrite(Path.Combine(kit.Main, HarnessLayout.DirectoryName), Directory: true, Writable: false), writes);
        Assert.Contains(new IsolatedWrite(Path.Combine(kit.Main, HarnessLayout.SideTasksDirectoryName), Directory: true, Writable: false), writes);
        Assert.Contains(new IsolatedWrite(Path.Combine(kit.Main, HarnessLayout.DownloadsDirectoryName), Directory: true, Writable: false), writes);
        Assert.Contains(new IsolatedWrite(Path.Combine(kit.Main, HarnessLayout.PackagesDirectoryName), Directory: true, Writable: false), writes);
        Assert.DoesNotContain(writes, write => write.Path == records || Path.GetFileName(write.Path) == HarnessLayout.SyncedCopyMarkerName);
        Assert.False(Directory.Exists(records), records);
        Assert.False(File.Exists(Path.Combine(kit.Main, HarnessLayout.DirectoryName, HarnessLayout.SyncedCopyMarkerName)));
        Assert.Equal(AgentIsolationMode.Preferred, isolated.Record.Mode);
    }

    /// <summary>
    /// A main checkout's git directory, written whole, holds its commondir and its worktrees/ from the work: the commondir
    /// made naming that directory itself, which git takes as no pointer - its common directory is its git directory still -
    /// and a later launch takes it as it stands; one that leads elsewhere starts no launch under either mode, with its own
    /// remedy, and a gitdir there, which git never follows from a main checkout, keeps nothing from it.
    /// </summary>
    [Fact]
    public async Task AMainCheckoutsCommondir_IsMadeNamingItselfAndHeld_AndOneLeadingElsewhere_StartsNothing()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var ground = SideTaskPolicy.Ground(layout, config, HiddenGround.None);
        var records = SideTaskLayout.Of(layout, "one").Directory;
        var git = Path.Combine(kit.Main, ".git");
        var pointer = Path.Combine(git, AgentIsolation.CommonDirectoryFile);
        AgentIsolation Isolation() => IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);

        using var first = await Isolation().ForLaunchAsync(config, ground, kit.Main, records, Token);

        Assert.Equal(AgentIsolation.ItsOwnDirectory, await File.ReadAllTextAsync(pointer, Token));
        Assert.Contains(new IsolatedWrite(pointer, Directory: false, Writable: false), first.ForClaudeCode!.Profile.Writes);
        Assert.Contains(new IsolatedWrite(Path.Combine(git, "worktrees"), Directory: true, Writable: false), first.ForClaudeCode.Profile.Writes);

        var named = (await kit.Harness.GitClient.RunAsync(kit.Main, ["rev-parse", "--path-format=absolute", "--git-dir", "--git-common-dir"], cancellationToken: Token)).OutputLines;

        Assert.Equal(2, named.Count);
        Assert.All(named, line => PathAssert.Same(git, Path.GetFullPath(line.Trim())));

        using var again = await Isolation().ForLaunchAsync(config, ground, kit.Main, records, Token);

        Assert.Equal((false, "test"), (again.Mechanism is null, again.Mechanism?.Name));

        await File.WriteAllTextAsync(pointer, "/elsewhere/.git", Token);
        using var planted = await Isolation().ForLaunchAsync(config, ground, kit.Main, records, Token);

        Assert.Equal(
            (true, true, $"'{pointer}' leads git to another repository's own files, where a main checkout's git directory holds none but one naming itself - something made it", $"look at where '{pointer}' leads, and remove it"),
            (planted.Mechanism is null, planted.EveryMode, planted.Without, planted.Remedy));

        File.Delete(pointer);
        await File.WriteAllTextAsync(Path.Combine(git, "gitdir"), "/elsewhere/.git", Token);
        using var beside = await Isolation().ForLaunchAsync(config, ground, kit.Main, records, Token);

        Assert.Equal((false, "test"), (beside.Mechanism is null, beside.Mechanism?.Name));
    }

    /// <summary>
    /// A main checkout's commondir is read as git reads it, made whole by the one reading of a directory: on Windows one
    /// naming its own git directory with a space at its end names another place - git joins objects and refs to the
    /// directory of that name, while every reader handed it whole reads the git directory itself - so it leads git
    /// elsewhere, and keeps the launch from any isolation with its own remedy; never taken for one naming itself.
    /// </summary>
    [Fact]
    public async Task AMainCheckoutsCommondirNamingItselfWithASpaceAtItsEnd_LeadsElsewhere_OnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a directory whose last name ends in a space as another place.");

        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var git = Path.Combine(kit.Main, ".git");
        var pointer = Path.Combine(git, AgentIsolation.CommonDirectoryFile);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);

        await File.WriteAllTextAsync(pointer, git.Replace('\\', '/') + " ", Token);

        var places = await isolation.GitPlacesAsync([kit.Main], Token);

        Assert.Equal(
            ($"'{pointer}' leads git to another repository's own files, where a main checkout's git directory holds none but one naming itself - something made it",
                $"look at where '{pointer}' leads, and remove it"),
            (places.Unread, places.Remedy));
    }

    /// <summary>
    /// A main checkout's commondir naming a place past one the walk cannot see past is never said to lead git to another
    /// repository's own files - nothing says where it leads - but raised as the walk raised it, naming the place.
    /// </summary>
    [Fact]
    public async Task AMainCheckoutsCommondirUntoldPastAPlace_IsRaisedAsGitsPlacesAreFound_NeverSaidToLeadElsewhere()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        using var walled = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var named = Path.Combine(walled.Path, ".git");
        await File.WriteAllTextAsync(Path.Combine(kit.Main, ".git", AgentIsolation.CommonDirectoryFile), named, Token);
        var untold = new UntoldPast(kit.Harness.FileSystem, walled.Path);
        var platform = new HomedPlatform(home.Path);
        var isolation = new AgentIsolation(
            new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())),
            kit.Harness.GitClient,
            untold,
            platform,
            WindowsDouble.Disks(),
            hidden: new HiddenGroundReader(untold, platform, keys: null, _ => null));

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => isolation.GitPlacesAsync([kit.Main], Token));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Message(named), raised.Message);
    }

    /// <summary>
    /// A main checkout whose repository keeps its refs in a reftable is made no commondir of its own - any file there,
    /// whatever it holds, breaks every commit git makes on a branch - the path held sealed with no file there: git commits
    /// on a branch inside the isolation, and a replacement made in the reftable while it ran is answered once it has, as
    /// git lists it there.
    /// </summary>
    [Fact]
    public async Task AMainCheckoutOfAReftableRepository_IsMadeNoCommondir_ThePathHeldSealedAbsent_CommitsWorking_AndMainsReplacementAnswered()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var harness = new HarnessFactory();
        var main = Directory.CreateDirectory(Path.Combine(temp.Path, "main")).FullName;
        var made = await harness.GitClient.RunAsync(main, ["init", "--quiet", "--ref-format=reftable", "-b", "main", "."], cancellationToken: Token);

        Assert.SkipUnless(made.Succeeded, $"this git keeps no refs in a reftable: {made.FailureMessage}");

        await harness.RunGitAsync(main, ["config", "user.email", "test@example.com"], Token);
        await harness.RunGitAsync(main, ["config", "user.name", "Test"], Token);
        await harness.RunGitAsync(main, ["commit", "--quiet", "--allow-empty", "-m", "base"], Token);
        var config = new HarnessConfig();
        var layout = new HarnessLayout(main, main);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), harness.GitClient, harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        var ground = SideTaskPolicy.Ground(layout, config, HiddenGround.None);
        var git = Path.Combine(main, ".git");
        var pointer = Path.Combine(git, AgentIsolation.CommonDirectoryFile);

        using var isolated = await isolation.ForLaunchAsync(config, ground, main, SideTaskLayout.Of(layout, "one").Directory, Token);

        Assert.Equal((false, "test"), (isolated.Mechanism is null, isolated.Mechanism?.Name));
        Assert.False(File.Exists(pointer), pointer);
        Assert.Contains(new IsolatedWrite(pointer, Directory: false, Writable: false), isolated.ForClaudeCode!.Profile.Writes);

        // A commit on a branch, made inside the layer Claude Code's own process runs in over the tree: any commondir file
        // there would end it with 'cannot lock references', so none is made.
        var committed = await RealIsolation.InsideAsync(isolated.ForClaudeCode!, main, "git", "commit", "--quiet", "--allow-empty", "-m", "inside");

        Assert.Equal(0, committed.ExitCode);

        // A replacement made in the reftable while it ran is answered once it has, the tool's own git listing it there.
        var replaced = (await harness.RunGitAsync(main, ["rev-parse", "HEAD"], Token)).StandardOutput.Trim();
        await harness.RunGitAsync(main, ["commit", "--quiet", "--allow-empty", "-m", "in its place"], Token);
        await harness.RunGitAsync(main, ["replace", replaced, "HEAD"], Token);
        var name = $"refs/replace/{replaced}";

        Assert.Equal(
            $"'{git}' came to hold {name} while it ran: a replacement, which puts other content in place of an object for every git started outside that reads it - so nothing goes on over the trees; look at what it puts in place, and remove it with git update-ref -d {name}",
            await isolated.AfterwardAsync(Token));
    }

    /// <summary>
    /// A main checkout of a reftable repository that holds a commondir already - one an earlier version of this tool made -
    /// is launched over under neither mode, saying what any file there breaks - every commit git makes on a branch, whatever
    /// it holds - and naming its removal.
    /// </summary>
    [Fact]
    public async Task AMainCheckoutOfAReftableRepositoryHoldingACommondir_StartsNoLaunchUnderEitherMode()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var harness = new HarnessFactory();
        var main = Directory.CreateDirectory(Path.Combine(temp.Path, "main")).FullName;
        var made = await harness.GitClient.RunAsync(main, ["init", "--quiet", "--ref-format=reftable", "-b", "main", "."], cancellationToken: Token);

        Assert.SkipUnless(made.Succeeded, $"this git keeps no refs in a reftable: {made.FailureMessage}");

        var config = new HarnessConfig();
        var layout = new HarnessLayout(main, main);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), harness.GitClient, harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        var ground = SideTaskPolicy.Ground(layout, config, HiddenGround.None);
        var pointer = Path.Combine(main, ".git", AgentIsolation.CommonDirectoryFile);

        await File.WriteAllTextAsync(pointer, AgentIsolation.ItsOwnDirectory, Token);

        using var isolated = await isolation.ForLaunchAsync(config, ground, main, SideTaskLayout.Of(layout, "one").Directory, Token);

        Assert.Equal(
            (true,
                true,
                $"'{pointer}' is there, and the repository keeps its refs in a reftable, where any commondir file in a git directory the work writes breaks every commit git makes on a branch, whatever it holds - something made it",
                $"remove '{pointer}', which nothing makes in a repository that keeps its refs in a reftable"),
            (isolated.Mechanism is null, isolated.EveryMode, isolated.Without, isolated.Remedy));
    }

    /// <summary>
    /// A main checkout of a reftable repository under a mechanism that holds no path that is not there - bubblewrap, whose
    /// every rule is a mount - leaves the launch with no isolation, for whatever it mounted over the absent commondir would
    /// put a file of its own there, and any file there breaks every commit on a branch; the remedy names the migration that
    /// gives the repository a commondir naming itself instead.
    /// </summary>
    [Fact]
    public async Task AMainCheckoutOfAReftableRepository_WhereTheMechanismHoldsNoAbsentPath_LeavesTheLaunchWithNoIsolation()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var harness = new HarnessFactory();
        var main = Directory.CreateDirectory(Path.Combine(temp.Path, "main")).FullName;
        var made = await harness.GitClient.RunAsync(main, ["init", "--quiet", "--ref-format=reftable", "-b", "main", "."], cancellationToken: Token);

        Assert.SkipUnless(made.Succeeded, $"this git keeps no refs in a reftable: {made.FailureMessage}");

        var config = new HarnessConfig();
        var layout = new HarnessLayout(main, main);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism("bubblewrap", "0.9.0") { HoldsAnAbsentFile = false })), harness.GitClient, harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        var ground = SideTaskPolicy.Ground(layout, config, HiddenGround.None);
        var pointer = Path.Combine(main, ".git", AgentIsolation.CommonDirectoryFile);

        using var isolated = await isolation.ForLaunchAsync(config, ground, main, SideTaskLayout.Of(layout, "one").Directory, Token);

        Assert.Equal(
            (true,
                $"agentPolicy.isolation is \"required\" and '{pointer}' cannot be held, for the repository keeps its refs in a reftable, where no commondir file may stand in a git directory the work writes, and bubblewrap holds no path that is not there - whatever it mounted over one would put a file of its own there, so the agent runs with no isolation of the operating system's, and nothing it writes is built, tested or run here; put the repository's refs in the files format (git refs migrate --ref-format=files), where a main checkout's commondir naming itself breaks nothing"),
            (isolated.Mechanism is null, isolated.Notice));
        Assert.False(File.Exists(pointer), pointer);
    }

    /// <summary>
    /// The tool's own variable for its per-user state naming no fully qualified path leaves the launch with no isolation,
    /// saying the isolation's caches have nowhere to be kept and why, and naming the remedy: the caches never fall back to
    /// the user's own cache directory, the very place the variable was set to leave, and nothing is made there.
    /// </summary>
    [Fact]
    public async Task AStateVariableNamingNoFullyQualifiedPath_LeavesTheLaunchWithNoIsolation_AndMakesNothingInTheUsersCache()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var harness = new HarnessFactory();
        var main = Directory.CreateDirectory(Path.Combine(temp.Path, "main")).FullName;
        await harness.InitializeGitRepositoryAsync(main, Token);

        var config = new HarnessConfig();
        var layout = new HarnessLayout(main, main);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), harness.GitClient, harness.FileSystem, new HomedPlatform(home.Path), name => name == UserState.Variable ? "state" : null);
        var ground = SideTaskPolicy.Ground(layout, config, HiddenGround.None);

        using var isolated = await isolation.ForLaunchAsync(config, ground, main, SideTaskLayout.Of(layout, "one").Directory, Token);

        Assert.Equal(
            (true,
                $"agentPolicy.isolation is \"required\" and the isolation's caches have nowhere to be kept: {UserState.Variable} names 'state', which is no fully qualified path, so the agent runs with no isolation of the operating system's, and nothing it writes is built, tested or run here; name a fully qualified directory in {UserState.Variable}, or leave it unset"),
            (isolated.Mechanism is null, isolated.Notice));
        Assert.Empty(Directory.EnumerateFileSystemEntries(home.Path));
    }

    /// <summary>
    /// Where the system keeps no home for the account the tool runs as, the launch has no isolation, saying the lock every
    /// git of the tool's over a place holds has nowhere to be kept and why, and naming the remedy: no variable stands in
    /// for the account's home - the home the process was given among them - so no lock is ever taken where another process
    /// of the account would not find it, and nothing is made in that home.
    /// </summary>
    [Fact]
    public async Task AnAccountTheSystemKeepsNoHomeFor_LeavesTheLaunchWithNoIsolation_AndMakesNothingInTheHomeItWasGiven()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var harness = new HarnessFactory();
        var main = Directory.CreateDirectory(Path.Combine(temp.Path, "main")).FullName;
        await harness.InitializeGitRepositoryAsync(main, Token);

        var config = new HarnessConfig();
        var layout = new HarnessLayout(main, main);
        var host = HostDoubles.Platform(new HostPlatform().Current, home: home.Path);
        host.AccountHome.Returns((string?)null);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), harness.GitClient, harness.FileSystem, host, _ => null);
        var ground = SideTaskPolicy.Ground(layout, config, HiddenGround.None);

        using var isolated = await isolation.ForLaunchAsync(config, ground, main, SideTaskLayout.Of(layout, "one").Directory, Token);

        Assert.Equal(
            (true,
                "agentPolicy.isolation is \"required\" and the lock every git of the tool's over a place holds has nowhere to be kept: the system keeps no home that is there for the account this process runs as, and the tool takes it from the system alone, so the agent runs with no isolation of the operating system's, and nothing it writes is built, tested or run here; run the tool as an account the system keeps a home for that is there (its passwd entry's on Linux and macOS, its profile on Windows)"),
            (isolated.Mechanism is null, isolated.Notice));
        Assert.Empty(Directory.EnumerateFileSystemEntries(home.Path));
    }

    /// <summary>
    /// A worktree added while a launch ran - beside a step in another worktree, or beside a side-task in the main checkout,
    /// by the tool or by a person - fails nothing once it has: the work writes no worktree's git directory but its own, so
    /// nothing made there can be its; and every linked worktree's .git file standing inside a place the work writes is held.
    /// </summary>
    [Fact]
    public async Task AWorktreeAddedWhileALaunchRan_FailsNothing_AndEveryLinkedWorktreesGitFileWhereTheWorkWrites_IsHeld()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("a1");
        var inside = Path.Combine(kit.Main, "inside");
        await kit.Harness.RunGitAsync(kit.Main, ["worktree", "add", "--quiet", inside, "-b", "inside"], Token);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        var step = AgentStepGround.Of(
            config,
            definition: null,
            new WorkflowStep { Name = "think", Type = "reason" },
            new AgentWorkspace(worktree, kit.Layout.WorkDirectory("a1"), kit.Main, [], worktree, kit.Layout.Directory),
            webSearchGiven: false,
            HiddenGround.None);

        using var sideTask = await isolation.ForLaunchAsync(config, SideTaskPolicy.Ground(layout, config, HiddenGround.None), kit.Main, SideTaskLayout.Of(layout, "one").Directory, Token);
        using var inWorktree = await isolation.ForLaunchAsync(config, step, kit.Main, Path.Combine(kit.Layout.Directory, "steps", "think"), Token);

        _ = await kit.CreateAgentAsync("a2");
        await kit.Harness.RunGitAsync(kit.Main, ["worktree", "add", "--quiet", Path.Combine(temp.Path, "by-hand"), "-b", "by-hand"], Token);

        Assert.Equal(((string?)null, (string?)null), (await sideTask.AfterwardAsync(Token), await inWorktree.AfterwardAsync(Token)));
        Assert.Contains(new IsolatedWrite(Path.Combine(inside, ".git"), Directory: false, Writable: false), sideTask.ForClaudeCode!.Profile.Writes);
        Assert.DoesNotContain(inWorktree.ForClaudeCode!.Profile.Writes, write => write.Path == Path.Combine(inside, ".git"));
    }

    /// <summary>
    /// The state of an operation under way made in a git directory the work wrote - a main checkout's, a worktree's own -
    /// or changed there while it ran is what its decision answers once it has, naming it and the remedy: remove it, never
    /// continue or abort it; one there before and left as it was, and one in a git directory the work did not write, are
    /// not.
    /// </summary>
    [Fact]
    public async Task AnOperationsStateMadeOrChangedWhereTheWorkWrote_IsAnsweredAfterward_ButOneLeftAsItWasIsNot()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.LinkedWorktreeAsync("a1");
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var git = Path.Combine(kit.Main, ".git");
        var linked = Assert.Single(Directory.GetDirectories(Path.Combine(git, "worktrees")));
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        var step = AgentStepGround.Of(
            config,
            definition: null,
            new WorkflowStep { Name = "think", Type = "reason" },
            new AgentWorkspace(worktree, kit.Layout.WorkDirectory("a1"), kit.Main, [], worktree, kit.Layout.Directory),
            webSearchGiven: false,
            HiddenGround.None);
        static string Said(string place, string how) => $"'{place}' {how} while it ran: the state of an operation under way, which git's next continue outside - the user's, an editor's - goes on with as it lies, running each exec line its todo holds - so nothing goes on over the trees; look at what it holds, and remove it - never continue the operation, nor abort it, which puts the branch where the state says";

        using var hooks = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfHooks(config, kit.Main, kit.Main, sshAgent: false), kit.Main, Token);
        using var inWorktree = await isolation.ForLaunchAsync(config, step, kit.Main, Path.Combine(kit.Layout.Directory, "steps", "think"), Token);
        var rebase = Directory.CreateDirectory(Path.Combine(git, "rebase-merge")).FullName;
        await File.WriteAllTextAsync(Path.Combine(rebase, "git-rebase-todo"), "exec touch ran\n", Token);
        var applying = Directory.CreateDirectory(Path.Combine(linked, "rebase-apply")).FullName;

        Assert.Equal(Said(rebase, "was made"), await hooks.AfterwardAsync(Token));
        Assert.Equal(Said(applying, "was made"), await inWorktree.AfterwardAsync(Token));

        Directory.Delete(applying);
        using var leftAsItWas = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfHooks(config, kit.Main, kit.Main, sshAgent: false), kit.Main, Token);
        using var stillInWorktree = await isolation.ForLaunchAsync(config, step, kit.Main, Path.Combine(kit.Layout.Directory, "steps", "think"), Token);

        Assert.Equal(((string?)null, (string?)null), (await leftAsItWas.AfterwardAsync(Token), await stillInWorktree.AfterwardAsync(Token)));

        await File.AppendAllTextAsync(Path.Combine(rebase, "git-rebase-todo"), "exec touch more\n", Token);

        Assert.Equal(Said(rebase, "changed"), await leftAsItWas.AfterwardAsync(Token));
        Assert.Null(await stillInWorktree.AfterwardAsync(Token));
    }

    /// <summary>
    /// A replacement made or moved in a repository whose refs the work wrote is what its decision answers once it has -
    /// as git lists the replacements, loose or packed, so the tool opens no ref file the work wrote itself - and one there
    /// before and left as it was is not.
    /// </summary>
    [Fact]
    public async Task AReplacementMadeOrMoved_IsAnsweredAfterward_AsGitListsIt_NoRefFileOpenedByTheTool()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var ground = SideTaskPolicy.Ground(layout, config, HiddenGround.None);
        var records = SideTaskLayout.Of(layout, "one").Directory;
        var git = Path.Combine(kit.Main, ".git");
        var opened = new OpeningFileSystem(kit.Harness.FileSystem);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, opened, new HomedPlatform(home.Path), _ => null);
        var replaced = (await kit.Harness.RunGitAsync(kit.Main, ["rev-parse", "HEAD"], Token)).StandardOutput.Trim();
        await kit.Harness.RunGitAsync(kit.Main, ["commit", "--quiet", "--allow-empty", "-m", "in its place"], Token);
        var inItsPlace = (await kit.Harness.RunGitAsync(kit.Main, ["rev-parse", "HEAD"], Token)).StandardOutput.Trim();
        await kit.Harness.RunGitAsync(kit.Main, ["commit", "--quiet", "--allow-empty", "-m", "moved to"], Token);
        var movedTo = (await kit.Harness.RunGitAsync(kit.Main, ["rev-parse", "HEAD"], Token)).StandardOutput.Trim();
        var name = $"refs/replace/{replaced}";
        var said = $"'{git}' came to hold {name} while it ran: a replacement, which puts other content in place of an object for every git started outside that reads it - so nothing goes on over the trees; look at what it puts in place, and remove it with git update-ref -d {name}";

        using var making = await isolation.ForLaunchAsync(config, ground, kit.Main, records, Token);
        await kit.Harness.RunGitAsync(kit.Main, ["replace", replaced, inItsPlace], Token);

        Assert.Equal(said, await making.AfterwardAsync(Token));

        await kit.Harness.RunGitAsync(kit.Main, ["pack-refs", "--all"], Token);
        using var moving = await isolation.ForLaunchAsync(config, ground, kit.Main, records, Token);

        Assert.Null(await moving.AfterwardAsync(Token));

        await kit.Harness.RunGitAsync(kit.Main, ["replace", "-f", replaced, movedTo], Token);

        Assert.Equal(said, await moving.AfterwardAsync(Token));
        Assert.DoesNotContain(opened.OpenedFiles, path => Path.GetFileName(path) == "packed-refs" || path.Contains(Path.Combine(".git", "refs"), StringComparison.Ordinal));
    }

    /// <summary>
    /// In a repository that keeps its refs in a reftable, a work a linked worktree does writes no ref of it at all - the
    /// common reftable/, where git writes every ref and whose refs/ is a stub, is read-only to the work as the objects and
    /// the logs are - so a replacement made in the main checkout while it ran is not answered: nothing it could write
    /// there.
    /// </summary>
    [Fact]
    public async Task InAReftableRepository_ALinkedWorktreesWorkWritesNoRef_AndMainsReplacementIsNotItsAnswer()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var harness = new HarnessFactory();
        var main = Directory.CreateDirectory(Path.Combine(temp.Path, "main")).FullName;
        var made = await harness.GitClient.RunAsync(main, ["init", "--quiet", "--ref-format=reftable", "-b", "main", "."], cancellationToken: Token);

        Assert.SkipUnless(made.Succeeded, $"this git keeps no refs in a reftable: {made.FailureMessage}");

        await harness.RunGitAsync(main, ["config", "user.email", "test@example.com"], Token);
        await harness.RunGitAsync(main, ["config", "user.name", "Test"], Token);
        await harness.RunGitAsync(main, ["commit", "--quiet", "--allow-empty", "-m", "base"], Token);
        var linkedTree = Path.Combine(temp.Path, "linked");
        await harness.RunGitAsync(main, ["worktree", "add", "--quiet", linkedTree, "-b", "linked"], Token);
        var git = Path.Combine(main, ".git");
        var config = new HarnessConfig();
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), harness.GitClient, harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        var replaced = (await harness.RunGitAsync(main, ["rev-parse", "HEAD"], Token)).StandardOutput.Trim();

        using var legs = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, main, linkedTree), main, Token);
        await harness.RunGitAsync(main, ["commit", "--quiet", "--allow-empty", "-m", "in its place"], Token);
        await harness.RunGitAsync(main, ["replace", replaced, "HEAD"], Token);

        Assert.DoesNotContain(legs.Profile!.Writes, write => write.Writable && (IsolationProfile.Covers(git, write.Path) && !IsolationProfile.Covers(Path.Combine(git, "worktrees"), write.Path)));
        Assert.DoesNotContain(legs.Profile.Writes, write => write.Path == Path.Combine(git, "reftable") || write.Path == Path.Combine(git, "refs") || write.Path == Path.Combine(git, "objects"));
        Assert.Null(await legs.AfterwardAsync(Token));
    }

    /// <summary>
    /// An isolation is never made without the one reader of the hidden places: none it could make for itself reads the slot,
    /// whose Claude Code directory it would then leave reached.
    /// </summary>
    [Fact]
    public void AnIsolation_IsNeverMadeWithoutTheReaderOfTheHiddenPlaces()
    {
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());

        var refused = Assert.Throws<ArgumentNullException>(() => new AgentIsolation(
            new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())),
            Substitute.For<IGitClient>(),
            files,
            new HostPlatform(),
            WindowsDouble.Disks(),
            hidden: null!));

        Assert.Equal("hidden", refused.ParamName);
    }

    /// <summary>
    /// The Claude Code directories an agent's launch and the tool's executions of its work are kept from are one list:
    /// Claude Code's own default in the home, the tool's own, and the one the slot holds for the claude-code client's
    /// logins - each hidden from a leg's work, beside the directory the mirrors' locks are kept in, which no work may
    /// open. The launch reads them, and the tool's own directory, through its isolation's one reader, with the environment
    /// that reader carries, never this process's.
    /// </summary>
    [Fact]
    public async Task EveryClaudeCodeDirectory_IsHiddenFromALaunchAndAnExecutionAlike()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var dot = Directory.CreateDirectory(Path.Combine(home.Path, ".claude")).FullName;
        var own = Directory.CreateDirectory(Path.Combine(home.Path, "tool-claude")).FullName;
        var login = Directory.CreateDirectory(Path.Combine(home.Path, "another-login")).FullName;
        var slot = Path.Combine(kit.Main, ".harness-config", "workflows", ".env", "claude.env");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", ".env", "claude.env"), $"CLAUDE_CONFIG_DIR={login}\n");
        kit.Harness.FilePermissions.ProtectSecret(slot);
        var platform = new HomedPlatform(home.Path);
        var keys = new Core.Secrets.AgentKeyStore(kit.Harness.FileSystem, kit.Harness.FilePermissions, platform);
        string? Variable(string name) => name == "CLAUDE_CONFIG_DIR" ? own : null;
        var reader = new HiddenGroundReader(kit.Harness.FileSystem, platform, keys, Variable);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var isolation = new AgentIsolation(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, platform, WindowsDouble.Disks(), hidden: reader);

        using var legs = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);

        var hidden = await reader.OfAsync(config, kit.Main, Token);
        Assert.Equal([dot, own, login], hidden.ClaudeCodeDirectories);
        Assert.Empty(hidden.Unplaced);
        Assert.Equal([dot, own, login, GitWorkRecords.LocksIn(AccountRoot(home.Path))], legs.Profile!.Hidden.Where(place => !IsolationProfile.Covers(kit.Main, place.Path)).Select(place => place.Path));
        var launch = new ReasonLaunch(kit.Harness.FileSystem, keys, null, isolation);
        Assert.Equal(own, launch.ToolClaudeDirectory);
        Assert.Equal([dot, own, login], (await launch.HiddenAsync(config, new HarnessLayout(kit.Main, kit.Main), Token)).ClaudeCodeDirectories);
    }

    /// <summary>
    /// On Windows every Claude Code directory is made whole as a place the user keeps credentials in is, a directory as
    /// Claude Code reads it, a name joined after its last: the tool's own CLAUDE_CONFIG_DIR of 'C:\x\claude ' and the slot's
    /// 'C:\x\claude..', whose last names that join keeps and every reader handed them whole trims, are given as they are
    /// spelt, no reader able to tell them, each in words that name its variable or the slot's name - neither hidden, an
    /// execution of the agents' work refused over the first, and a launch's ground holding the slot's among the places the
    /// user keeps credentials in, which refuses the launch - while 'C:\x\claude.' is the directory 'C:\x\claude', as Claude
    /// Code reads it.
    /// </summary>
    [Fact]
    public async Task OnWindows_AClaudeCodeDirectoryWindowsReadsAsAnother_IsUnplaced_NamingItsVariableOrTheSlotsName()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows trims a name's dots and spaces.");

        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var slot = Path.Combine(kit.Main, ".harness-config", "workflows", ".env", "claude.env");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", ".env", "claude.env"), "CLAUDE_CONFIG_DIR=C:\\x\\claude..\n");
        kit.Harness.FilePermissions.ProtectSecret(slot);
        var platform = new HomedPlatform(home.Path);
        var keys = new Core.Secrets.AgentKeyStore(kit.Harness.FileSystem, kit.Harness.FilePermissions, platform);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var dot = Path.Combine(home.Path, ".claude");
        const string Own = @"C:\x\claude ";
        const string Slot = @"C:\x\claude..";
        const string OwnWhy = @"CLAUDE_CONFIG_DIR names 'C:\x\claude ', which Windows reads as another place wherever it is read whole, so Claude Code's login and settings there cannot be hidden";
        const string SlotWhy = @"the slot's CLAUDE_CONFIG_DIR names 'C:\x\claude..', which Windows reads as another place wherever it is read whole, so Claude Code's login and settings there cannot be hidden";
        const string Remedy = "set CLAUDE_CONFIG_DIR to a whole path on a drive or a share whose names Windows keeps as they are spelt before this tool starts, or unset it";
        const string SlotRemedy = "set the slot's CLAUDE_CONFIG_DIR to a whole path on a drive or a share whose names Windows keeps as they are spelt, or remove it from the slot";
        string? Variable(string name) => name == "CLAUDE_CONFIG_DIR" ? Own : null;
        var reader = new HiddenGroundReader(kit.Harness.FileSystem, platform, keys, Variable);
        var isolation = new AgentIsolation(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, platform, WindowsDouble.Disks(), hidden: reader);
        var launch = new ReasonLaunch(kit.Harness.FileSystem, keys, null, isolation);
        var placed = await new HiddenGroundReader(kit.Harness.FileSystem, platform, keys: null, name => name == "CLAUDE_CONFIG_DIR" ? @"C:\x\claude." : null).OfAsync(config, kit.Main, Token);

        using var legs = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);

        var hidden = await reader.OfAsync(config, kit.Main, Token);
        Assert.Equal([dot], hidden.ClaudeCodeDirectories);
        Assert.Equal([new UnplacedPlace(Own, OwnWhy, Remedy), new UnplacedPlace(Slot, SlotWhy, SlotRemedy)], hidden.Unplaced);
        Assert.Equal(
            (true, $"'step' is refused: {OwnWhy}, and under either mode of agentPolicy.isolation nothing the agents wrote is built, tested or run here; {Remedy}"),
            (legs.Refused, legs.Refusal("'step'")));
        var pulled = await Assert.ThrowsAsync<HarnessException>(() => isolation.HiddenAsync(config, kit.Main, Token));
        Assert.Equal(
            (HarnessExit.Refused, $"Nothing is read out of what isolated work wrote: {OwnWhy}, and no read may reach a place the isolation hides; {Remedy}."),
            (pulled.ExitCode, pulled.Message));
        Assert.Equal([new UnplacedPlace(Own, OwnWhy, Remedy), new UnplacedPlace(Slot, SlotWhy, SlotRemedy)], (await launch.HiddenAsync(config, layout, Token)).Unplaced);
        Assert.Equal([dot], (await launch.HiddenAsync(config, layout, Token)).ClaudeCodeDirectories);
        Assert.Equal([dot, @"C:\x\claude"], placed.ClaudeCodeDirectories);
        Assert.Empty(placed.Unplaced);
    }

    /// <summary>
    /// Claude Code's own directory in a home no reader can tell is read below the home, as the system the platform answers
    /// for reads it, whichever this machine is - and so is every place the user keeps credentials in there, both halves of
    /// the ground read alike: said as the home - the home's words and that system's remedy for the home, never a variable's -
    /// and kept apart among the places no reader can tell, never dropped nor hidden.
    /// </summary>
    [Theory]
    [InlineData(PlatformId.Windows, "move the account's profile folder to a whole path on a drive or a share whose names Windows keeps as they are spelt")]
    [InlineData(PlatformId.Linux, "set HOME to a whole path before this tool starts, or unset it so the account's home is read")]
    public async Task TheHomesClaudeCodeDirectory_InAHomeNoReaderCanTell_IsSaidAsTheHome(PlatformId system, string remedy)
    {
        var reader = new HiddenGroundReader(new HarnessFactory().FileSystem, new HomedPlatform("home", current: system), keys: null, _ => null);

        // Joined below the home as that system joins a name, whichever this machine is.
        var separator = system == PlatformId.Windows ? '\\' : '/';
        var spelt = $"home{separator}.claude";
        var ssh = $"home{separator}.ssh";

        var ground = await reader.OfAsync(new HarnessConfig(), "main", Token);

        Assert.Equal(
            new UnplacedPlace(spelt, "the home is 'home', which is no whole path, read from wherever each program reading it starts, so Claude Code's login and settings there cannot be hidden", remedy),
            Assert.Single(ground.Unplaced, place => place.Spelt == spelt));
        Assert.Equal(
            new UnplacedPlace(ssh, "the home is 'home', which is no whole path, read from wherever each program reading it starts, so ssh's keys there cannot be hidden", remedy),
            Assert.Single(ground.Unplaced, place => place.Spelt == ssh));
        Assert.Empty(ground.ClaudeCodeDirectories);
    }

    /// <summary>
    /// A Claude Code directory spelt in another letter case than another is one place on Windows alone, read and hidden once;
    /// on macOS and Linux both are read and both hidden, for a case-sensitive volume, or a Linux directory, holds them as
    /// two, and taking them for one would leave one of them open to the agents' work.
    /// </summary>
    [Theory]
    [InlineData(PlatformId.Windows, 1)]
    [InlineData(PlatformId.MacOs, 2)]
    [InlineData(PlatformId.Linux, 2)]
    public async Task AClaudeCodeDirectorySpeltInAnotherCase_IsOneOnWindowsAlone_ReadAndHiddenAlike(PlatformId system, int kept)
    {
        Assert.SkipUnless((system == PlatformId.Windows) == OperatingSystem.IsWindows(), "A path of this machine is a whole path only to a system of its own family: Windows reads none from '/' whole, Linux and macOS none from a drive.");

        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var dot = Directory.CreateDirectory(Path.Combine(home.Path, ".claude")).FullName;
        var other = Path.Combine(home.Path, ".CLAUDE");
        Directory.CreateDirectory(other);
        var platform = new HomedPlatform(home.Path, current: system);
        var reader = new HiddenGroundReader(kit.Harness.FileSystem, platform, keys: null, name => name == "CLAUDE_CONFIG_DIR" ? other : null);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var isolation = new AgentIsolation(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, platform, WindowsDouble.Disks(), hidden: reader);

        using var legs = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);

        var each = new[] { dot, other }.Take(kept).ToList();
        Assert.Equal(each, (await reader.OfAsync(config, kit.Main, Token)).ClaudeCodeDirectories);
        Assert.Equal(each, legs.Profile!.Hidden.Select(place => place.Path).Where(path => string.Equals(Path.GetFileName(path), ".claude", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// The Claude Code directories are held once by the rule of the system the platform answers for, whatever machine reads
    /// them: one spelt in another letter case than the home's is that very place on Windows, read once, and another on Linux
    /// and macOS, read as two. None of them needs to be there.
    /// </summary>
    [Theory]
    [InlineData(PlatformId.Windows, @"C:\Users\u", @"C:\Users\u\.CLAUDE", new[] { @"C:\Users\u\.claude" })]
    [InlineData(PlatformId.Linux, "/home/u", "/home/u/.CLAUDE", new[] { "/home/u/.claude", "/home/u/.CLAUDE" })]
    [InlineData(PlatformId.MacOs, "/Users/u", "/Users/u/.CLAUDE", new[] { "/Users/u/.claude", "/Users/u/.CLAUDE" })]
    public async Task AClaudeCodeDirectorySpeltInAnotherCase_IsReadOnceByThePlatformsRule_OnAnyMachine(PlatformId system, string home, string other, string[] read)
    {
        var reader = new HiddenGroundReader(new PhysicalFileSystem(FilePermissionsFactory.Create()), new HomedPlatform(home, current: system), keys: null, name => name == "CLAUDE_CONFIG_DIR" ? other : null);

        Assert.Equal(read, (await reader.OfAsync(new HarnessConfig(), home, Token)).ClaudeCodeDirectories);
    }

    /// <summary>
    /// A Claude Code directory whose value is no whole path - the tool's own CLAUDE_CONFIG_DIR, the slot's - is one no reader
    /// can tell, each program reading it reading it from wherever it starts, a launch's from its own directory: it is given
    /// as it is spelt, in words that name its variable or the slot's name, never hidden, and an execution of the agents' work
    /// is refused over it under either mode; a launch's decision says the same why and its remedy, and no notice.
    /// </summary>
    [Fact]
    public async Task AClaudeCodeDirectoryThatIsNoWholePath_IsUnplaced_NamingItsVariableOrTheSlotsName()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var slot = Path.Combine(kit.Main, ".harness-config", "workflows", ".env", "claude.env");
        OrchestrationKit.Write(kit.Main, Path.Combine(".harness-config", "workflows", ".env", "claude.env"), "CLAUDE_CONFIG_DIR=claude-login\n");
        kit.Harness.FilePermissions.ProtectSecret(slot);
        var platform = new HomedPlatform(home.Path);
        var keys = new Core.Secrets.AgentKeyStore(kit.Harness.FileSystem, kit.Harness.FilePermissions, platform);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        const string OwnWhy = "CLAUDE_CONFIG_DIR names 'tool-claude', which is no whole path, read from wherever each program reading it starts, so Claude Code's login and settings there cannot be hidden";
        const string SlotWhy = "the slot's CLAUDE_CONFIG_DIR names 'claude-login', which is no whole path, read from wherever each program reading it starts, so Claude Code's login and settings there cannot be hidden";
        var whole = OperatingSystem.IsWindows() ? "a whole path on a drive or a share whose names Windows keeps as they are spelt" : "a whole path";
        var remedy = $"set CLAUDE_CONFIG_DIR to {whole} before this tool starts, or unset it";
        var slotRemedy = $"set the slot's CLAUDE_CONFIG_DIR to {whole}, or remove it from the slot";
        string? Variable(string name) => name == "CLAUDE_CONFIG_DIR" ? "tool-claude" : null;
        var reader = new HiddenGroundReader(kit.Harness.FileSystem, platform, keys, Variable);
        var isolation = new AgentIsolation(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, platform, WindowsDouble.Disks(), hidden: reader);

        using var legs = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);

        var hidden = await reader.OfAsync(config, kit.Main, Token);
        var layout = new HarnessLayout(kit.Main, kit.Main);

        using var launched = await isolation.ForLaunchAsync(config, SideTaskPolicy.Ground(layout, config, hidden), kit.Main, SideTaskLayout.Of(layout, "one").Directory, Token);

        Assert.Equal([Path.Combine(home.Path, ".claude")], hidden.ClaudeCodeDirectories);
        Assert.Equal([new UnplacedPlace("tool-claude", OwnWhy, remedy), new UnplacedPlace("claude-login", SlotWhy, slotRemedy)], hidden.Unplaced);
        Assert.Equal(
            (true, $"'step' is refused: {OwnWhy}, and under either mode of agentPolicy.isolation nothing the agents wrote is built, tested or run here; {remedy}"),
            (legs.Refused, legs.Refusal("'step'")));
        Assert.Equal((true, OwnWhy, remedy, (string?)null), (launched.Mechanism is null, launched.Record.None, launched.Remedy, launched.Notice));
        var pulled = await Assert.ThrowsAsync<HarnessException>(() => isolation.HiddenAsync(config, kit.Main, Token));
        Assert.Equal(
            (HarnessExit.Refused, $"Nothing is read out of what isolated work wrote: {OwnWhy}, and no read may reach a place the isolation hides; {remedy}."),
            (pulled.ExitCode, pulled.Message));
    }

    /// <summary>
    /// The places an agent's ground keeps each action from, as their one owner reads them, keep each placed one in its list
    /// - a Claude Code directory as its whole path, a place the user keeps credentials in whole with what stays read - and
    /// every one no reader can tell apart, the user's credentials' first, then the Claude Code directories': the first of
    /// them refuses every one who asks; a ground whose every place is placed refuses none.
    /// </summary>
    [Fact]
    public void TheHiddenGround_KeepsEveryPlaceNoReaderCanTellApart_TheUsersCredentialsFirst()
    {
        var claude = new HiddenPlace("/home/dev/.claude", Directory: true);
        var ssh = new HiddenPlace("/home/dev/.ssh", Directory: true) { Readable = ["/home/dev/.ssh/known_hosts"] };
        var own = new UnplacedPlace("tool-claude", "CLAUDE_CONFIG_DIR names 'tool-claude'", "set CLAUDE_CONFIG_DIR to a whole path before this tool starts, or unset it");
        var gnupg = new UnplacedPlace("gnupg", "GNUPGHOME names 'gnupg'", "set GNUPGHOME to a whole path before this tool starts, or unset it");

        var ground = HiddenGround.Of([claude, own], [ssh, gnupg]);

        Assert.Equal(["/home/dev/.claude"], ground.ClaudeCodeDirectories);
        Assert.Equal([ssh], ground.CredentialPlaces);
        Assert.Equal([gnupg, own], ground.Unplaced);
        Assert.Same(gnupg, ground.Refusing);
        Assert.Same(own, HiddenGround.Of([claude, own], [ssh]).Refusing);
        Assert.Null(HiddenGround.Of([claude], [ssh]).Refusing);
        Assert.Null(HiddenGround.None.Refusing);
    }

    /// <summary>
    /// What the isolation hides is never built from a ground holding a place no reader can tell: that place would be left
    /// out of it, so the one builder of the list refuses, naming why, rather than drop it.
    /// </summary>
    [Fact]
    public void WhatTheIsolationHides_IsNeverBuiltFromAGroundHoldingAPlaceNoReaderCanTell()
    {
        var ground = HiddenGround.Of([], [new UnplacedPlace("gnupg", "GNUPGHOME names 'gnupg'", "set GNUPGHOME to a whole path before this tool starts, or unset it")]);

        var refusal = Assert.Throws<InvalidOperationException>(() => IsolationHidden.Places([], ground));

        Assert.Equal("A ground holding a place no reader can tell was asked for what it hides: GNUPGHOME names 'gnupg'.", refusal.Message);
    }

    /// <summary>
    /// Every package manager's store a build fills is moved into the isolation's own - pnpm's, Yarn 2 and later's, Bun's
    /// and pub's among npm's, Yarn 1's, pip's and the rest, and NuGet's locks beside its packages - and the README names each as the code declares it.
    /// </summary>
    [Fact]
    public void EveryStoreABuildFills_IsDeclared_AndTheReadmeNamesEach()
    {
        var declared = IsolationCaches.Declared.Select(cache => cache.Variable).ToList();
        var readme = Prose.Document("README.md");

        Assert.Superset(new HashSet<string> { "npm_config_store_dir", "YARN_GLOBAL_FOLDER", "BUN_INSTALL_CACHE_DIR", "PUB_CACHE", "npm_config_cache", "YARN_CACHE_FOLDER", "NUGET_PACKAGES", "NUGET_SCRATCH" }, declared.ToHashSet());
        Assert.All(declared, variable => Assert.Contains($"`{variable}`", readme, StringComparison.Ordinal));
    }

    /// <summary>
    /// On Linux, where <c>XDG_CACHE_HOME</c> places Playwright's browsers and the isolation moves it, the browsers the user
    /// installed are read where they are; not where the variable names others already, nor where there are none, nor on
    /// another system, whose Playwright keeps them where nothing is moved.
    /// </summary>
    [Fact]
    public void PlaywrightsBrowsers_AreReadWhereTheUserInstalledThem_OnLinux()
    {
        var home = Path.GetFullPath("/h");
        var xdg = Path.GetFullPath("/x");
        var browsers = Path.Combine(home, ".cache", "ms-playwright");
        bool There(string path) => path == browsers || path == Path.Combine(xdg, "ms-playwright");

        Assert.Equal([new KeyValuePair<string, string>(IsolationCaches.PlaywrightBrowsersVariable, browsers)], IsolationCaches.Installed(home, PlatformId.Linux, _ => null, There));
        Assert.Equal([new KeyValuePair<string, string>(IsolationCaches.PlaywrightBrowsersVariable, Path.Combine(xdg, "ms-playwright"))], IsolationCaches.Installed(home, PlatformId.Linux, name => name == "XDG_CACHE_HOME" ? xdg : null, There));
        Assert.Empty(IsolationCaches.Installed(home, PlatformId.Linux, name => name == IsolationCaches.PlaywrightBrowsersVariable ? "/elsewhere" : null, There));
        Assert.Empty(IsolationCaches.Installed(home, PlatformId.Linux, _ => null, _ => false));
        Assert.Empty(IsolationCaches.Installed(home, PlatformId.MacOs, _ => null, There));
    }

    /// <summary>
    /// A leg's work on Linux is told where the Playwright browsers the user installed are, under the home the platform
    /// answers: a directory of this machine's, read as Linux reads a home.
    /// </summary>
    [Fact]
    public async Task OnLinux_ALegsWork_IsToldWhereThePlaywrightBrowsersTheUserInstalledAre()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux reads a home from / alone, and every directory of this machine's is spelt from a drive, which it reads as no whole path.");

        using var temp = new TempDirectory();
        using var user = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var installed = Directory.CreateDirectory(Path.Combine(user.Path, ".cache", "ms-playwright")).FullName;
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, HostDoubles.Platform(PlatformId.Linux, home: user.Path), _ => null);

        using var legs = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);

        Assert.Equal(new KeyValuePair<string, string>(IsolationCaches.PlaywrightBrowsersVariable, installed), legs.Profile!.Environment[^1]);
    }

    /// <summary>
    /// A file git's configuration includes that is not there, inside a place the agent writes, has the launch started
    /// under neither mode - a command could make it and every git started outside would read it - saying which and the remedy; one
    /// outside every written place is none of its concern.
    /// </summary>
    [Fact]
    public async Task AnIncludedFileNotThere_WhereTheAgentWrites_StartsNoLaunchUnderEitherMode()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var ground = SideTaskPolicy.Ground(layout, config, HiddenGround.None);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        await kit.Harness.RunGitAsync(kit.Main, ["config", "include.path", "~/not-there.config"], Token);
        await kit.Harness.RunGitAsync(kit.Main, ["config", "includeIf.onbranch:elsewhere.path", "../shared.config"], Token);
        var target = Path.Combine(kit.Main, "shared.config");

        using var isolated = await isolation.ForLaunchAsync(config, ground, kit.Main, SideTaskLayout.Of(layout, "one").Directory, Token);

        Assert.Equal(
            (true, $"git's configuration includes '{target}', which is not there, inside a place the agent writes: a command could make it, and every git started outside would read it", $"make '{target}' - an empty file includes nothing - or take its include out of git's configuration"),
            (isolated.EveryMode, isolated.Without, isolated.Remedy));
        Assert.False(File.Exists(target));
    }

    /// <summary>
    /// The files git's configuration names to include, whether the condition holds or not: <c>~/</c> in the home, a relative
    /// path against the directory of the file that names it, a whole path as it is; one under another's home, under git's
    /// own install, or named relatively by no file, none.
    /// </summary>
    [Fact]
    public void IncludeTargets_AreEveryIncludesFile_AsGitResolvesIt()
    {
        var tree = Path.GetFullPath("/r");
        var home = Path.GetFullPath("/h");
        var whole = Path.GetFullPath("/etc/extra.config");
        var answered = string.Join('\0', [
            "file:.git/config", "include.path\nshared.config",
            "file:.git/config", "includeif.onbranch:main.path\n../team.config",
            "file:" + Path.Combine(home, ".gitconfig"), "include.path\n~/work.config",
            "file:" + Path.Combine(home, ".gitconfig"), "includeif.gitdir:~/src/.path\n" + whole,
            "file:.git/config", "core.hookspath\n.husky",
            "file:.git/config", "include.path\n~other/x.config",
            "file:.git/config", "include.path\n%(prefix)/etc/x.config",
            "command line:", "include.path\nrelative.config",
            string.Empty,
        ]);

        Assert.Equal(
            [Path.Combine(tree, ".git", "shared.config"), Path.Combine(tree, "team.config"), Path.Combine(home, "work.config"), whole],
            AgentIsolation.IncludeTargets(answered, tree, home));
    }

    /// <summary>
    /// A tree spelt in another letter case than git names its top is that top where the system takes one case for another,
    /// by the one rule of whether two paths are one place (<see cref="PathCase.Compared"/>) - the pins' and the
    /// mirrors' - so its git directories are its own, as a launch whose ground names it so writes them.
    /// </summary>
    [Fact]
    public async Task ATreeSpeltInAnotherCase_IsItsRepositorysTop_WhereTheSystemTakesOneCaseForAnother()
    {
        Assert.SkipUnless(PathCase.Compared == StringComparison.OrdinalIgnoreCase, "Only a system that takes one letter case for another holds one place spelt in two cases.");

        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var harness = new HarnessFactory();
        var main = Directory.CreateDirectory(temp.Combine("main")).FullName;
        await harness.InitializeGitRepositoryAsync(main, Token);
        var respelt = temp.Combine("MAIN");
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), harness.GitClient, harness.FileSystem, new HomedPlatform(home.Path), _ => null);

        var places = await isolation.GitPlacesAsync([respelt], Token);

        Assert.Null(places.Unread);
        Assert.Equal([respelt], places.Directories.Select(directory => directory.Tree));
    }

    /// <summary>
    /// On Linux, which tells two spellings of a name apart letter by letter, a tree spelt in another letter case than the
    /// main checkout is another tree, by the one rule of whether two paths are one place (<see cref="PathCase.Compared"/>):
    /// an execution's ground keeps both trees and both places it writes, and seals the tool's state under each - a place
    /// of it spelt as a written place in another case among it - and a worktrees root configured as a slot spelt in another
    /// case is a place of the state beside that slot.
    /// </summary>
    [Fact]
    public void ATreeSpeltInAnotherCase_IsAnotherTree_ItsStateSealed_WhereTheSystemTellsTheCasesApart()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux tells two spellings of a name apart letter by letter.");

        var config = new HarnessConfig();
        IReadOnlyList<string> underBoth =
        [
            .. HarnessLayout.StatePathsUnder("/src/app", WorktreeSettings.DefaultRoot),
            .. HarnessLayout.StatePathsUnder("/src/App", WorktreeSettings.DefaultRoot),
        ];

        var hooks = ExecutionGrounds.OfHooks(config, "/src/app", "/src/App", sshAgent: false);
        var leg = ExecutionGrounds.OfLeg(config, "/src/app", "/src/app", "/src/App", ["/src/app", "/src/app/.M"]);

        Assert.Equal(["/src/app", "/src/App"], hooks.Trees);
        Assert.Equal(["/src/App"], hooks.WritableRoots);
        Assert.Equal(underBoth, hooks.StateDirectories);
        Assert.Equal(["/src/app", "/src/App"], leg.Trees);
        Assert.Equal(["/src/App", "/src/app", "/src/app/.M"], leg.WritableRoots);
        Assert.Equal(underBoth, leg.StateDirectories);
        Assert.Equal(
            (true, true),
            (HarnessLayout.StatePathsUnder("/src/app", ".M").Contains("/src/app/.M"), HarnessLayout.StatePathsUnder("/src/app", ".M").Contains("/src/app/.m")));
    }

    /// <summary>
    /// A tree that is a directory below its repository's top - a leg's copy inside an agent's repository - is answered by
    /// git from the top, where git moves before it reads: the repository's own configuration and what it includes
    /// relatively are named there, never below the directory asked about.
    /// </summary>
    [Fact]
    public async Task GitsPlaces_OfADirectoryBelowItsRepositorysTop_AreNamedFromTheTop()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var below = Directory.CreateDirectory(Path.Combine(kit.Main, "below", "deeper")).FullName;
        await kit.Harness.RunGitAsync(kit.Main, ["config", "include.path", "shared.config"], Token);
        await File.WriteAllTextAsync(Path.Combine(kit.Main, ".git", "shared.config"), string.Empty, Token);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);

        var places = await isolation.GitPlacesAsync([below], Token);

        Assert.Null(places.Unread);
        Assert.Contains(new IsolatedPath(Path.Combine(kit.Main, ".git", "config"), Directory: false), places.Places);
        Assert.DoesNotContain(places.Places, place => IsolationProfile.Covers(below, place.Path));
        Assert.Contains(Path.Combine(kit.Main, ".git", "shared.config"), places.Includes);
        Assert.DoesNotContain(places.Includes, target => IsolationProfile.Covers(below, target));
        Assert.Empty(places.Directories);
    }

    /// <summary>
    /// What every configuration a git of a submodule or of a linked worktree reads includes is named, as what the tree's
    /// own git reads includes is - though no git asked over the tree reads them: a submodule's own, one whose name has a
    /// slash in it, one nested in another, a submodule's linked worktree's and the repository's linked worktree's
    /// <c>config.worktree</c>; an include whose condition does not hold followed in turn, a relative one against the file
    /// that names it. Read by the tool itself; nothing of a git directory walked but its submodules and worktrees, so a
    /// configuration among its objects, which no git reads, names nothing.
    /// </summary>
    [Fact]
    public async Task TheIncludesOfEveryConfigurationASubmodulesOrAWorktreesGitReads_AreNamed_AsTheTreesOwnAre()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var git = Path.Combine(kit.Main, ".git");
        await kit.Harness.RunGitAsync(kit.Main, ["worktree", "add", "--quiet", Path.Combine(temp.Path, "linked"), "-b", "linked"], Token);
        var whole = Path.Combine(temp.Path, "whole.inc");
        Module(Path.Combine(git, "modules", "m"), "[include]\n\tpath = m.inc\n");
        await File.WriteAllTextAsync(Path.Combine(git, "modules", "m", "m.inc"), "[includeIf \"gitdir:/nowhere/\"]\n\tpath = chained.inc\n", Token);
        Module(Path.Combine(git, "modules", "a", "b"), $"[include]\n\tpath = {whole.Replace('\\', '/')}\n");
        Module(Path.Combine(git, "modules", "m", "modules", "n"), "[include]\n\tpath = n.inc\n");
        Directory.CreateDirectory(Path.Combine(git, "modules", "m", "worktrees", "w"));
        await File.WriteAllTextAsync(Path.Combine(git, "modules", "m", "worktrees", "w", "config.worktree"), "[include]\n\tpath = w.inc\n", Token);
        await File.WriteAllTextAsync(Path.Combine(git, "worktrees", "linked", "config.worktree"), "[include]\n\tpath = linked.inc\n", Token);
        Module(Path.Combine(git, "modules", "m", "objects", "fake"), "[include]\n\tpath = never.inc\n");
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        string[] named =
        [
            whole,
            Path.Combine(git, "modules", "m", "m.inc"),
            Path.Combine(git, "modules", "m", "chained.inc"),
            Path.Combine(git, "modules", "m", "modules", "n", "n.inc"),
            Path.Combine(git, "modules", "m", "worktrees", "w", "w.inc"),
            Path.Combine(git, "worktrees", "linked", "linked.inc"),
        ];

        var places = await isolation.GitPlacesAsync([kit.Main], Token);

        Assert.Null(places.Unread);
        Assert.Equal(
            named.Order(StringComparer.Ordinal),
            places.Includes.Where(target => target == whole || target.StartsWith(git + Path.DirectorySeparatorChar, StringComparison.Ordinal)).Order(StringComparer.Ordinal));

        static void Module(string directory, string configuration)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "HEAD"), "ref: refs/heads/main\n");
            File.WriteAllText(Path.Combine(directory, "config"), configuration);
        }
    }

    /// <summary>
    /// A submodule's configuration that is no UTF-8 - which git reads all the same - and includes nothing names nothing to
    /// hold; one that names a file to include, by bytes the tool cannot name a file by as git finds it, keeps the launch
    /// from any isolation, naming it, why, and the remedy: what it includes could not be told, so could not be held from
    /// the work.
    /// </summary>
    [Fact]
    public async Task ASubmodulesConfigurationTheToolCannotReadAsGitDoes_IsRefused_NamingIt()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var plain = Directory.CreateDirectory(Path.Combine(kit.Main, ".git", "modules", "plain")).FullName;
        await File.WriteAllTextAsync(Path.Combine(plain, "HEAD"), "ref: refs/heads/main\n", Token);
        await File.WriteAllBytesAsync(Path.Combine(plain, "config"), [.. "[user]\n\tname = "u8, 0xE9, (byte)'\n'], Token);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);

        Assert.Null((await isolation.GitPlacesAsync([kit.Main], Token)).Unread);

        var module = Directory.CreateDirectory(Path.Combine(kit.Main, ".git", "modules", "m")).FullName;
        var configuration = Path.Combine(module, "config");
        await File.WriteAllTextAsync(Path.Combine(module, "HEAD"), "ref: refs/heads/main\n", Token);
        await File.WriteAllBytesAsync(configuration, [.. "[include]\n\tpath = a.inc\n[core]\n\tx = "u8, 0xFF, (byte)'\n'], Token);

        var places = await isolation.GitPlacesAsync([kit.Main], Token);

        Assert.Equal(
            $"'{configuration}', a configuration git reads or one it includes, is none the tool reads as git does (it is not UTF-8: the byte at offset 36 (0xFF) "
                + "does not form a UTF-8 character, and names a file to include, which the tool cannot name as git finds it): what it includes could not be "
                + "held from the work",
            places.Unread);
        Assert.Equal($"make '{configuration}' a regular file git reads, in UTF-8, or take out what names it", places.Remedy);
    }

    /// <summary>
    /// A submodule's configuration the work made a pipe is refused unopened - counted by the witness
    /// (<see cref="TestLinks.Witnessed(string)"/>), never a time - naming it: neither the tool's read nor any git it hands
    /// the name to waits on it.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ASubmodulesConfigurationThatIsAPipe_IsRefusedUnopened_NamingIt()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "An open of a pipe waits for ever on Linux and macOS alone.");

        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var module = Directory.CreateDirectory(Path.Combine(kit.Main, ".git", "modules", "m")).FullName;
        var configuration = Path.Combine(module, "config");
        await File.WriteAllTextAsync(Path.Combine(module, "HEAD"), "ref: refs/heads/main\n", Token);
        var witness = TestLinks.Witnessed(configuration);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);

        var places = await isolation.GitPlacesAsync([kit.Main], Token);

        Assert.Equal(0, witness.Release());
        Assert.Equal(
            $"'{configuration}', a configuration git reads or one it includes, is none the tool reads as git does ('{configuration}' is a pipe, which is no "
                + "file to read): what it includes could not be held from the work",
            places.Unread);
    }

    /// <summary>
    /// A link inside a place the agent writes, on the way to a guarded place, is no reason to run without the isolation: the
    /// launch is started under neither mode - a command could put another in its place, leading the tool elsewhere - saying
    /// which, where it leads and the remedy.
    /// </summary>
    [Fact]
    public async Task ALinkWhereTheAgentWritesOnTheWayToAGuardedPlace_StartsNoLaunchUnderEitherMode()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var elsewhere = Directory.CreateDirectory(Path.Combine(temp.Path, "elsewhere")).FullName;
        var linked = Path.Combine(kit.Main, HarnessLayout.SideTasksDirectoryName);
        Directory.Delete(linked, recursive: true);
        TestLinks.DirectoryLink(linked, elsewhere);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);

        using var isolated = await isolation.ForLaunchAsync(config, SideTaskPolicy.Ground(layout, config, HiddenGround.None), kit.Main, SideTaskLayout.Of(layout, "one").Directory, Token);

        Assert.Equal(
            (true, true, $"'{linked}' is a link inside a place the agent writes, on the way to '{linked}', and leads to '{kit.Harness.FileSystem.ResolveLinks(linked)}': a command could replace it with one leading elsewhere", $"take the link '{linked}' away, putting what it leads to in its place, or move it out of what the step writes"),
            (isolated.Mechanism is null, isolated.EveryMode, isolated.Record.None, isolated.Remedy));
        Assert.False(Directory.Exists(Path.Combine(IsolationRoot(home.Path), IsolationCaches.TempDirectory)), "a launch keeps no temporary directory under the isolation's own");
    }

    /// <summary>
    /// A root the work writes beneath a tree of the agents' is held as it is spelt: a link there, or on its way, refuses the
    /// execution under either mode, naming it and what to do, and one put there once the profile was made starts nothing. One
    /// beneath the main checkout alone, whose links are the person's, is written where it leads. Red where a root is taken where
    /// a link leads it (AgentIsolation.LedAway).
    /// </summary>
    [Theory]
    [InlineData(AgentIsolationMode.Required)]
    [InlineData(AgentIsolationMode.Preferred)]
    public async Task ARootBeneathTheAgentsTreeThatALinkLeadsAway_IsRefusedByName_UnderEitherMode(string mode)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var tree = await kit.CreateAgentAsync("a1");
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { Isolation = mode } };
        var elsewhere = Directory.CreateDirectory(Path.Combine(temp.Path, "elsewhere", "deep")).Parent!.FullName;
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        Task<ExecutionIsolation> Of(params string[] roots) => isolation.ForExecutionAsync(config, ExecutionGrounds.OfProgram(config, kit.Main, tree, roots), kit.Main, Token);

        var root = Path.Combine(tree, "made");
        Directory.CreateDirectory(root);
        using var before = await Of(root);
        Assert.Equal(("program", 0), (before.ForProcess!.Command("program", []).Program, before.ForProcess.Command("program", []).Arguments.Count));

        Directory.Delete(root);
        TestLinks.DirectoryLink(root, elsewhere);
        var why = $"'{root}' is a link where the agents' work writes inside '{tree}', and what a link there leads to is not theirs to write";
        var remedy = $"take the link '{root}' away, or put a directory in its place";
        Assert.Contains($"{why}; {remedy}", Assert.Throws<ProgramStartException>(() => before.ForProcess.Command("program", [])).Message, StringComparison.Ordinal);

        using var led = await Of(root);
        Assert.Equal((true, why, remedy), (led.Refused, led.Without, led.Remedy));

        using var below = await Of(Path.Combine(root, "deep"));
        Assert.Equal((true, $"'{root}' is a link on the way to '{Path.Combine(root, "deep")}', which the agents' work writes inside '{tree}', and what a link there leads to is not theirs to write"), (below.Refused, below.Without));

        var persons = Path.Combine(kit.Main, "persons");
        TestLinks.DirectoryLink(persons, elsewhere);
        using var main = await Of(persons);
        Assert.False(main.Refused);
        Assert.True(main.Profile!.Writable(kit.Harness.FileSystem.ResolveLinks(elsewhere)));
    }

    /// <summary>
    /// The tree the work writes is looked at as each command line is made: a link at it starts nothing, naming it, while a volume mounted there, told as a link too and
    /// leading nowhere else, is the tree itself. Red where the tree is never looked at, and where a mounted volume is taken for a link that leads away.
    /// </summary>
    /// <param name="mounted">Whether a volume is mounted there.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALinkAtTheTreeItself_StartsNothing_AndAVolumeMountedThereDoes(bool mounted)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var tree = await kit.CreateAgentAsync("a1");
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { Isolation = AgentIsolationMode.Preferred } };
        var files = new MountedOn(kit.Harness.FileSystem, kit.Harness.FileSystem.ResolveLinks(tree));
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, files, new HomedPlatform(home.Path), _ => null);
        using var held = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfProgram(config, kit.Main, tree, [tree]), kit.Main, Token);

        if (mounted)
        {
            files.Mounted = true;
            Assert.Equal("program", held.ForProcess!.Command("program", []).Program);
            return;
        }

        var moved = Path.Combine(temp.Path, "moved");
        Directory.Move(tree, moved);
        TestLinks.DirectoryLink(tree, moved);

        Assert.Contains("is a link where the agents' work writes, and what a link there leads to is not theirs to write", Assert.Throws<ProgramStartException>(() => held.ForProcess!.Command("program", [])).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A tree the machine would not look at starts nothing either, and is said as that, with the machine's own words: never as a link, which nobody saw.
    /// </summary>
    [Fact]
    public async Task ATreeThatCannotBeLookedAt_StartsNothing_AndIsCalledNoLink()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var tree = await kit.CreateAgentAsync("a1");
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { Isolation = AgentIsolationMode.Preferred } };
        var place = kit.Harness.FileSystem.ResolveLinks(tree);
        var files = new MountedOn(kit.Harness.FileSystem, place);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, files, new HomedPlatform(home.Path), _ => null);
        using var held = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfProgram(config, kit.Main, tree, [tree]), kit.Main, Token);

        files.Unread = "the disk gave an error.";
        var said = Assert.Throws<ProgramStartException>(() => held.ForProcess!.Command("program", [])).Message;

        Assert.Contains($"whether '{place}', which the agents' work writes, is a link that leads elsewhere cannot be told: the disk gave an error; put right what keeps it from being looked at", said, StringComparison.Ordinal);
        Assert.DoesNotContain("take the link", said, StringComparison.Ordinal);
    }

    /// <summary>The machine's files, a volume mounted on one folder of them once it is said so: told as a link, and its own real place; or that folder not to be looked at.</summary>
    private sealed class MountedOn(IFileSystem inner, string folder) : PassThroughFileSystem(inner)
    {
        public bool Mounted { get; set; }

        /// <summary>What the machine says as it is asked of the folder; null where it answers.</summary>
        public string? Unread { get; set; }

        public override bool IsLink(string path) => path == folder && Unread is { } why ? throw new IOException(why) : (Mounted && path == folder) || base.IsLink(path);
    }

    /// <summary>
    /// What an agent's program can leave in its tree never takes the isolation away from what runs there next, under preferred
    /// as under required: a directory named reftable in its git directory is none git keeps its refs in, and one named as a
    /// guarded place in another case is another entry, so both run isolated; a link on the way to a guarded place, which a
    /// person's repository may track, and a git directory git does not read refuse it, naming them. Red where any of them is
    /// taken for a lack of the machine's (IsolationLack).
    /// </summary>
    [Theory]
    [InlineData(AgentIsolationMode.Required)]
    [InlineData(AgentIsolationMode.Preferred)]
    public async Task WhatAnAgentLeavesInItsTree_NeverTakesTheIsolationAway(string mode)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var tree = await kit.CreateAgentAsync("a1");
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { Isolation = mode } };
        var isolation = IsolationOver.Environment(
            new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism("test", "1.0", holdsEveryCase: !OperatingSystem.IsLinux()) { HoldsAnAbsentFile = false })), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        Task<ExecutionIsolation> Next() => isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, tree), kit.Main, Token);

        using (var first = await Next())
        {
            Assert.NotNull(first.ForProcess);
        }

        Directory.CreateDirectory(Path.Combine(tree, ".git", "reftable"));

        if (OperatingSystem.IsLinux())
        {
            Directory.CreateDirectory(Path.Combine(tree, HarnessLayout.DirectoryName.ToUpperInvariant()));
        }

        using (var second = await Next())
        {
            Assert.True(second.ForProcess is not null, second.Without);
        }

        // One the repository tracks, or a person made: the work itself cannot put it there, for what is guarded is held.
        var guarded = Path.Combine(tree, HarnessLayout.DirectoryName);
        var elsewhere = Path.Combine(temp.Path, "elsewhere");
        Directory.Move(guarded, elsewhere);
        TestLinks.DirectoryLink(guarded, elsewhere);

        using (var linked = await Next())
        {
            Assert.Equal((true, true), (linked.Refused, linked.EveryMode));
            Assert.StartsWith($"'{guarded}' is a link inside a place the agent writes, on the way to '", linked.Without, StringComparison.Ordinal);
            Assert.Contains($"and leads to '{kit.Harness.FileSystem.ResolveLinks(elsewhere)}'", linked.Without, StringComparison.Ordinal);
        }

        TestLinks.RemoveDirectoryLink(guarded);
        Directory.Move(elsewhere, guarded);

        // Hooks kept in a folder of the repository by a link: git's own setting does the same with none.
        var hooks = Path.Combine(tree, ".git", "hooks");
        Directory.Delete(hooks, recursive: true);
        TestLinks.DirectoryLink(hooks, Directory.CreateDirectory(Path.Combine(tree, "tools")).FullName);

        using (var hooked = await Next())
        {
            Assert.True(hooked.Refused);
            Assert.EndsWith($"; git config core.hooksPath '{kit.Harness.FileSystem.ResolveLinks(hooks)}' runs the same hooks with no link", hooked.Remedy, StringComparison.Ordinal);
        }

        TestLinks.RemoveDirectoryLink(hooks);
        File.Delete(Path.Combine(tree, ".git", "HEAD"));

        using var broken = await Next();
        Assert.Equal((true, true), (broken.Refused, broken.EveryMode));
        Assert.Contains($"'{tree}'", broken.Without, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every cause that leaves work with no isolation, on its side: the machine's, for which preferred lets it run without, or a
    /// tree's, for which no mode does. Read from the source, in the order each is found, so a new one is put here on purpose.
    /// </summary>
    [Fact]
    public void EveryCauseThatLeavesNoIsolation_IsTheMachinesOrATrees()
    {
        var causes = System.Text.RegularExpressions.Regex.Matches(Prose.Document("src", "DssHarness.Core", "Agents", "Isolation", "AgentIsolation.cs"), @"IsolationLack\.(Machine|Tree), (?!null)([^;]{0,46})")
            .Select(cause => $"{cause.Groups[1].Value}: {cause.Groups[2].Value.Trim()}");

        Assert.Equal(
            [
                "Tree: $\"git could not say what the configuration of",
                "Machine: $\"git makes no {work.Name} inside {mechanism.N",
                "Machine: noShell.Unavailable, noShell.Remedy)",
                "Machine: $\"git makes no {work.Name} inside {mechanism.N",
                "Machine: availability.Unavailable, availability.Remedy)",
                "Machine: unserved.Unavailable, unserved.Remedy) with {",
                "Machine: $\"the isolation's caches have nowhere to be ke",
                "Machine: $\"the isolation's caches would be kept in '{ro",
                "Machine: AccountUnnamed, AccountUnnamedRemedy)",
                "Machine: unlisted, listing)",
                "Tree: unreadBefore, \"look at what keeps git from lis",
                "Machine: untrusted, trusted)",
                "Tree: $\"'{pointer}' leads git to another repository'",
                "Tree: $\"git could not say where '{tree}' keeps its o",
                "Tree: PlatformPaths.Untold($\"git answered '{line}' f",
                "Tree: $\"git answered '{line}' for where '{tree}' kee",
                "Tree: $\"git could not list the worktrees of '{tree}'",
                "Tree: untold.Untold(tree, \"its .git file, which says",
                "Tree: fault, $\"look at what is in '{worktrees}', and",
                "Tree: $\"the records of the linked worktrees of '{tre",
                "Tree: distrust, $\"end the command that works without",
                "Tree: $\"the git directories of the submodules and wo",
                "Tree: $\"git could not say which configuration files",
                "Tree: PlatformPaths.Untold($\"git answered '{origin}'",
                "Tree: $\"'{target}', a configuration git reads or one",
                "Tree: $\"'{pointer}' is there, and the repository kee",
                "Machine: $\"'{pointer}' cannot be held, for the reposito",
                "Machine: $\"'{credential.Path}' is hidden as a place the",
                "Tree: $\"git's configuration includes '{target}', whi",
                "Tree: $\"'{link}' is a link inside a place the agent",
                "Machine: $\"{(link is null ? $\"'{path}'\" : $\"'{link}' le",
                "Machine: gitRefused, $\"set {GitCount} and the pairs it",
                "Machine: said, $\"this is a fault of this tool's: report",
            ],
            causes);
    }

    /// <summary>
    /// The place a root beneath a tree is written at is its own path below that tree, whatever a look that followed it met: a
    /// link that stood there at that look alone gives the work nothing it leads to. Red where the root is given as following it
    /// led; and the git directory of the main checkout that look met is written by no root either (AgentIsolation.DecidedAsync).
    /// </summary>
    [Fact]
    public async Task ARootBeneathTheAgentsTree_IsGivenByItsOwnPath_NeverByWhereALookFollowedIt()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var tree = await kit.CreateAgentAsync("a1");
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var root = Directory.CreateDirectory(Path.Combine(tree, "made")).FullName;
        var files = new LinkOnceFollowed(kit.Harness.FileSystem, root, kit.Main);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, files, new HomedPlatform(home.Path), _ => null);

        using var held = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfProgram(config, kit.Main, tree, [root]), kit.Main, Token);

        var main = kit.Harness.FileSystem.ResolveLinks(kit.Main);
        Assert.Equal((false, false, true), (held.Profile!.Writable(Path.Combine(main, "x")), held.Profile.Writable(Path.Combine(main, ".git", "x")), held.Profile.Writable(Path.Combine(kit.Harness.FileSystem.ResolveLinks(tree), "made", "x"))));
    }

    /// <summary>The real file system, on which <paramref name="place"/> leads to <paramref name="to"/> wherever it is followed, and is a directory wherever it is looked at as itself.</summary>
    private sealed class LinkOnceFollowed(IFileSystem inner, string place, string to) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path) => base.ResolveLinks(path == place ? to : path);
    }

    /// <summary>
    /// A guarded place on a file system that finds a name in any case keeps the launch from any isolation where the
    /// mechanism holds the one spelling a rule is made at, saying where and the remedy; one that holds every spelling is
    /// given its profile.
    /// </summary>
    [Fact]
    public async Task AGuardedPlaceOnAFileSystemThatIgnoresCase_LeavesTheLaunchWithNoIsolation_UnlessTheMechanismHoldsEveryCase()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var folding = new FoldingFileSystem(kit.Harness.FileSystem);

        AgentIsolation IsolationFor(bool holdsEveryCase)
            => IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism("test", "1.0", holdsEveryCase))), kit.Harness.GitClient, folding, new HomedPlatform(home.Path), _ => null);

        using var one = await IsolationFor(holdsEveryCase: false).ForLaunchAsync(config, SideTaskPolicy.Ground(layout, config, HiddenGround.None), kit.Main, SideTaskLayout.Of(layout, "one").Directory, Token);
        using var every = await IsolationFor(holdsEveryCase: true).ForLaunchAsync(config, SideTaskPolicy.Ground(layout, config, HiddenGround.None), kit.Main, SideTaskLayout.Of(layout, "one").Directory, Token);

        Assert.Null(one.Mechanism);
        Assert.Matches("^'.+' stands on a file system that ignores letter case, where test's rules hold the one spelling they are made at$", one.Record.None);
        Assert.Equal("keep the trees and every guarded place on a file system that tells letter case apart - WSL's own, not a Windows drive under /mnt", one.Remedy);
        Assert.NotNull(every.ForClaudeCode);
    }

    /// <summary>
    /// Under required, a hidden place a link leads onto a drive of the Windows machine, in a WSL distribution whose rules hold
    /// one spelling - ~/.aws, as Docker Desktop makes it - is held by each mount that reaches it made anew without it: the
    /// drive's, down the way to it, every other name there read, a link made again as a link; and that of a folder of the
    /// drive; another drive's left as it is. It is said once, naming the link. A Claude Code launch's own process is given the
    /// same. Red where such a home was refused.
    /// </summary>
    [Fact]
    public async Task AHiddenPlaceALinkLeadsOntoAWindowsDrive_IsLeftOutOfEveryMountThatReachesIt_AndSaid()
    {
        // Nor macOS: its own disk ignores letter case, so the test's repository, not the hidden place, is what is refused there.
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux runs in a WSL distribution.");

        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        using var mnt = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var root = kit.Harness.FileSystem.FinalPathAt(mnt.Path);
        var (drive, folder, other) = (Path.Combine(root, "c"), Path.Combine(root, "users"), Path.Combine(root, "d"));
        var aws = Path.Combine(drive, "Users", "u", ".aws");

        foreach (var directory in new[] { aws, Path.Combine(drive, "Users", "u", "sdk"), Path.Combine(drive, "tools"), Path.Combine(folder, "u", ".aws"), Path.Combine(other, "work") })
        {
            Directory.CreateDirectory(directory);
        }

        TestLinks.DirectoryLink(Path.Combine(drive, "Documents and Settings"), Path.Combine(drive, "Users"));
        TestLinks.DirectoryLink(home.Combine(".aws"), aws);

        // That machine tells its letters, so the other drive is known to open nothing hidden, and nothing is said of it.
        var files = new WindowsDrive(kit.Harness.FileSystem, drive, folder, other);
        var windowsUser = WindowsUser(files, profile: null);
        var isolation = OnADrive(files, home, windowsUser: windowsUser);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        using var isolated = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);
        var profile = Assert.IsType<ProcessIsolation>(isolated.ForProcess).Profile;

        Assert.Equal([drive, folder], profile.Hollowed.Select(mount => mount.Point));
        Assert.Equal(
            [
                new(Path.Combine(drive, "Documents and Settings"), HollowedAs.Link, Path.Combine(drive, "Users")),
                new(Path.Combine(drive, "Users"), HollowedAs.Way, null),
                new(Path.Combine(drive, "Users", "u"), HollowedAs.Way, null),
                new(Path.Combine(drive, "Users", "u", "sdk"), HollowedAs.Read, null),
                new(Path.Combine(drive, "tools"), HollowedAs.Read, null),
            ],
            profile.Hollowed[0].Entries.OrderBy(entry => entry.Path, StringComparer.Ordinal));
        Assert.Equal([new(Path.Combine(folder, "u"), HollowedAs.Way, null)], profile.Hollowed[1].Entries);
        Assert.Equal([aws, Path.Combine(folder, "u", ".aws")], profile.Hidden.Select(place => place.Path).Where(place => IsolationProfile.Covers(root, place)));
        Assert.Equal(
            [$"'{home.Combine(".aws")}' leads to '{aws}', on a Windows drive, which finds a name in any case: the agents' work reads the drive without it, under no name of it"],
            isolated.HiddenOnADrive);

        var layout = new HarnessLayout(kit.Main, kit.Main);
        var hidden = HiddenGround.Of([], UserCredentials.Of(config, home.Path, new HostPlatform().Current, _ => null, new SystemKept(null)));
        var ground = SideTaskPolicy.Ground(layout, config, hidden with { WindowsUser = await windowsUser.OfAsync(config, Token) });
        using var launch = await isolation.ForLaunchAsync(config, ground, kit.Main, SideTaskLayout.Of(layout, "one").Directory, Token);

        Assert.Equal([drive, folder], Assert.IsType<ProcessIsolation>(launch.ForClaudeCode).Profile.Hollowed.Select(mount => mount.Point));
        Assert.Equal(isolated.HiddenOnADrive, launch.HiddenOnADrive);
    }

    /// <summary>
    /// A hidden place on a drive of the Windows machine that cannot be held as surely, or whose drive the work writes, leaves
    /// the execution with no isolation, naming the link and where it leads: a place the work writes is on the drive; the table
    /// of mounts could not be read, or does not say what one mounts; the place is on a disk of another kind; it is named there
    /// itself, with no link; and under preferred, whose work goes on as before, saying it runs with none.
    /// </summary>
    /// <param name="why">What keeps it from being held.</param>
    [Theory]
    [InlineData("written there")]
    [InlineData("unread")]
    [InlineData("unsaid")]
    [InlineData("another disk")]
    [InlineData("named there")]
    [InlineData("preferred")]
    public async Task AHiddenPlaceOnAWindowsDriveThatCannotBeLeftOut_LeavesTheExecutionWithNoIsolation_NamingTheLink(string why)
    {
        // Nor macOS: its own disk ignores letter case, so the test's repository, not the hidden place, is what is refused there.
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux runs in a WSL distribution.");

        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        using var mnt = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var drive = Path.Combine(kit.Harness.FileSystem.FinalPathAt(mnt.Path), "c");
        var aws = Directory.CreateDirectory(Path.Combine(drive, ".aws")).FullName;
        var made = Directory.CreateDirectory(Path.Combine(drive, "made")).FullName;
        File.WriteAllText(Path.Combine(aws, "credentials"), "secret");
        TestLinks.DirectoryLink(home.Combine(".aws"), aws);
        var files = new WindowsDrive(kit.Harness.FileSystem, drive)
        {
            Table = why switch
            {
                "unread" => _ => throw new UnauthorizedAccessException("Access to the path is denied."),
                "unsaid" => table => table + "70 25 0:70 / /mnt/x rw,noatime - virtiofs drvfsX rw\n",
                "another disk" => _ => $"25 1 8:32 / / rw,relatime - ext4 /dev/sdc rw\n50 25 8:48 / {drive} rw - vfat /dev/sdb1 rw\n",
                _ => table => table,
            },
        };
        var isolation = OnADrive(files, home, name => why == "named there" && name == "AWS_SHARED_CREDENTIALS_FILE" ? Path.Combine(aws, "credentials") : null);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new() { Isolation = why == "preferred" ? AgentIsolationMode.Preferred : AgentIsolationMode.Required } };
        var ground = ExecutionGrounds.OfLegs(config, kit.Main, kit.Main);

        using var isolated = await isolation.ForExecutionAsync(config, why == "written there" ? ground with { WritableRoots = [.. ground.WritableRoots, made] } : ground, kit.Main, Token);

        Assert.Null(isolated.ForProcess);
        Assert.Equal(
            ($"'{home.Combine(".aws")}' leads to '{aws}', which stands on a file system that ignores letter case, where test's rules hold the one spelling they are made at",
                "keep the trees and every guarded place on a file system that tells letter case apart - WSL's own, not a Windows drive under /mnt"),
            (isolated.Without, isolated.Remedy));
        Assert.Empty(isolated.HiddenOnADrive);
        Assert.Equal(why != "preferred", isolated.Refused);
        Assert.Equal(why == "preferred", isolated.Notice is not null);
    }

    /// <summary>
    /// In a WSL distribution whose home has no link onto the Windows machine's drive, what that machine's user keeps
    /// credentials in is hidden from the agents' work all the same, under either mode, by the drive's mount made anew
    /// without it - ssh's known_hosts and config read again - beside a place of this user's a link leads there, where one
    /// does; and nothing is said of it. Red where only a place a link leads to was hidden, and where preferred hid none.
    /// </summary>
    /// <param name="mode">The mode.</param>
    /// <param name="linked">Whether this user's ~/.azure is a link onto the drive.</param>
    [Theory]
    [InlineData(AgentIsolationMode.Required, false)]
    [InlineData(AgentIsolationMode.Preferred, false)]
    [InlineData(AgentIsolationMode.Required, true)]
    public async Task WhatTheWindowsMachinesUserKeepsCredentialsIn_IsHiddenUnderEitherMode_WithNoLinkToIt(string mode, bool linked)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux runs in a WSL distribution.");

        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        using var mnt = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var drive = Path.Combine(kit.Harness.FileSystem.FinalPathAt(mnt.Path), "c");
        var user = Path.Combine(drive, "Users", "u");
        string[] there = [.. new[] { ".aws", ".azure", ".claude", ".ssh", Path.Combine("AppData", "Roaming", "gcloud") }.Select(name => Path.Combine(user, name))];

        foreach (var directory in there.Append(Path.Combine(user, "sdk")))
        {
            Directory.CreateDirectory(directory);
        }

        if (linked)
        {
            TestLinks.DirectoryLink(home.Combine(".azure"), there[1]);
        }

        var files = new WindowsDrive(kit.Harness.FileSystem, drive);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new() { Isolation = mode } };
        using var isolated = await OnADrive(files, home, windowsUser: WindowsUser(files, @"C:\Users\u")).ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);
        var profile = Assert.IsType<ProcessIsolation>(isolated.ForProcess).Profile;
        var entries = Assert.Single(profile.Hollowed).Entries.Select(entry => (Path.GetRelativePath(user, entry.Path), entry.As)).ToList();

        Assert.Equal(there.Order(StringComparer.Ordinal), profile.Hidden.Select(place => place.Path).Where(place => IsolationProfile.Covers(drive, place)).Order(StringComparer.Ordinal));
        Assert.Contains(("sdk", HollowedAs.Read), entries);
        Assert.Contains((Path.Combine("AppData", "Roaming"), HollowedAs.Way), entries);
        Assert.DoesNotContain(entries, entry => entry.Item1.StartsWith(".", StringComparison.Ordinal) && !entry.Item1.StartsWith("..", StringComparison.Ordinal) && entry.Item1 != ".");
        Assert.Equal([Path.Combine(there[3], "known_hosts"), Path.Combine(there[3], "config")], profile.Reopened.Where(file => IsolationProfile.Covers(drive, file)));
        Assert.Equal((linked ? 1 : 0, null), (isolated.HiddenOnADrive.Count, isolated.Record.Readable));
    }

    /// <summary>
    /// A hidden place whose link leads to where nothing is - ~/.aws as Docker Desktop leaves it once its target is gone - fails
    /// no work and refuses none, under either mode: no rule is laid where nothing is, for bubblewrap starts nothing over one;
    /// on the Windows machine's drive what comes to be there is not there inside, or said to be read where the work writes on that drive, and
    /// elsewhere it is said, naming the link. Red where File.Exists, which is true of such a link, had a rule laid at where it leads.
    /// </summary>
    /// <param name="where">Where the link leads.</param>
    /// <param name="mode">The mode.</param>
    [Theory]
    [InlineData("the drive", AgentIsolationMode.Required)]
    [InlineData("the drive", AgentIsolationMode.Preferred)]
    [InlineData("the drive, written", AgentIsolationMode.Required)]
    [InlineData("a drive nothing hidden is on", AgentIsolationMode.Required)]
    [InlineData("a drive nothing hidden is on", AgentIsolationMode.Preferred)]
    [InlineData("the home", AgentIsolationMode.Required)]
    [InlineData("the home", AgentIsolationMode.Preferred)]
    [InlineData("round on the drive", AgentIsolationMode.Required)]
    public async Task AHiddenPlaceALinkLeadsToWhereNothingIs_FailsNoWork_AndIsHiddenOrSaid(string where, string mode)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux runs in a WSL distribution.");

        using var on = await OnWindowsFiles.PrepareAsync(@"C:\", @"D:\");
        var beside = on.File(0, "Users", "v", "doc");
        var led = where == "the home" ? on.Home.Combine("gone", "aws") : where == "a drive nothing hidden is on" ? Path.Combine(on.Points[1], "gone") : Path.Combine(on.Points[0], "Users", "v", "gone");
        var link = on.Home.Combine(".aws");
        File.CreateSymbolicLink(link, led);

        if (where == "round on the drive")
        {
            File.CreateSymbolicLink(led, led);
        }

        using var isolated = await on.IsolatedAsync(mode, writable: where == "the drive, written" ? Path.GetDirectoryName(on.File(0, "made", "file")) : null);
        var profile = Assert.IsType<ProcessIsolation>(isolated.ForProcess).Profile;

        Assert.DoesNotContain(profile.Hidden, place => place.Path == led);
        Assert.DoesNotContain(led, new Bubblewrap("bwrap", "0.8.0", []).Command(profile, "program", []).Arguments);

        // This test's home is in the system's temporary directory, which the child sees its own in the place of.
        if (where != "the home")
        {
            Assert.Equal(where == "the drive, written" ? "read" : "none", on.Inside(isolated, Path.Combine(led, "credentials")));
        }

        Assert.Equal("read", on.Inside(isolated, beside));
        Assert.Null(isolated.Notice);

        // The one place on a drive has it made anew too, so nothing that comes to be there is there inside: nothing to say.
        if (where is "the drive" or "a drive nothing hidden is on")
        {
            Assert.Empty(isolated.HiddenOnADrive);
        }
        else if (where == "round on the drive")
        {
            Assert.Equal(
                $"the links at '{link}' lead back to '{led}', so nothing is read through them, and the agents' work can read what comes to be there while it runs: where a link put right will lead cannot be told",
                Assert.Single(isolated.HiddenOnADrive));
        }
        else
        {
            Assert.StartsWith($"nothing is at '{led}', where '{link}' leads, and the agents' work can read what comes to be there while {(where == "the home" ? "a command of it runs" : "it runs")}: ", Assert.Single(isolated.HiddenOnADrive), StringComparison.Ordinal);
            Assert.Equal(isolated.HiddenOnADrive, isolated.Record.Readable);
        }
    }

    /// <summary>
    /// What the Windows machine's user keeps credentials in that cannot be hidden - the work writes on that drive, a mount
    /// does not say what it mounts, or the drive holds more names than the mechanism's command line takes - leaves the work
    /// isolated as it was, under either mode, and is said as it starts and in its record, naming what stays readable and why.
    /// </summary>
    /// <param name="why">What keeps it from being hidden.</param>
    /// <param name="mode">The mode.</param>
    [Theory]
    [InlineData("written there", AgentIsolationMode.Required)]
    [InlineData("written there", AgentIsolationMode.Preferred)]
    [InlineData("unsaid", AgentIsolationMode.Required)]
    [InlineData("too many", AgentIsolationMode.Required)]
    [InlineData("one full folder", AgentIsolationMode.Required)]
    [InlineData("one full folder", AgentIsolationMode.Preferred)]
    public async Task WhatTheWindowsMachinesUserKeepsCredentialsIn_ThatCannotBeHidden_IsSaid_AndTheWorkIsIsolatedAsBefore(string why, string mode)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux runs in a WSL distribution.");

        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        using var mnt = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var drive = Path.Combine(kit.Harness.FileSystem.FinalPathAt(mnt.Path), "c");
        var aws = Directory.CreateDirectory(Path.Combine(drive, "Users", "u", ".aws")).FullName;
        var made = Directory.CreateDirectory(Path.Combine(drive, "made")).FullName;
        var files = new WindowsDrive(kit.Harness.FileSystem, drive)
        {
            Table = table => why == "unsaid" ? table + "70 25 0:70 / /mnt/x rw,noatime - virtiofs drvfsX rw\n" : table,
        };
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new() { Isolation = mode } };
        var ground = ExecutionGrounds.OfLegs(config, kit.Main, kit.Main);
        var isolation = OnADrive(files, home, windowsUser: WindowsUser(files, @"C:\Users\u"), mostArguments: why switch
        {
            "too many" => -1,
            "one full folder" => 2000,
            _ => null,
        });

        for (var at = 0; why == "one full folder" && at < 700; at++)
        {
            File.WriteAllText(Path.Combine(drive, "Users", "u", $"n{at}"), string.Empty);
        }

        using var isolated = await isolation.ForExecutionAsync(config, why == "written there" ? ground with { WritableRoots = [.. ground.WritableRoots, made] } : ground, kit.Main, Token);

        // A mount that does not say what it mounts gives up itself alone: what the drive's opens is hidden all the same.
        Assert.Equal(why is "unsaid" or "one full folder" ? [drive] : [], Assert.IsType<ProcessIsolation>(isolated.ForProcess).Profile.Hollowed.Select(mount => mount.Point));
        Assert.Null(isolated.Notice);
        Assert.StartsWith(
            why switch
            {
                "unsaid" => "the agents' work may read more of what the Windows machine's user keeps credentials in than what is hidden from it: '/mnt/x' mounts",
                "written there" => $"the agents' work can read what the Windows machine's user keeps credentials in at '{aws}' by another spelling of a name on its way: the work writes '{made}', on a mount that reaches them",
                "one full folder" => $"the agents' work can read what the Windows machine's user keeps credentials in at '{aws}' by another spelling of a name on its way: '{Path.GetDirectoryName(aws)}' holds more names than test takes on one command line",
                _ => $"the agents' work can read what the Windows machine's user keeps credentials in at '{aws}' by another spelling of a name on its way: '{drive}' holds more names than test takes on one command line",
            },
            Assert.Single(isolated.HiddenOnADrive),
            StringComparison.Ordinal);

        // In the record too, which a commit's and a push's step answers with and nothing else of theirs says it.
        Assert.Equal(isolated.HiddenOnADrive, isolated.Record.Readable);
        Assert.Equal(isolated.HiddenOnADrive[0], isolated.Record.ToOutput()["readable"]![0]!.GetValue<string>());
    }

    /// <summary>
    /// A hidden place whose link leads to where nothing is, or back to itself, is hidden by no rule of a mechanism that finds
    /// nothing there to lie on, refuses no work, under either mode, and is said, naming the link and where it leads - on every
    /// system. Red where links that lead round were a place whose spellings cannot be told, which every launch is refused for.
    /// </summary>
    /// <param name="round">Whether it leads back to itself.</param>
    /// <param name="mode">The mode.</param>
    [Theory]
    [InlineData(false, AgentIsolationMode.Required)]
    [InlineData(false, AgentIsolationMode.Preferred)]
    [InlineData(true, AgentIsolationMode.Required)]
    [InlineData(true, AgentIsolationMode.Preferred)]
    public async Task AHiddenPlaceWhoseLinkOpensNothing_IsSaid_AndTheWorkIsIsolated(bool round, string mode)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var at = kit.Harness.FileSystem.FinalPathAt(home.Path);
        // ssh's and GnuPG's directories have hidden places inside them, whose way leads through the link too.
        var link = Path.Combine(at, round ? ".gnupg" : ".aws");
        string[] places = round ? [Path.Combine(link, "private-keys-v1.d"), Path.Combine(link, "secring.gpg")] : [link];
        var led = round ? Path.Combine(at, "back") : Path.Combine(at, "gone", "aws");

        TestLinks.OrSkip(() =>
        {
            Directory.CreateSymbolicLink(link, led);

            if (round)
            {
                Directory.CreateSymbolicLink(led, link);
            }
        });

        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new() { Isolation = mode } };
        var isolation = IsolationOver.Environment(
            new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism("test", "1.0") { HoldsAnAbsentFile = false })),
            new HarnessFactory().GitClient,
            kit.Harness.FileSystem,
            new HomedPlatform(at),
            _ => null);
        using var isolated = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);

        Assert.Null(isolated.Notice);
        Assert.DoesNotContain(Assert.IsType<ProcessIsolation>(isolated.ForProcess).Profile.Hidden, place => place.Path == led || place.Path == link);
        Assert.Equal(
            places.Select(place => round ? $"the links at '{place}' lead back to '{link}', so nothing is read through them, and the agents' work can read what comes to be there while it runs: where a link put right will lead cannot be told"
                : $"nothing is at '{led}', where '{link}' leads, and the agents' work can read what comes to be there while a command of it runs: test holds no path that is not there").Order(StringComparer.Ordinal),
            isolated.HiddenOnADrive.Order(StringComparer.Ordinal));
        Assert.Equal(isolated.HiddenOnADrive, isolated.Record.Readable);

        if (!round)
        {
            // Hidden from the next command on, once it is there.
            Directory.CreateDirectory(led);
            Assert.Contains($"--tmpfs {led} --remount-ro {led}", string.Join(' ', new ProcessIsolation(new Bubblewrap("bwrap", "0.8.0", []), isolated.Profile!).Command("program", []).Arguments), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A hidden place that is gone when a command line is made has no rule on it, and one that is another kind by then has that
    /// kind's, under a mechanism that holds no path that is not there; every other keeps its own. Red where bubblewrap was told to
    /// hide a file the user had removed since the work started, and where the look was the work's own, which finds no hidden
    /// place there, so none had a rule.
    /// </summary>
    [Fact]
    public async Task AHiddenPlaceGoneWhileTheWorkRuns_HasNoRuleOnTheNextCommandLine()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var at = kit.Harness.FileSystem.FinalPathAt(home.Path);
        var (npmrc, aws) = (Path.Combine(at, ".npmrc"), Path.Combine(at, ".aws"));
        await File.WriteAllTextAsync(npmrc, "token", Token);
        Directory.CreateDirectory(aws);

        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var isolation = IsolationOver.Environment(
            new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism("test", "1.0") { HoldsAnAbsentFile = false })),
            new HarnessFactory().GitClient,
            new IsolatedFiles(kit.Harness.FileSystem),
            new HomedPlatform(at),
            _ => null);
        using var isolated = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);

        // The tool starts what the work runs while it holds the work's own view, to which no hidden place is there.
        using var held = PhaseIsolation.Enter(isolated.ForProcess!, WindowsDouble.Disks());
        var profile = Assert.IsType<ProcessIsolation>(isolated.ForProcess).Profile;
        IReadOnlyList<string> Hidden()
            => new ProcessIsolation(new Bubblewrap("bwrap", "0.8.0", []), profile).Command("program", []).Arguments is var line
                ? [.. line.Where((argument, place) => (argument == npmrc && line[place - 1] == "/dev/null") || (argument == aws && line[place - 1] is "--tmpfs" or "/dev/null")).Select((argument, place) => argument)] : [];

        Assert.Equal([aws, npmrc], Hidden().Distinct().Order(StringComparer.Ordinal));

        // Every other hidden place that stands keeps its rule: the slots' secrets and the mirrors among them.
        var all = profile.Hidden.Where(place => Directory.Exists(place.Path) || File.Exists(place.Path)).Select(place => place.Path).ToList();
        var laid = new ProcessIsolation(new Bubblewrap("bwrap", "0.8.0", []), profile).Command("program", []).Arguments;

        Assert.True(all.Count > 3);
        Assert.All(all, place => Assert.Contains(place, laid));

        File.Delete(npmrc);
        Directory.Delete(aws);
        await File.WriteAllTextAsync(aws, "key", Token);

        Assert.Equal([aws], Hidden());

        // The one with no rule is said, with what that leaves read, and once there again has its rule again.
        var said = new List<string>();
        var bubblewrap = new ProcessIsolation(new Bubblewrap("bwrap", "0.8.0", []), profile) { Says = said.Add };

        _ = bubblewrap.Command("program", []);
        Assert.Equal($"nothing is at '{npmrc}' any more, and the agents' work can read what comes to be there while a command of it runs: test holds no path that is not there", Assert.Single(said));

        await File.WriteAllTextAsync(npmrc, "token", Token);
        said.Clear();
        _ = bubblewrap.Command("program", []);
        Assert.Equal([aws, npmrc], Hidden().Distinct().Order(StringComparer.Ordinal));
        Assert.Empty(said);
    }

    /// <summary>
    /// A hidden place where nothing was as the work began has a rule on the first command line made once something is there, and
    /// the tool reads nothing there for the work. Red where such a place had no rule for as long as the work ran.
    /// </summary>
    [Fact]
    public async Task AHiddenPlaceThatCameToBeWhileTheWorkRuns_HasItsRuleOnTheNextCommandLine()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var at = kit.Harness.FileSystem.FinalPathAt(home.Path);
        var npmrc = Path.Combine(at, ".npmrc");
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var files = new IsolatedFiles(kit.Harness.FileSystem);
        var isolation = IsolationOver.Environment(
            new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism("test", "1.0") { HoldsAnAbsentFile = false })),
            new HarnessFactory().GitClient,
            files,
            new HomedPlatform(at),
            _ => null);
        using var isolated = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);
        using var held = PhaseIsolation.Enter(isolated.ForProcess!, WindowsDouble.Disks());
        var said = new List<string>();
        var bubblewrap = new ProcessIsolation(new Bubblewrap("bwrap", "0.8.0", []), isolated.Profile!) { Says = said.Add };

        Assert.DoesNotContain(npmrc, bubblewrap.Command("program", []).Arguments);

        await File.WriteAllTextAsync(npmrc, "token", Token);

        Assert.Contains($"--ro-bind /dev/null {npmrc}", string.Join(' ', bubblewrap.Command("program", []).Arguments), StringComparison.Ordinal);
        Assert.False(files.FileExists(npmrc));
        Assert.Empty(said);
    }

    /// <summary>
    /// What a hidden place is on the next command line, once the user made it, removed it or put a link in its place: hidden where
    /// it leads by then, ssh's known_hosts and config read in a ~/.ssh made later; and where it cannot be told, that is said and
    /// never taken for nothing there, of a place that was not there as the work began too. Red where only where it led as the
    /// work began was hidden, where a ~/.ssh made later hid those two files, and where a look that failed was silence. What the tool
    /// reads for the work follows each command line, and a link to what holds the tree starts nothing, never hiding the tree. Red
    /// where the tool still read by its own path what no command could, and where every command found its tree empty.
    /// </summary>
    /// <param name="what">What happens to it.</param>
    [Theory]
    [InlineData("a link is put in its place")]
    [InlineData("its link leads elsewhere")]
    [InlineData("a link is made")]
    [InlineData("a link is made to what holds the tree")]
    [InlineData("ssh is made")]
    [InlineData("a link that cannot be followed is made")]
    [InlineData("what is made may not be looked at")]
    public async Task AHiddenPlaceThatChangesWhileTheWorkRuns_IsHiddenWhereItIsByThen_OrSaid(string what)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var at = kit.Harness.FileSystem.FinalPathAt(home.Path);
        var (aws, ssh, first, next) = (Path.Combine(at, ".aws"), Path.Combine(at, ".ssh"), Path.Combine(at, "first"), Path.Combine(at, "next"));
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(next);

        if (what == "a link is put in its place")
        {
            Directory.CreateDirectory(aws);
        }
        else if (what == "its link leads elsewhere")
        {
            TestLinks.DirectoryLink(aws, first);
        }

        var files = new Untellable(kit.Harness.FileSystem);
        var reading = new IsolatedFiles(files);
        await File.WriteAllTextAsync(Path.Combine(next, "id"), "secret", Token);
        var isolation = IsolationOver.Environment(
            new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism("test", "1.0") { HoldsAnAbsentFile = false })),
            new HarnessFactory().GitClient,
            reading,
            new HomedPlatform(at),
            _ => null);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        using var isolated = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);
        using var held = PhaseIsolation.Enter(isolated.ForProcess!, WindowsDouble.Disks());
        var said = new List<string>();
        var bubblewrap = new ProcessIsolation(new Bubblewrap("bwrap", "0.8.0", []), isolated.Profile!) { Says = said.Add };
        string Line() => string.Join(' ', bubblewrap.Command("program", []).Arguments);

        Assert.DoesNotContain(next, Line(), StringComparison.Ordinal);
        Assert.DoesNotContain(ssh, Line(), StringComparison.Ordinal);
        Assert.Empty(said);

        if (what == "ssh is made")
        {
            Directory.CreateDirectory(ssh);
            Assert.Contains($"--tmpfs {ssh} --ro-bind-try {Path.Combine(ssh, "known_hosts")} {Path.Combine(ssh, "known_hosts")} --ro-bind-try {Path.Combine(ssh, "config")}", Line(), StringComparison.Ordinal);
            Assert.Empty(said);
            return;
        }

        if (Directory.Exists(aws))
        {
            Directory.Delete(aws);
        }

        var tree = Path.GetDirectoryName(kit.Harness.FileSystem.ResolveLinks(kit.Main))!;
        TestLinks.DirectoryLink(aws, what == "a link is made to what holds the tree" ? tree : next);

        if (what == "a link is made to what holds the tree")
        {
            Assert.StartsWith($"the agents' work can read what is hidden at '{aws}': it leads to '{tree}' now, which holds '", Assert.Throws<ProgramStartException>(() => Line()).Message, StringComparison.Ordinal);
            return;
        }

        files.Unfollowed = what is "a link that cannot be followed is made" or "what is made may not be looked at" ? aws : null;
        files.Unlooked = what == "what is made may not be looked at" ? aws : null;

        if (files.Unfollowed is null)
        {
            Assert.True(reading.FileExists(Path.Combine(next, "id")));
            Assert.Contains($"--tmpfs {next} --remount-ro {next}", Line(), StringComparison.Ordinal);
            Assert.Empty(said);
            Assert.False(reading.FileExists(Path.Combine(next, "id")));

            Directory.Delete(aws);
            _ = Line();
            Assert.True(reading.FileExists(Path.Combine(next, "id")));
            return;
        }

        Assert.DoesNotContain(aws, Line(), StringComparison.Ordinal);
        Assert.StartsWith(files.Unlooked is not null ? $"whether anything is at '{aws}' now" : $"where '{aws}' leads now could not be told", Assert.Single(said), StringComparison.Ordinal);
    }

    /// <summary>The machine's file system, one link of which cannot be followed, and one name of which may not be looked at.</summary>
    private sealed class Untellable(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public string? Unfollowed { get; set; }

        public string? Unlooked { get; set; }

        public override string ResolveLinks(string path) => path == Unfollowed ? throw new IOException("the share does not answer") : base.ResolveLinks(path);

        public override PathKind KindOf(string path) => path == Unlooked ? throw new UnauthorizedAccessException("no") : base.KindOf(path);

        public override PathKind KindOf(string path, bool linkKind) => path == Unlooked ? throw new UnauthorizedAccessException("no") : base.KindOf(path, linkKind);
    }

    /// <summary>
    /// A place of this user's own that comes to be on a drive that finds a name in any case is never held by one spelling in
    /// silence: on a drive made anew for another place it is not there to the work, whose next command starts; one that ~/.aws
    /// is made a link to on another drive is hidden at its own spelling and said, or, where such a place must be held, the next
    /// command does not start. Red where the next command line had the one spelling's rule alone, and where a rule with no name to lie on stopped
    /// every later command.
    /// </summary>
    /// <param name="mode">The mode.</param>
    [Theory]
    [InlineData(AgentIsolationMode.Required)]
    [InlineData(AgentIsolationMode.Preferred)]
    public async Task AHiddenPlaceThatComesToBeOnAWindowsDrive_IsHeldByItsMount_OrSaid_OrStopsTheNextCommand(string mode)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux runs in a WSL distribution.");

        using var on = await OnWindowsFiles.PrepareAsync(@"C:\", @"D:\");
        _ = on.File(0, "Users", "u", ".ssh", "id");
        var keys = Path.Combine(on.Points[0], "keys");
        var other = Path.Combine(on.Points[1], "other");
        _ = on.File(1, "sdk", "sdk.h");

        using var isolated = await on.IsolatedAsync(mode, hiddenPlaces: [keys]);
        var said = new List<string>();
        var bubblewrap = new ProcessIsolation(new Bubblewrap("bwrap", "0.8.0", []), isolated.Profile!) { Says = said.Add };

        _ = on.File(0, "keys", "id");
        Assert.DoesNotContain(keys, bubblewrap.Command("program", []).Arguments);
        Assert.Empty(said);

        _ = on.File(1, "other", "credentials");
        File.CreateSymbolicLink(on.Home.Combine(".aws"), other);

        if (mode == AgentIsolationMode.Required)
        {
            Assert.Contains($"'{other}' by another spelling", Assert.Throws<ProgramStartException>(() => bubblewrap.Command("program", [])).Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains($"--tmpfs {other} --remount-ro {other}", string.Join(' ', bubblewrap.Command("program", []).Arguments), StringComparison.Ordinal);
            Assert.StartsWith($"the agents' work can read what is hidden at '{other}' by another spelling of a name on its way: it came to be there", Assert.Single(said), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A drive of the Windows machine mounted once more while the work runs opens what is hidden there by a path of its own, which
    /// the next command has hidden, and says. Red where the mounts were read as the work began alone, and that path was open in silence.
    /// </summary>
    [Fact]
    public async Task ADriveMountedWhileTheWorkRuns_OpensNoHiddenPlaceOnTheNextCommand()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux runs in a WSL distribution.");

        using var on = await OnWindowsFiles.PrepareAsync(@"C:\", @"D:\");
        _ = on.File(0, "Users", "u", ".ssh", "id");
        using var isolated = await on.IsolatedAsync(AgentIsolationMode.Required);
        var said = new List<string>();
        var bubblewrap = new ProcessIsolation(new Bubblewrap("bwrap", "0.8.0", []), isolated.Profile!) { Says = said.Add };

        _ = bubblewrap.Command("program", []);
        Assert.Empty(said);

        // The same files at a point more, as a mount of the drive has them.
        var more = on.Points[1] + "-more";
        var ssh = Path.Combine(more, "Users", "u", ".ssh");
        Directory.CreateDirectory(ssh);
        on.Files.Table = table => table + $"70 25 0:70 / {more} rw,noatime - 9p C:\\134 rw,aname=drvfs;path=C:\\\n";

        Assert.Contains($"--tmpfs {ssh}", string.Join(' ', bubblewrap.Command("program", []).Arguments), StringComparison.Ordinal);
        Assert.Contains(said, line => line.Contains($"at '{ssh}' too", StringComparison.Ordinal));
    }

    /// <summary>
    /// No hidden place falls between: one the mechanism lays no rule at is said as one the work can read, by its path, and where
    /// it is this user's own and must be held, the work has no isolation, as with any place that cannot be held. Red where a rule
    /// lost on the way to the command line was told by nobody.
    /// </summary>
    /// <param name="mode">Whether isolation is required.</param>
    /// <param name="late">Whether the rule is lost only once the work runs.</param>
    [Theory]
    [InlineData(AgentIsolationMode.Required, false)]
    [InlineData(AgentIsolationMode.Preferred, false)]
    [InlineData(AgentIsolationMode.Required, true)]
    [InlineData(AgentIsolationMode.Preferred, true)]
    public async Task AHiddenPlaceTheMechanismLaysNoRuleAt_IsSaid_AndRefusedWhereItMustBeHeld(string mode, bool late)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var aws = Path.Combine(kit.Harness.FileSystem.FinalPathAt(home.Path), ".aws");
        Directory.CreateDirectory(aws);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new() { Isolation = mode } };
        var loses = !late;
        var isolation = IsolationOver.Environment(
            new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism("test", "1.0") { Loses = place => loses && place == aws })),
            new HarnessFactory().GitClient,
            kit.Harness.FileSystem,
            new HomedPlatform(home.Path),
            _ => null);
        using var isolated = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);
        var said = $"the agents' work can read '{aws}', which is to be hidden from it: no rule of test's is at it";
        var told = new List<string>();
        isolated.Told = told.Add;
        loses = true;

        if (mode == AgentIsolationMode.Preferred)
        {
            _ = isolated.ForProcess!.Command("program", []);

            Assert.Equal(late ? [said] : [], told);
            Assert.Contains(said, isolated.Record.Readable!);
            Assert.Equal(!late, isolated.HiddenOnADrive.Contains(said));
        }
        else if (late)
        {
            Assert.Contains(said, Assert.Throws<ProgramStartException>(() => isolated.ForProcess!.Command("program", [])).Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Null(isolated.ForProcess);
            Assert.Contains(said, isolated.Notice ?? isolated.Without, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The Windows machine's temporary directory is empty to the work where a hidden place is in it, and that is said; where a
    /// directory of <c>PATH</c> is in it, it is read but for the place. Red where it was made anew name by name.
    /// </summary>
    /// <param name="onPath">Whether a directory of <c>PATH</c> is in it.</param>
    /// <param name="linked">Whether <c>PATH</c> names it by a link in the home.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AHiddenPlaceInTheWindowsMachinesTemporaryDirectory_LeavesItEmpty_UnlessAProgramIsFoundThere(bool onPath, bool linked)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux runs in a WSL distribution.");

        using var on = await OnWindowsFiles.PrepareAsync(@"C:\");
        var secret = on.File(0, "Users", "u", "AppData", "Local", "Temp", "keys", "id");
        var tool = on.File(0, "Users", "u", "AppData", "Local", "Temp", "bin", "tool");
        var temporary = Path.GetDirectoryName(Path.GetDirectoryName(tool))!;
        on.Variables = name => name == "PATH" && onPath ? $"/usr/bin:{(linked ? on.Home.Combine("bin") : Path.GetDirectoryName(tool))}" : null;

        if (linked)
        {
            TestLinks.DirectoryLink(on.Home.Combine("bin"), Path.GetDirectoryName(tool)!);
        }

        using var isolated = await on.IsolatedAsync(AgentIsolationMode.Required, [@"C:\Users\u\AppData\Local\Temp\keys"]);

        Assert.Equal(("none", onPath ? "read" : "none"), (on.Inside(isolated, secret), on.Inside(isolated, tool)));
        Assert.Equal(!onPath, isolated.HiddenOnADrive.Any(said => said.StartsWith($"'{temporary}' is empty to the agents' work, for a hidden place is in it", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A hidden place on the Windows machine's drive that its own rule holds - its name has no letters, or its directory tells
    /// letter case apart - stays hidden where the drive's mount is made anew for the Windows machine's user's places, by
    /// whatever names it: a link of this user's, or agentPolicy.hiddenPlaces. Red where the mount made anew bound it back.
    /// </summary>
    /// <param name="how">What names the place, and why its own rule holds it.</param>
    /// <param name="mode">The mode.</param>
    [Theory]
    [InlineData("a link to a name of digits", AgentIsolationMode.Required)]
    [InlineData("a link to a name of digits", AgentIsolationMode.Preferred)]
    [InlineData("hiddenPlaces", AgentIsolationMode.Required)]
    [InlineData("a directory that tells case apart", AgentIsolationMode.Preferred)]
    public async Task APlaceItsOwnRuleHidOnAWindowsDrive_StaysHidden_WhereTheDrivesMountIsMadeAnew(string how, string mode)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux runs in a WSL distribution.");

        using var on = await OnWindowsFiles.PrepareAsync(@"C:\");
        var keys = on.File(0, "keys", how == "a directory that tells case apart" ? "Kube" : "2024", "config");
        var place = Path.GetDirectoryName(keys)!;
        var secret = on.File(0, "Users", "u", ".ssh", "id_ed25519");
        var beside = on.File(0, "keys", "readme");
        on.Files.TellsCaseApart = Path.GetDirectoryName(place);

        if (how != "hiddenPlaces")
        {
            TestLinks.DirectoryLink(on.Home.Combine(".kube"), place);
        }

        using var isolated = await on.IsolatedAsync(mode, how == "hiddenPlaces" ? [place + "/"] : null);

        Assert.Equal(("none", "none", "read"), (on.Inside(isolated, keys), on.Inside(isolated, secret), on.Inside(isolated, beside)));
        Assert.DoesNotContain(isolated.HiddenOnADrive, said => said.Contains("each start takes longer", StringComparison.Ordinal));
    }

    /// <summary>
    /// Where a folder of hundreds of names is laid name by name for a hidden place in it, the start's line says how many, for
    /// which place, and what makes a start quick; its record of what is readable does not, for nothing more is. Red where a
    /// start took its minute unsaid.
    /// </summary>
    [Fact]
    public async Task AFolderOfHundredsOfNamesLaidForAHiddenPlace_IsSaidAsTheWorkStarts()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux runs in a WSL distribution.");

        using var on = await OnWindowsFiles.PrepareAsync(@"C:\");
        var aws = Path.GetDirectoryName(on.File(0, "Users", "u", ".aws", "credentials"))!;

        for (var at = 0; at < 400; at++)
        {
            on.File(0, "Users", "u", $"n{at}");
        }

        using var isolated = await on.IsolatedAsync(AgentIsolationMode.Required);

        Assert.Equal(
            $"'{Path.GetDirectoryName(aws)}' holds 401 names, and test lays each by itself to keep '{aws}' hidden, so each start takes longer: with no hidden place in it, or fewer names, a start is quick",
            Assert.Single(isolated.HiddenOnADrive));
        Assert.Null(isolated.Record.Readable);
    }

    /// <summary>
    /// What a mount of the Windows machine's files does not open of a hidden place is left as it is, though it ends as one
    /// does: an SDK's folder at a drive's root, a file at another drive's, and a mount inside the tree the work writes, which
    /// stays written. Red where a place was told by the end of its path.
    /// </summary>
    [Fact]
    public async Task WhatOnlyEndsAsAHiddenPlaceDoes_OnAWindowsDrive_IsReadAndWrittenAsBefore()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux runs in a WSL distribution.");

        using var on = await OnWindowsFiles.PrepareAsync(@"C:\", @"D:\", @"D:\work");
        string[] secrets = [on.File(0, "Users", "u", ".docker", "config.json"), on.File(0, "Users", "u", "AppData", "Roaming", "gcloud", "credentials.db")];
        string[] others = [on.File(0, "gcloud", "bin", "gcloud"), on.File(1, "config.json"), on.File(1, "gcloud", "sdk")];
        var written = on.File(2, "config.json");

        using var isolated = await on.IsolatedAsync(AgentIsolationMode.Required);

        Assert.All(secrets, secret => Assert.Equal("none", on.Inside(isolated, secret)));
        Assert.All(others, other => Assert.Equal("read", on.Inside(isolated, other)));
        Assert.Equal("written", on.Inside(isolated, written));
    }

    /// <summary>
    /// A mount of a drive letter the Windows machine put over a hidden place, or over a folder inside one, opens it, as that
    /// machine tells its letters: it is hidden there too. Red where no mount's own point was ever taken for the place.
    /// </summary>
    /// <param name="over">The place the letter stands for, below the user's profile.</param>
    [Theory]
    [InlineData(@".ssh")]
    [InlineData(@".ssh\old")]
    public async Task AMountOfALetterOverAHiddenPlace_IsHiddenToo(string over)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux runs in a WSL distribution.");

        using var on = await OnWindowsFiles.PrepareAsync(@"C:\", @"S:\");
        on.Letters.Devices["S:"] = $@"\??\C:\Users\u\{over}";
        var secret = on.File(0, "Users", "u", ".ssh", "id_ed25519");
        _ = on.File(0, "Users", "u", ".ssh", "old", "id_ed25519");
        var again = on.File(1, "id_ed25519");

        using var isolated = await on.IsolatedAsync(AgentIsolationMode.Required);

        Assert.Equal(("none", "none"), (on.Inside(isolated, secret), on.Inside(isolated, again)));
    }

    /// <summary>
    /// An entry on the way that this process may not read - a link it may not follow, a file it may not even look at, as
    /// C:\'s own pagefile.sys - is left out alone: every place is still hidden and every other name read. Red where one such
    /// entry kept every place from being hidden.
    /// </summary>
    /// <param name="unread">What may not be read.</param>
    [Theory]
    [InlineData("Documents and Settings")]
    [InlineData("pagefile.sys")]
    public async Task AnEntryOnTheWayThatMayNotBeRead_IsLeftOutAlone(string unread)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux runs in a WSL distribution.");

        using var on = await OnWindowsFiles.PrepareAsync(@"C:\");
        var secret = on.File(0, "Users", "u", ".aws", "credentials");
        var sdk = on.File(0, "sdk", "sdk.h");
        var entry = Path.Combine(on.Points[0], unread);

        if (unread == "pagefile.sys")
        {
            _ = on.File(0, unread);
        }
        else
        {
            TestLinks.DirectoryLink(entry, Path.Combine(on.Points[0], "Users"));
        }

        on.Files.Unread = entry;

        using var isolated = await on.IsolatedAsync(AgentIsolationMode.Required);

        Assert.Equal(("none", "read", "none"), (on.Inside(isolated, secret), on.Inside(isolated, sdk), on.Inside(isolated, entry)));
    }

    /// <summary>
    /// A WSL distribution's files over directories of a test's own, each standing for a place of the Windows machine mounted
    /// there, the third of them inside the repository's main checkout; and what a command bubblewrap starts sees of a file.
    /// </summary>
    private sealed class OnWindowsFiles : IDisposable
    {
        private readonly TempDirectory _temp;
        private readonly TempDirectory _mnt;

        public TempDirectory Home { get; } = new();

        public required OrchestrationKit Kit { get; init; }

        public required IReadOnlyList<string> Points { get; init; }

        public required WindowsDrive Files { get; init; }

        /// <summary>What each drive letter of the Windows machine stands for: a disk of its own until a test says otherwise.</summary>
        public WindowsDouble Letters { get; } = WindowsDouble.Disks();

        /// <summary>This user's environment.</summary>
        public Func<string, string?>? Variables { get; set; }

        public static async Task<OnWindowsFiles> PrepareAsync(params string[] places)
        {
            // The mounts outside the system's temporary directory, which the child sees its own in the place of.
            var temp = new TempDirectory();
            var mnt = RealIsolation.Home();
            var kit = await OrchestrationKit.PrepareAsync(temp);
            var root = kit.Harness.FileSystem.FinalPathAt(mnt.Path);
            string[] points = [.. places.Select((_, at) => at == 2 ? Path.Combine(kit.Main, "win") : Path.Combine(root, $"m{at}"))];

            foreach (var point in points)
            {
                Directory.CreateDirectory(point);
            }

            return new OnWindowsFiles(temp, mnt) { Kit = kit, Points = points, Files = new WindowsDrive(kit.Harness.FileSystem, points) { Places = places } };
        }

        private OnWindowsFiles(TempDirectory temp, TempDirectory mnt) => (_temp, _mnt) = (temp, mnt);

        /// <summary>A file made at <paramref name="names"/> below the mount at <paramref name="point"/>.</summary>
        public string File(int point, params string[] names)
        {
            var file = Path.Combine([Points[point], .. names]);

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            System.IO.File.WriteAllText(file, "text");

            return file;
        }

        public async Task<ExecutionIsolation> IsolatedAsync(string mode, List<string>? hiddenPlaces = null, string? writable = null)
        {
            var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new() { Isolation = mode, HiddenPlaces = hiddenPlaces } };
            var windows = new SyncKit.WindowsHostSaying(new WindowsHostTold("windows", null, null) { Profile = @"C:\Users\u", Letters = Letters });
            var user = new WindowsUserPlaces(Files, new HomedPlatform("home", current: PlatformId.Linux), windows);
            var ground = ExecutionGrounds.OfLegs(config, Kit.Main, Kit.Main);

            return await OnADrive(Files, Home, Variables, windowsUser: user).ForExecutionAsync(
                config,
                writable is null ? ground : ground with { WritableRoots = [.. ground.WritableRoots, writable] },
                Kit.Main,
                Token);
        }

        /// <summary>
        /// What a command bubblewrap starts in <paramref name="isolated"/> sees at <paramref name="file"/>: <c>none</c>,
        /// <c>read</c> or <c>written</c>, by the last thing its command line lays at the file or above it.
        /// </summary>
        public string Inside(ExecutionIsolation isolated, string file)
        {
            var line = new Bubblewrap("bwrap", "0.8.0", []).Command(Assert.IsType<ProcessIsolation>(isolated.ForProcess).Profile, "program", []).Arguments;
            var seen = "none";

            for (var at = 0; at < line.Count && line[at] != "--"; at++)
            {
                switch (line[at])
                {
                    case "--ro-bind" or "--ro-bind-try" or "--bind" or "--bind-try":
                        seen = IsolationProfile.Covers(line[at + 2], file) ? (line[at + 1] == "/dev/null" ? "none" : line[at].StartsWith("--ro", StringComparison.Ordinal) ? "read" : "written") : seen;
                        at += 2;
                        break;
                    case "--tmpfs":
                        seen = IsolationProfile.Covers(line[at + 1], file) ? "none" : seen;
                        at++;
                        break;
                    case "--symlink":
                        seen = line[at + 2] == file ? "read" : seen;
                        at += 2;
                        break;
                    default:
                        break;
                }
            }

            return seen;
        }

        public void Dispose()
        {
            _temp.Dispose();
            _mnt.Dispose();
            Home.Dispose();
        }
    }

    /// <summary>The places of the Windows machine's user, where that machine names <paramref name="profile"/> as theirs.</summary>
    internal static WindowsUserPlaces WindowsUser(IFileSystem files, string? profile)
        => new(files, new HomedPlatform("home", current: PlatformId.Linux), new SyncKit.WindowsHostSaying(new WindowsHostTold("windows", null, null) { Profile = profile }));

    /// <summary>An isolation over a mechanism whose rules hold one spelling, on a machine whose files are <paramref name="files"/>.</summary>
    private static AgentIsolation OnADrive(IFileSystem files, TempDirectory home, Func<string, string?>? environment = null, WindowsUserPlaces? windowsUser = null, int? mostArguments = null)
        => IsolationOver.Environment(
            new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism("test", "1.0", holdsEveryCase: false) { HoldsAnAbsentFile = false, MostArguments = mostArguments })),
            new HarnessFactory().GitClient,
            files,
            new HomedPlatform(home.Path),
            environment ?? (_ => null),
            windowsUser: windowsUser);

    /// <summary>
    /// git's answer of where a tree keeps its files is read only where every line is a whole path, by the one reading of a
    /// place: git before 2.31 knows no <c>--path-format=absolute</c> and answers it back as a line of its own, every place
    /// after it a line late and relative, and a line beginning with a space is no whole path either - read as git spells
    /// it, never trimmed into another - each refused naming the line, with no setting to move it.
    /// </summary>
    /// <param name="older">Whether git answers as one before 2.31 does; else a line of its answer begins with a space.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAnswerOfGitThatIsNoWholePath_IsRefusedNamingIt_NeverTrimmed(bool older)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var tree = temp.Path;
        var whole = Path.Combine(tree, ".git");
        string[] answered = older
            ? ["--path-format=absolute", ".git", ".git", ".git/hooks", tree]
            : [whole, $" {whole}", Path.Combine(whole, "hooks"), tree];
        var git = Substitute.For<IGitClient>();
        git.RunAsync(tree, Arg.Any<IReadOnlyList<string>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new GitCommandResult(0, string.Join('\n', answered) + "\n", string.Empty));
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), git, new HarnessFactory().FileSystem, new HomedPlatform(home.Path), _ => null);

        var places = await isolation.GitPlacesAsync([tree], Token);

        Assert.Equal(
            ($"git answered '{(older ? "--path-format=absolute" : $" {whole}")}' for where '{tree}' keeps its own files, which is no whole path", (string?)null),
            (places.Unread, places.Remedy));
        Assert.Equal(older ? IsolationLack.Machine : IsolationLack.Tree, places.Lack);
    }

    /// <summary>
    /// A hooks path a configuration breaks over two lines is what stands in a tree, never a git too old to answer: the work is
    /// refused under preferred as under required. Red where any line that is no whole path is the machine's lack.
    /// </summary>
    [Fact]
    public async Task AHooksPathWithALineBreak_IsNoLackOfTheMachines()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.Harness.RunGitAsync(kit.Main, ["config", "core.hooksPath", "a\nb"], Token);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);

        var places = await isolation.GitPlacesAsync([kit.Main], Token);

        Assert.True(places.Unread is not null);
        Assert.Equal(IsolationLack.Tree, places.Lack);
    }

    /// <summary>
    /// Each line of git's answer of where a tree keeps its files is asked for, says what it names and what moves it - a
    /// setting, and the variable in its stead where one is - from one list, in the order git is asked, a refusal saying to set
    /// what moves it in one sentence; and the configuration files git reads are the origins of its list, each once, as git
    /// printed them.
    /// </summary>
    [Fact]
    public void GitsAnswers_SayWhatTheyName_AndItsConfigurationFilesByTheirOrigins()
    {
        var tree = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "tree"));

        Assert.Equal(
            [
                ("--git-dir", "its git directory", "the gitdir its .git file names, or GIT_DIR"),
                ("--git-common-dir", "its common directory", "the commondir its git directory holds, or GIT_COMMON_DIR"),
                ("--git-path hooks", "the hooks git runs", "core.hooksPath"),
                ("--show-toplevel", "its work tree", "core.worktree, or GIT_WORK_TREE"),
            ],
            GitAnswer.All.Select(answer => (string.Join(' ', answer.Asked), answer.What, answer.Moves)));
        Assert.Equal(
            ["set core.hooksPath to x", "set core.worktree, or GIT_WORK_TREE, to x"],
            [GitAnswer.Hooks.SetTo("x"), GitAnswer.WorkTree.SetTo("x")]);
        Assert.Equal(
            [".git/config", Path.Combine(tree, "shared.gitconfig")],
            AgentIsolation.ConfigurationOrigins($"file:.git/config\0core.bare\nfalse\0command line:\0a.b\nc\0file:{Path.Combine(tree, "shared.gitconfig")}\0x.y\nz\0file:.git/config\0core.x\ny\0"));
    }

    /// <summary>
    /// The directory git runs hooks from is read as git spells it, never trimmed: core.hooksPath naming one whose last name
    /// ends in a space is that place on Linux and macOS, which keep every name as it is spelt; on Windows - where every
    /// reader handed it whole reads the directory without the space, while git joins each hook's name after it - it keeps
    /// the launch from any isolation, naming what git answered, why and the setting that moves it.
    /// </summary>
    [Fact]
    public async Task TheHooksDirectoryGitAnswers_IsReadAsGitSpellsIt_AndOneWindowsReadsAsAnotherIsRefused_NamingTheSetting()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        using var other = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.Harness.RunGitAsync(kit.Main, ["config", "core.hooksPath", Path.Combine(other.Path, "hooks ").Replace('\\', '/')], Token);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);

        var places = await isolation.GitPlacesAsync([kit.Main], Token);

        if (OperatingSystem.IsWindows())
        {
            var answered = (await kit.Harness.RunGitAsync(kit.Main, ["rev-parse", "--path-format=absolute", "--git-path", "hooks"], Token)).OutputLines[0];
            Assert.EndsWith("hooks ", answered, StringComparison.Ordinal);
            Assert.Equal(
                (
                    $"git answered '{answered}' for the hooks git runs of '{kit.Main}', which Windows reads as another place wherever it is read whole, so what git runs and reads there could not be held from the work",
                    "set core.hooksPath to a directory on a drive or a share whose names Windows keeps as they are spelt"),
                (places.Unread, places.Remedy));
        }
        else
        {
            Assert.Null(places.Unread);
            Assert.Equal(
                [("hooks ", true)],
                places.Places.Where(place => Path.GetFileName(Path.GetDirectoryName(place.Path)) == Path.GetFileName(other.Path)).Select(place => (Path.GetFileName(place.Path), place.Directory)));
        }
    }

    /// <summary>
    /// On Windows the places below APPDATA are hidden in the folder the system keeps for it too - which the platform
    /// answers, and GnuPG may read whatever the variable names - by an isolation, an execution and a launch's ground alike.
    /// </summary>
    [Fact]
    public async Task OnWindows_ThePlacesBelowAppData_AreHiddenInTheFolderTheSystemKeepsForItToo()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps a folder of its own for APPDATA's place.");

        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        using var kept = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var keys = Directory.CreateDirectory(Path.Combine(kept.Path, "gnupg", "private-keys-v1.d")).FullName;
        var platform = new HomedPlatform(home.Path, roaming: kept.Path);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var reader = new HiddenGroundReader(kit.Harness.FileSystem, platform, new Core.Secrets.AgentKeyStore(kit.Harness.FileSystem, kit.Harness.FilePermissions, platform), _ => null);
        var isolation = new AgentIsolation(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, platform, WindowsDouble.Disks(), reader);
        var launch = new ReasonLaunch(kit.Harness.FileSystem, new Core.Secrets.AgentKeyStore(kit.Harness.FileSystem, kit.Harness.FilePermissions, platform), null, isolation);
        string[] gnupg = [keys, Path.Combine(kept.Path, "gnupg", "secring.gpg")];

        IEnumerable<string> InKept(IEnumerable<string> places) => places.Where(place => place.StartsWith(kept.Path + Path.DirectorySeparatorChar, StringComparison.Ordinal));

        using var leg = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);

        Assert.Equal([Path.Combine(kept.Path, "GitHub CLI"), .. gnupg, Path.Combine(kept.Path, "gcloud")], InKept((await isolation.HiddenAsync(config, kit.Main, Token)).Places.Select(place => place.Path)));
        Assert.Contains(new IsolatedPath(keys, Directory: true), leg.Profile!.Hidden);
        Assert.Equal([Path.Combine(kept.Path, "GitHub CLI"), .. gnupg, Path.Combine(kept.Path, "gcloud")], InKept((await launch.HiddenAsync(config, new HarnessLayout(kit.Main, kit.Main), Token)).CredentialPlaces.Select(place => place.Path)));
    }

    /// <summary>
    /// A worktree git lists is read as git prints it, through the one parser, its place made whole as a directory, as every
    /// program joining a name to it reads it: one no reader can tell - no whole path on every system, and on Windows one
    /// whose last name ends in a space, which Windows reads as another place - keeps the launch from any isolation, naming
    /// it as git printed it, why and how to move it, for its .git file, which says where its git directory is, could not be
    /// held from the work: never trimmed into another place.
    /// </summary>
    [Fact]
    public async Task AWorktreeGitListsThatNoReaderCanTell_IsRefused_NamingIt()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        ListingAlso? listing = null;
        var kit = await OrchestrationKit.PrepareAsync(temp, processes: inner => listing = new ListingAlso(inner));
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        List<(string Printed, string Why, string Remedy)> rows = [("elsewhere", "which is no whole path, read from wherever each program reading it starts", "run a git that answers it as a whole path")];

        if (OperatingSystem.IsWindows())
        {
            rows.Add((
                $"{temp.Path.Replace('\\', '/')}/feat ",
                "which Windows reads as another place wherever it is read whole",
                "move that worktree, by git worktree move, to a directory on a drive or a share whose names Windows keeps as they are spelt"));
        }

        foreach (var (printed, why, remedy) in rows)
        {
            listing!.Also = $"worktree {printed}\nHEAD {new string('a', 40)}\ndetached\n\n";

            var places = await isolation.GitPlacesAsync([kit.Main], Token);

            Assert.Equal(
                ($"git lists the worktree '{printed}' of '{kit.Main}', {why}, so its .git file, which says where its git directory is, could not be held from the work", remedy),
                (places.Unread, places.Remedy));
        }
    }

    /// <summary>
    /// A configuration file git says it reads is read as git printed it, never trimmed, and made whole by the one reading of
    /// a file: on Windows one on a device that is no drive and no share keeps the launch from any isolation, naming it as git
    /// printed it, why and how to move it, for what it says could not be held from the work - never held as another place.
    /// </summary>
    [Fact]
    public async Task AConfigurationFileGitReadsThatNoReaderCanTell_IsRefused_NamingIt_OnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows names a device that is no drive and no share by a whole path.");

        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp, processes: inner => new ConfigurationAlso(inner, "file:\\\\.\\pipe\\cfg\0a.b\nc\0"));
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);

        var places = await isolation.GitPlacesAsync([kit.Main], Token);

        Assert.Equal(
            ($"git answered '\\\\.\\pipe\\cfg' for a configuration file it reads in '{kit.Main}', on a device that is no drive and no share, whose place "
                + "its text cannot tell, so what it says could not be held from the work",
                "move that configuration file to a directory on a drive or a share whose names Windows keeps as they are spelt"),
            (places.Unread, places.Remedy));
    }

    /// <summary>
    /// A launch is isolated by the process it starts, never by what its agent is given: one of an agent not given run -
    /// the run's reporter - is probed as any other, and where this machine has no mechanism it starts with none, saying so,
    /// why and the remedy, its record why there was none.
    /// </summary>
    [Fact]
    public async Task ALaunchOfAnAgentNotGivenRun_IsProbedAsAnyOther_AndStartsWithNoneWhereThereIsNone()
    {
        using var temp = new TempDirectory();
        var platform = new FixedIsolationPlatform(IsolationAvailability.None("bubblewrap is not here", "install it"));
        var isolation = IsolationOver.Environment(platform, new HarnessFactory().GitClient, new HarnessFactory().FileSystem, new HomedPlatform(temp.Path), _ => null);
        var ground = new AgentPolicyGround(temp.Path, [temp.Path], [temp.Path], [], HiddenGround.None, [], [AgentCapability.Read], null, null, ReporterRoot: temp.Path, WorktreeRules: true, ProtectedPaths: true, []);

        var isolated = await isolation.ForLaunchAsync(new HarnessConfig(), ground, temp.Path, temp.Path, Token);

        Assert.Equal(
            ("agentPolicy.isolation is \"required\" and bubblewrap is not here, so the agent runs with no isolation of the operating system's, and nothing it writes is built, tested or run here; install it", (ProcessIsolation?)null),
            (isolated.Notice, isolated.ForClaudeCode));
        Assert.Equal(new AgentIsolationRecord(AgentIsolationMode.Required) { None = "bubblewrap is not here" }, isolated.Record);
        Assert.Equal([temp.Path], platform.Probed);
    }

    /// <summary>
    /// An agent's repository, over the real git and one set of pins for the isolation and for git, as the tool runs: after its
    /// first isolated execution - which pins its git directories and makes the empty worktrees/ it seals - the tool still finds
    /// the agent's tree and its main checkout, and a second execution is held as the first was. Red where the mirror took that
    /// empty directory for the records of linked worktrees and refused git's listing: under required, no agent's tree built.
    /// Every other row here gives the isolation a git with no pins, which no mirror stands before.
    /// </summary>
    [Fact]
    public async Task AnAgentsRepository_IsStillLocated_AndHeldAgain_AfterItsFirstIsolatedExecution()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var main = (await harness.GitClient.GetMainWorktreeAsync(temp.Path, Token))!.Path;
        var tree = Path.Combine(main, "trees", "o1", "a");
        Directory.CreateDirectory(Path.GetDirectoryName(tree)!);
        Assert.Null((await new DssHarness.Core.Worktrees.AgentRepositories(harness.GitClient, harness.FileSystem)
            .MakeAsync(main, DssHarness.Core.Worktrees.WorktreeAddress.Nested("o1", "a"), tree, Token)).Failure);
        Assert.False(Directory.Exists(Path.Combine(tree, ".git", "worktrees")));

        var pins = new GitDirectoryPins();
        var git = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);
        var isolation = IsolationOver.Environment(
            new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())),
            git,
            harness.FileSystem,
            new HomedPlatform(home.Path),
            _ => null,
            pins);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };

        for (var execution = 1; execution <= 2; execution++)
        {
            using var held = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, main, tree), main, Token);

            Assert.Equal((execution, null, true), (execution, held.Without, held.ForProcess is not null));
            Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(tree, ".git", "worktrees")));

            // Asked first by whatever loads the tree's configuration, the leg's build among it.
            Assert.Equal(tree, (await git.GetMainWorktreeAsync(tree, Token))?.Path);
            Assert.Equal([tree], (await git.ListWorktreesAsync(tree, Token)).Placed.Select(worktree => worktree.Path));
        }
    }

    /// <summary>
    /// A leg of the agents' work is decided alike after every launch this process made: one after a launch that ran with no
    /// isolation - Claude Code, given no tool of its own, where the mechanism does not hold it, under either mode - as one after an
    /// isolated launch, in a main checkout with a linked worktree, as an advisor's copy is, or with none, with a submodule or
    /// with none: the first leg, before which nothing is pinned, and the next, before which the main checkout is.
    /// </summary>
    [Theory]
    [InlineData(AgentIsolationMode.Required, true, false, false)]
    [InlineData(AgentIsolationMode.Preferred, true, false, false)]
    [InlineData(AgentIsolationMode.Required, true, true, false)]
    [InlineData(AgentIsolationMode.Preferred, true, true, false)]
    [InlineData(AgentIsolationMode.Required, false, false, false)]
    [InlineData(AgentIsolationMode.Preferred, false, false, false)]
    [InlineData(AgentIsolationMode.Required, false, true, false)]
    [InlineData(AgentIsolationMode.Preferred, false, true, false)]
    [InlineData(AgentIsolationMode.Required, true, false, true)]
    [InlineData(AgentIsolationMode.Preferred, true, true, true)]
    public async Task ALegAfterALaunchWithNoIsolation_IsDecidedAsAfterAnIsolatedOne(string mode, bool linkedWorktree, bool submodule, bool launchIsolated)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        if (submodule)
        {
            await kit.Harness.InitializeGitRepositoryAsync(elsewhere.Path, Token);
            await kit.GitAsync(kit.Main, "-c", "protocol.file.allow=always", "submodule", "--quiet", "add", elsewhere.Path, "lib");
            await kit.Harness.CommitAllAsync(kit.Main, "a submodule", Token);
        }

        if (linkedWorktree)
        {
            await kit.GitAsync(kit.Main, "worktree", "add", "--quiet", "--detach", temp.Combine("advisor"));
        }

        var tree = await kit.CreateAgentAsync("a1");
        var work = Directory.CreateDirectory(kit.Layout.WorkDirectory("a1")).FullName;
        var pins = new GitDirectoryPins(new GitWorkRecords(kit.Harness.FileSystem, new ProcessIdentity(new HostPlatform()), Path.Combine(AccountRoot(home.Path), GitWorkRecords.FileName)));
        var git = new GitClient(kit.Harness.ProcessRunner, kit.Harness.Output, WindowsDouble.Disks(), localVariables: kit.Harness.LocalVariables, pins: pins);
        var platform = new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism()))
        {
            Cannot = start => !launchIsolated && start == IsolationGround.ClaudeCodesSignIn ? IsolationAvailability.None("the container keeps the sign-in from it", "run it elsewhere") : null,
        };
        var isolation = IsolationOver.Environment(platform, git, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null, pins);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { Isolation = mode } };
        var ground = AgentStepGround.Of(
            config,
            definition: null,
            new WorkflowStep { Name = "think", Type = "reason" },
            new AgentWorkspace(tree, work, kit.Main, [], tree, kit.Layout.Directory) { Downloads = RunDownloads.OfRun(kit.Main, kit.Layout.Name, DateTimeOffset.UnixEpoch) },
            webSearchGiven: false,
            new HiddenGround([], [], []));

        using (var launched = await isolation.ForLaunchAsync(config, ground, kit.Main, Path.Combine(kit.Layout.Directory, "steps", "think"), Token))
        {
            Assert.Equal(launchIsolated, launched.Mechanism is not null);
            Assert.Equal(
                launchIsolated ? null : $"agentPolicy.isolation is \"{mode}\" and the container keeps the sign-in from it, so Claude Code's own process runs outside it, with no tool of its own but a side-task's two for the web, and what this tool's tools build, test and run is held inside; run it elsewhere",
                launched.Notice);
        }

        var said = new List<string?>();

        for (var leg = 1; leg <= 2; leg++)
        {
            using var held = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, tree), kit.Main, Token);
            said.Add(held.Without);
        }

        Assert.Equal([null, null], said);
    }

    /// <summary>
    /// Where work that did write every place ran without the isolation - a launch given tools of its own, or a leg preferred let
    /// run so - git's own files beside a linked worktree can be told no more: a leg after it runs without the isolation too
    /// under preferred, as it did where no mechanism served the first, and is refused for that under required, never for a
    /// fault of the trees, which no mode passes.
    /// </summary>
    [Theory]
    [InlineData(AgentIsolationMode.Required)]
    [InlineData(AgentIsolationMode.Preferred)]
    public async Task ALegAfterWorkThatWroteEveryPlace_GoesAsTheModeLetsItsWorkWithoutTheIsolationGo(string mode)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.GitAsync(kit.Main, "worktree", "add", "--quiet", "--detach", temp.Combine("advisor"));
        var tree = await kit.CreateAgentAsync("a1");
        var records = new GitWorkRecords(kit.Harness.FileSystem, new ProcessIdentity(new HostPlatform()), Path.Combine(AccountRoot(home.Path), GitWorkRecords.FileName));
        var pins = new GitDirectoryPins(records);
        var git = new GitClient(kit.Harness.ProcessRunner, kit.Harness.Output, WindowsDouble.Disks(), localVariables: kit.Harness.LocalVariables, pins: pins);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), git, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null, pins);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { Isolation = mode } };

        using (var before = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, tree), kit.Main, Token))
        {
            Assert.NotNull(before.Mechanism);
        }

        records.Record([], writes: null);
        using var after = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, tree), kit.Main, Token);

        Assert.Equal((null, mode == AgentIsolationMode.Required, false), (after.Mechanism, after.Refused, after.EveryMode));
        Assert.Equal(
            $"work that ran without the isolation, of a command of the tool's that still runs, may have written the records of the linked worktrees of '{kit.Main}', so what they say cannot be trusted",
            after.Without);
    }

    /// <summary>
    /// A leg after work that ran without the isolation, over a tree whose git directory isolated work writes - this command's or
    /// another's - is isolated as before where the repository records no linked worktree and git listed none before, for no
    /// record's word is taken: so an agent's own repository, whose empty <c>worktrees</c> the isolation made. Where there is one,
    /// a record that lost its <c>gitdir</c> among them, or one git listed is gone, it is refused under either mode, naming the
    /// process to end.
    /// </summary>
    [Theory]
    [InlineData(AgentIsolationMode.Required, "missing", false)]
    [InlineData(AgentIsolationMode.Required, "missing", true)]
    [InlineData(AgentIsolationMode.Required, "empty", false)]
    [InlineData(AgentIsolationMode.Required, "empty", true)]
    [InlineData(AgentIsolationMode.Required, "an agent's own", false)]
    [InlineData(AgentIsolationMode.Required, "an agent's own", true)]
    [InlineData(AgentIsolationMode.Required, "a record", false)]
    [InlineData(AgentIsolationMode.Required, "a record", true)]
    [InlineData(AgentIsolationMode.Required, "a record with no gitdir", false)]
    [InlineData(AgentIsolationMode.Required, "a record with no gitdir", true)]
    [InlineData(AgentIsolationMode.Required, "gone", false)]
    [InlineData(AgentIsolationMode.Required, "gone", true)]
    [InlineData(AgentIsolationMode.Preferred, "missing", false)]
    [InlineData(AgentIsolationMode.Preferred, "missing", true)]
    [InlineData(AgentIsolationMode.Preferred, "empty", false)]
    [InlineData(AgentIsolationMode.Preferred, "empty", true)]
    [InlineData(AgentIsolationMode.Preferred, "an agent's own", false)]
    [InlineData(AgentIsolationMode.Preferred, "an agent's own", true)]
    [InlineData(AgentIsolationMode.Preferred, "a record", false)]
    [InlineData(AgentIsolationMode.Preferred, "a record", true)]
    [InlineData(AgentIsolationMode.Preferred, "a record with no gitdir", false)]
    [InlineData(AgentIsolationMode.Preferred, "a record with no gitdir", true)]
    [InlineData(AgentIsolationMode.Preferred, "gone", false)]
    [InlineData(AgentIsolationMode.Preferred, "gone", true)]
    public async Task ALegAfterWorkOutside_BesideIsolatedWorkThatWritesTheGitDirectory_IsRefusedOnlyWhereAWorktreeIsOrWasRecorded(string mode, string worktrees, bool another)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var tree = worktrees == "an agent's own" ? await kit.CreateAgentAsync("a1") : kit.Main;
        var kept = Path.Combine(tree, ".git", "worktrees");

        if (worktrees is "a record" or "a record with no gitdir" or "gone")
        {
            await kit.GitAsync(kit.Main, "worktree", "add", "--quiet", "--detach", Path.Combine(kit.Main, "inside"));
        }

        var file = Path.Combine(AccountRoot(home.Path), GitWorkRecords.FileName);
        var running = new HashSet<int> { 41, 42, 43 };
        (AgentIsolation Isolation, GitWorkRecords Records) Command(int id)
        {
            var records = new GitWorkRecords(kit.Harness.FileSystem, new GitMirrorTests.Launching(id, running), file);
            var pins = new GitDirectoryPins(records);
            var git = new GitClient(kit.Harness.ProcessRunner, kit.Harness.Output, WindowsDouble.Disks(), localVariables: kit.Harness.LocalVariables, pins: pins);
            return (IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), git, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null, pins), records);
        }

        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { Isolation = mode } };
        var first = Command(41).Isolation;
        var second = another ? Command(42).Isolation : first;

        using (var before = await first.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, tree), kit.Main, Token))
        {
            Assert.Null(before.Without);
        }

        Command(43).Records.Record([], writes: null);

        switch (worktrees)
        {
            case "missing" or "gone" when Directory.Exists(kept):
                kit.Harness.FileSystem.DeleteDirectory(kept);
                break;
            case "empty":
                Directory.CreateDirectory(kept);
                break;
            case "a record with no gitdir":
                File.Delete(Path.Combine(kept, "inside", "gitdir"));
                break;
        }

        using (var after = await second.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, tree), kit.Main, Token))
        {
            // What git listed before is kept by the command that asked it: another reads the records alone.
            if (worktrees is "missing" or "empty" or "an agent's own" || (another && worktrees == "gone"))
            {
                Assert.Equal((null, true), (after.Without, after.Mechanism is not null));
                return;
            }

            Assert.Equal((null, true, true), (after.Mechanism, after.Refused, after.EveryMode));
            Assert.StartsWith("work that ran without the isolation, ", after.Without, StringComparison.Ordinal);
            Assert.Contains("process 43, ", after.Remedy, StringComparison.Ordinal);
        }

        running.Remove(43);
        using var ended = await second.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, tree), kit.Main, Token);
        Assert.Null(ended.Without);
    }

    /// <summary>
    /// A fault of the trees is refused under either mode whatever ran without the isolation before, though git was not asked for
    /// the linked worktrees, or there are none: a commondir that leads the git directory elsewhere, an included configuration no git reads, one
    /// the work writes, a record of a linked worktree that is none git makes, and a git directory git reads no more.
    /// </summary>
    [Theory]
    [InlineData("commondir", true)]
    [InlineData("include", true)]
    [InlineData("include", false)]
    [InlineData("included", true)]
    [InlineData("included", false)]
    [InlineData("includedIf", true)]
    [InlineData("includedIf", false)]
    [InlineData("record", true)]
    [InlineData("head", true)]
    public async Task AFaultOfTheTrees_IsRefusedUnderEitherMode_WhateverRanWithoutTheIsolationBefore(string fault, bool linkedWorktree)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        if (linkedWorktree)
        {
            await kit.GitAsync(kit.Main, "worktree", "add", "--quiet", "--detach", temp.Combine("advisor"));
        }

        var tree = await kit.CreateAgentAsync("a1");
        var records = new GitWorkRecords(kit.Harness.FileSystem, new ProcessIdentity(new HostPlatform()), Path.Combine(AccountRoot(home.Path), GitWorkRecords.FileName));
        var pins = new GitDirectoryPins(records);
        var git = new GitClient(kit.Harness.ProcessRunner, kit.Harness.Output, WindowsDouble.Disks(), localVariables: kit.Harness.LocalVariables, pins: pins);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), git, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null, pins);
        HarnessConfig Config(string mode) => new() { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { Isolation = mode } };

        using (await isolation.ForExecutionAsync(Config(AgentIsolationMode.Preferred), ExecutionGrounds.OfLegs(Config(AgentIsolationMode.Preferred), kit.Main, tree), kit.Main, Token))
        {
        }

        records.Record([], writes: null);
        var dotGit = Path.Combine(kit.Main, ".git");

        switch (fault)
        {
            case "commondir":
                await File.WriteAllTextAsync(Path.Combine(dotGit, "commondir"), "../elsewhere\n", Token);
                break;
            case "include":
                await File.WriteAllTextAsync(temp.Combine("broken.config"), "[include\n", Token);
                await kit.GitAsync(kit.Main, "config", "include.path", temp.Combine("broken.config").Replace('\\', '/'));
                break;
            case "included":
                await kit.GitAsync(kit.Main, "config", "include.path", Path.Combine(tree, "made.config").Replace('\\', '/'));
                break;
            case "includedIf":
                await kit.GitAsync(kit.Main, "config", "includeIf.onbranch:none.path", Path.Combine(tree, "made.config").Replace('\\', '/'));
                break;
            case "record":
                File.Delete(Path.Combine(dotGit, "worktrees", "advisor", "gitdir"));
                Directory.CreateDirectory(Path.Combine(dotGit, "worktrees", "advisor", "gitdir"));
                break;
            default:
                File.Delete(Path.Combine(dotGit, "HEAD"));
                break;
        }

        foreach (var mode in new[] { AgentIsolationMode.Preferred, AgentIsolationMode.Required })
        {
            using var after = await isolation.ForExecutionAsync(Config(mode), ExecutionGrounds.OfLegs(Config(mode), kit.Main, tree), kit.Main, Token);

            Assert.True((after.Mechanism, after.Refused, after.EveryMode) == (null, true, true), $"{mode}: {after.Without}");
        }
    }

    /// <summary>
    /// The main checkout's toolchain, asked for the codebase graph, writes the tree and nothing of git's: its git directory stays
    /// sealed for every launch, so a commit there, and a leg, are decided with linked worktrees beside it as before. A commit's
    /// hooks there write its git directory, which is sealed no more for as long as the process runs, whatever a toolchain seals.
    /// </summary>
    [Fact]
    public async Task TheMainCheckoutsToolchain_LeavesItsGitDirectorySealed_AndACommitsHooksDoNot()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.GitAsync(kit.Main, "worktree", "add", "--quiet", "--detach", temp.Combine("rerun"));
        var tree = await kit.CreateAgentAsync("a1");
        var records = new GitWorkRecords(kit.Harness.FileSystem, new ProcessIdentity(new HostPlatform()), Path.Combine(AccountRoot(home.Path), GitWorkRecords.FileName));
        var pins = new GitDirectoryPins(records);
        var git = new GitClient(kit.Harness.ProcessRunner, kit.Harness.Output, WindowsDouble.Disks(), localVariables: kit.Harness.LocalVariables, pins: pins);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), git, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null, pins);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var dotGit = kit.Harness.FileSystem.ResolveLinks(Path.Combine(kit.Main, ".git"));

        async Task<(string? Without, bool Sealed)> AskedAsync(ExecutionGround ground)
        {
            using var held = await isolation.ForExecutionAsync(config, ground, kit.Main, Token);
            return (held.Without, records.Seals(dotGit));
        }

        Assert.Equal((null, true), await AskedAsync(ExecutionGrounds.OfLegs(config, kit.Main, tree)));
        Assert.Equal((null, true), await AskedAsync(ExecutionGrounds.OfLegs(config, kit.Main, temp.Combine("rerun"))));
        Assert.Equal((null, true), await AskedAsync(ExecutionGrounds.OfToolchain(config, kit.Main, kit.Main, [], [])));
        Assert.Equal((null, true), await AskedAsync(ExecutionGrounds.OfLegs(config, kit.Main, tree)));
        Assert.Equal((null, false), await AskedAsync(ExecutionGrounds.OfHooks(config, kit.Main, kit.Main, sshAgent: false)));
        Assert.False((await AskedAsync(ExecutionGrounds.OfToolchain(config, kit.Main, kit.Main, [], []))).Sealed);
    }

    /// <summary>
    /// What another command of the tool's on this machine started with no isolation counts as what this one did: its Claude Code,
    /// given no tool that writes, leaves this one's legs as they were, and its work that writes every place has them go as the
    /// mode lets, until that command has ended.
    /// </summary>
    [Fact]
    public async Task ALeg_BesideWhatAnotherCommandOfTheToolsRanWithNoIsolation()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.GitAsync(kit.Main, "worktree", "add", "--quiet", "--detach", temp.Combine("advisor"));
        var tree = await kit.CreateAgentAsync("a1");
        var file = Path.Combine(AccountRoot(home.Path), GitWorkRecords.FileName);
        var running = new HashSet<int> { 41, 42 };
        (AgentIsolation Isolation, GitWorkRecords Records) Command(int id, IsolationAvailability machine)
        {
            var records = new GitWorkRecords(kit.Harness.FileSystem, new GitMirrorTests.Launching(id, running), file);
            var pins = new GitDirectoryPins(records);
            var git = new GitClient(kit.Harness.ProcessRunner, kit.Harness.Output, WindowsDouble.Disks(), localVariables: kit.Harness.LocalVariables, pins: pins);
            return (IsolationOver.Environment(new FixedIsolationPlatform(machine), git, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null, pins), records);
        }

        var (isolation, _) = Command(41, IsolationAvailability.Of(new PassThroughMechanism()));
        var (other, its) = Command(42, IsolationAvailability.None("nothing holds it", "run it elsewhere"));
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var layout = new HarnessLayout(kit.Main, kit.Main);

        async Task<string?> LegAsync()
        {
            using var held = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, tree), kit.Main, Token);
            return held.Without;
        }

        Assert.Null(await LegAsync());
        using var chat = await other.ForLaunchAsync(config, SideTaskPolicy.Ground(layout, config, HiddenGround.None), kit.Main, SideTaskLayout.Of(layout, "one").Directory, Token);
        Assert.Null(chat.Mechanism);
        Assert.Null(await LegAsync());

        its.Record([], writes: null);
        Assert.StartsWith("work that ran without the isolation, of a command of the tool's that still runs, ", await LegAsync(), StringComparison.Ordinal);

        running.Remove(42);
        Assert.Null(await LegAsync());
    }

    /// <summary>
    /// A launch whose record of what its work writes cannot be kept for every process - the file holds what cannot be read,
    /// which no change writes over - starts no work: it is refused whole, naming the file, the file left as it was, nothing
    /// pinned, and the temporary directory it made taken away.
    /// </summary>
    [Fact]
    public async Task ALaunchWhoseRecordCannotBeKept_IsRefused_PinsNothing_AndLeavesNoTemporaryDirectory()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("a1");
        var work = kit.Layout.WorkDirectory("a1");
        Directory.CreateDirectory(work);
        var recordFile = Path.Combine(AccountRoot(home.Path), GitWorkRecords.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(recordFile)!);
        File.WriteAllText(recordFile, "{");
        var pins = new GitDirectoryPins(new GitWorkRecords(kit.Harness.FileSystem, new ProcessIdentity(new HostPlatform()), recordFile));
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null, pins);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var ground = AgentStepGround.Of(
            config,
            definition: null,
            new WorkflowStep { Name = "think", Type = "reason" },
            new AgentWorkspace(worktree, work, kit.Main, [], worktree, kit.Layout.Directory),
            webSearchGiven: false,
            HiddenGround.None);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => isolation.ForLaunchAsync(config, ground, kit.Main, Path.Combine(kit.Layout.Directory, "steps", "think"), Token));

        Assert.Equal((HarnessExit.Refused, MachineWideFile.Damaged(GitWorkRecords.Unread(recordFile, refused.InnerException!), GitWorkRecords.Remove)), (refused.ExitCode, refused.Message));
        Assert.Equal("{", File.ReadAllText(recordFile));
        File.Delete(recordFile);
        Assert.Null(pins.Of(worktree));
        Assert.Null(pins.Of(kit.Main));
        Assert.Empty(Directory.Exists(kit.Layout.TempDirectory) ? Directory.GetFileSystemEntries(kit.Layout.TempDirectory) : []);
    }

    /// <summary>
    /// An execution of the tool's over the agents' work whose record cannot be kept for every process starts nothing either:
    /// it is refused whole, naming the file, the file left as it was, nothing pinned, and the temporary directory it made
    /// under the isolation's own - which a launch never makes - taken away.
    /// </summary>
    [Fact]
    public async Task AnExecutionWhoseRecordCannotBeKept_IsRefused_PinsNothing_AndLeavesNoTemporaryDirectory()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var recordFile = Path.Combine(AccountRoot(home.Path), GitWorkRecords.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(recordFile)!);
        File.WriteAllText(recordFile, "{");
        var pins = new GitDirectoryPins(new GitWorkRecords(kit.Harness.FileSystem, new ProcessIdentity(new HostPlatform()), recordFile));
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null, pins);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var temps = Path.Combine(IsolationRoot(home.Path), IsolationCaches.TempDirectory);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token));

        Assert.Equal((HarnessExit.Refused, MachineWideFile.Damaged(GitWorkRecords.Unread(recordFile, refused.InnerException!), GitWorkRecords.Remove)), (refused.ExitCode, refused.Message));
        Assert.Equal("{", File.ReadAllText(recordFile));
        File.Delete(recordFile);
        Assert.Null(pins.Of(kit.Main));
        Assert.True(Directory.Exists(temps), "the execution made its temporary directory under the isolation's own");
        Assert.Empty(Directory.GetFileSystemEntries(temps));
    }

    /// <summary>
    /// With no mechanism on the machine a launch starts under either mode with no isolation of the operating system's -
    /// never refused - its notice saying why, then, under required, that nothing it writes is built, tested or run here,
    /// and the remedy; its record why there was none; and it records for every process, before its work starts, what its
    /// work writes: its own records alone, a side-task's with the web's two among them, and every place once Claude Code says it runs a hook. Any mode but preferred refuses an execution of the agents' work alone.
    /// </summary>
    [Fact]
    public async Task WithNoMechanism_ALaunchStartsUnderEitherMode_SayingWhyAtTheLaunchAndInTheRecord()
    {
        using var temp = new TempDirectory();
        var file = Path.Combine(temp.Path, "isolation", GitWorkRecords.FileName);
        var identity = new ProcessIdentity(new HostPlatform());
        var pins = new GitDirectoryPins(new GitWorkRecords(new HarnessFactory().FileSystem, identity, file));
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.None("bubblewrap is not here", "install it")), new HarnessFactory().GitClient, new HarnessFactory().FileSystem, new HomedPlatform(temp.Path), _ => null, pins);
        var ground = new AgentPolicyGround(temp.Path, [temp.Path], [temp.Path], [], HiddenGround.None, [], AgentPolicyGround.EveryCapability, null, null, null, WorktreeRules: true, ProtectedPaths: true, []);

        var required = await isolation.ForLaunchAsync(new HarnessConfig(), ground, temp.Path, temp.Path, Token);
        var record = Assert.Single(JsonStateFile.Read<GitWorkRecordFile>(new HarnessFactory().FileSystem, file)!.Records);

        Assert.Equal((identity.CurrentId, identity.Current, 0), (record.ProcessId, record.ProcessStamp, record.Sealed.Count));

        // Given no tool of Claude Code's own, it writes its own records and nothing of the agent's by itself.
        Assert.Equal([new HarnessFactory().FileSystem.ResolveLinks(temp.Path)], record.Writes);

        var preferred = await isolation.ForLaunchAsync(new HarnessConfig { AgentPolicy = new AgentPolicyConfig { Isolation = AgentIsolationMode.Preferred } }, ground, temp.Path, temp.Path, Token);

        Assert.Single(JsonStateFile.Read<GitWorkRecordFile>(new HarnessFactory().FileSystem, file)!.Records);
        Assert.Equal(
            "agentPolicy.isolation is \"required\" and bubblewrap is not here, so the agent runs with no isolation of the operating system's, and nothing it writes is built, tested or run here; install it",
            required.Notice);
        Assert.Equal(
            "agentPolicy.isolation is \"preferred\" and bubblewrap is not here, so the agent runs with no isolation of the operating system's; install it",
            preferred.Notice);
        Assert.Equal(
            (new AgentIsolationRecord(AgentIsolationMode.Required) { None = "bubblewrap is not here" }, new AgentIsolationRecord(AgentIsolationMode.Preferred) { None = "bubblewrap is not here" }),
            (required.Record, preferred.Record));
        Assert.Equal(((ProcessIsolation?)null, (ProcessIsolation?)null), (required.ForClaudeCode, preferred.ForClaudeCode));

        // Nor by an administrator's hook, which runs any program: told of one, it writes every place.
        using var hooked = await isolation.ForLaunchAsync(new HarnessConfig(), ground, temp.Path, temp.Path, Token);
        hooked.RanAHook!();

        Assert.Null(Assert.Single(JsonStateFile.Read<GitWorkRecordFile>(new HarnessFactory().FileSystem, file)!.Records).Writes);
        File.Delete(file);

        // One given Claude Code's own web tools too, a side-task's, writes no more: they write and start nothing.
        using var sideTask = await isolation.ForLaunchAsync(new HarnessConfig(), ground with { SideTask = true }, temp.Path, temp.Path, Token);

        Assert.Equal([new HarnessFactory().FileSystem.ResolveLinks(temp.Path)], Assert.Single(JsonStateFile.Read<GitWorkRecordFile>(new HarnessFactory().FileSystem, file)!.Records).Writes);

        // Under preferred the notice never tells the person to set what is set: the configuration's own way past is left
        // out of the remedies, and where it was the only one the notice names none.
        var preferredConfig = new HarnessConfig { AgentPolicy = new AgentPolicyConfig { Isolation = AgentIsolationMode.Preferred } };
        var both = await IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.None("MXC does not run sh", "update Windows, or " + IsolationPlatform.PreferredRemedy)), new HarnessFactory().GitClient, new HarnessFactory().FileSystem, new HomedPlatform(temp.Path), _ => null)
            .ForLaunchAsync(preferredConfig, ground, temp.Path, temp.Path, Token);
        var alone = await IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.None("no sandbox here", IsolationPlatform.PreferredRemedy)), new HarnessFactory().GitClient, new HarnessFactory().FileSystem, new HomedPlatform(temp.Path), _ => null)
            .ForLaunchAsync(preferredConfig, ground, temp.Path, temp.Path, Token);

        Assert.Equal("agentPolicy.isolation is \"preferred\" and MXC does not run sh, so the agent runs with no isolation of the operating system's; update Windows", both.Notice);
        Assert.Equal("agentPolicy.isolation is \"preferred\" and no sandbox here, so the agent runs with no isolation of the operating system's", alone.Notice);
        Assert.Equal(
            (true, false),
            (new ExecutionIsolation(IsolatedExecution.Legs, "Preferred", null, null, "none here", "install one").Refused, new ExecutionIsolation(IsolatedExecution.Legs, AgentIsolationMode.Preferred, null, null, "none here", "install one").Refused));
    }

    /// <summary>
    /// A record naming this process's id on this system under another stamp - left by an ended launch's process whose id
    /// this one then got - is not this process's own (ProcessHolders.IsThisProcess, whose stamp clause decides it): this
    /// process's record is written apart from it, holding only what this process seals, and the ended one is dropped as no
    /// longer standing. Red where the stamp is no part of the rule: the ended process's sealed directory was united into this
    /// one's, sealed for as long as this process runs.
    /// </summary>
    [Fact]
    public void ARecordNamingThisProcesssIdUnderAnotherStamp_IsNeverUnitedWithThisProcesssOwn()
    {
        using var temp = new TempDirectory();
        var identity = new ProcessIdentity(new HostPlatform());
        Assert.SkipWhen(identity.Current is null, "This system gives a process no stamp, so an ended process of this id cannot be told from this one.");
        var fileSystem = new HarnessFactory().FileSystem;
        var file = Path.Combine(temp.Path, GitWorkRecords.FileName);
        var ended = Path.Combine(temp.Path, "ended.git");
        var sealedHere = Path.Combine(temp.Path, "mine.git");

        JsonStateFile.Write(fileSystem, file, new GitWorkRecordFile([new GitWorkRecord(identity.CurrentMachine, identity.CurrentId, "stamp-of-an-ended-launch", [ended], null, identity.CurrentSystem)]), Token);

        new GitWorkRecords(fileSystem, identity, file).Record([sealedHere], writes: null);

        var record = Assert.Single(JsonStateFile.Read<GitWorkRecordFile>(fileSystem, file)!.Records);

        Assert.Equal(identity.Current, record.ProcessStamp);
        Assert.Equal([sealedHere], record.Sealed);
    }

    /// <summary>The mode is required where nothing is said, and any word but the two it takes is a problem of the configuration.</summary>
    [Fact]
    public void TheMode_IsRequiredWhereNothingIsSaid_AndAnotherWordIsAProblem()
    {
        Assert.Equal(AgentIsolationMode.Required, AgentIsolationMode.Of(new HarnessConfig()));
        Assert.Equal(AgentIsolationMode.Preferred, AgentIsolationMode.Of(new HarnessConfig { AgentPolicy = new AgentPolicyConfig { Isolation = "preferred" } }));
        Assert.Null(AgentIsolationMode.Problem(new AgentPolicyConfig { Isolation = "required" }));
        Assert.Equal("agentPolicy.isolation 'Required' is none of: required, preferred", AgentIsolationMode.Problem(new AgentPolicyConfig { Isolation = "Required" }));
        Assert.Equal(
            ["agentPolicy.isolation 'off' is none of: required, preferred"],
            AgentPolicy.RuleProblems(new HarnessConfig { AgentPolicy = new AgentPolicyConfig { Isolation = "off" } }));
    }

    /// <summary>
    /// A child given an isolation is started by the mechanism's command line in its place - here one that adds a word -
    /// contained or not: one that is not starts through the step all the same, which becomes the mechanism.
    /// </summary>
    [Fact]
    public async Task AnIsolatedChild_IsStartedByTheMechanismsCommandLine_ContainedOrNot()
    {
        var runner = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram);
        var mechanism = new AddingMechanism();
        var request = TestHost.ChildRequest("echo-args", "a") with { Contained = true, Isolation = new ProcessIsolation(mechanism, IsolationProfile.Nothing) };

        var contained = await runner.RunAsync(request, Token);
        var notContained = await runner.RunAsync(request with { Contained = false }, Token);

        Assert.Equal((0, "[a]\n[inside]\n"), (contained.ExitCode, contained.StandardOutput.ReplaceLineEndings("\n")));
        Assert.Equal((0, "[a]\n[inside]\n"), (notContained.ExitCode, notContained.StandardOutput.ReplaceLineEndings("\n")));
    }

    /// <summary>
    /// A child of a mechanism that asks Landlock's scope is placed by a contained step told to enter it before it becomes
    /// the mechanism: on a Linux kernel without the scope the step refuses, saying it could not enter it, so no child runs
    /// with abstract sockets and signals open where the mechanism said they were scoped.
    /// </summary>
    [Fact]
    public async Task AScopedMechanismsChild_IsPlacedByAStepThatEntersLandlocksScope()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Landlock is Linux's.");

        var runner = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram);
        var request = TestHost.ChildRequest("echo-args", "a") with { Contained = true, Isolation = new ProcessIsolation(new AddingMechanism { Scoped = true }, IsolationProfile.Nothing) };

        if (Landlock.Version() >= Landlock.ScopedVersion)
        {
            Assert.Equal(0, (await runner.RunAsync(request, Token)).ExitCode);
            return;
        }

        var unscoped = await Assert.ThrowsAsync<ProgramStartException>(() => runner.RunAsync(request, Token));

        Assert.Contains("enter Landlock's scope of abstract sockets and signals", unscoped.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A Claude Code launch's whole process is kept from every place the user keeps credentials in that is there, as from
    /// the slots - a directory whole, a file alone - ssh's known_hosts and config read again inside its directory. A place
    /// that is not there, where nothing inside could make it, is not made: nothing of the user's home is changed.
    /// </summary>
    [Fact]
    public async Task ThePlacesTheUserKeepsCredentialsIn_AreHiddenLikeTheSlots_SshsKnownHostsAndConfigReadAgain()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var ssh = Directory.CreateDirectory(Path.Combine(home.Path, ".ssh")).FullName;
        var aws = Directory.CreateDirectory(Path.Combine(home.Path, ".aws")).FullName;
        var netrc = Path.Combine(home.Path, ".netrc");
        await File.WriteAllTextAsync(Path.Combine(ssh, "id_ed25519"), "secret", Token);
        await File.WriteAllTextAsync(Path.Combine(ssh, "known_hosts"), "known", Token);
        await File.WriteAllTextAsync(netrc, "secret", Token);
        var mechanism = new PassThroughMechanism();
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(mechanism)), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var credentials = UserCredentials.Of(config, home.Path, new HostPlatform().Current, _ => null, new SystemKept(null));

        using var isolated = await isolation.ForLaunchAsync(config, SideTaskPolicy.Ground(layout, config, HiddenGround.Of([], credentials)), kit.Main, SideTaskLayout.Of(layout, "one").Directory, Token);

        var slots = HarnessLayout.SecretSlotDirectoriesUnder(kit.Main).Where(Directory.Exists).Select(slot => new IsolatedPath(slot, Directory: true)).ToList();
        IReadOnlyList<IsolatedPath> hidden = [.. slots, new(ssh, Directory: true), new(aws, Directory: true), new(netrc, Directory: false), new IsolatedPath(Path.Combine(kit.Main, ".git", GitMirrors.PlaceName), Directory: true), new IsolatedPath(GitWorkRecords.LocksIn(AccountRoot(home.Path)), Directory: true)];

        Assert.Equal(hidden, isolated.ForClaudeCode!.Profile.Hidden);
        Assert.Equal([Path.Combine(ssh, "known_hosts"), Path.Combine(ssh, "config")], isolated.ForClaudeCode.Profile.Reopened);
        Assert.Equal(
            [".aws", ".netrc", ".ssh"],
            Directory.GetFileSystemEntries(home.Path).Where(entry => !IsolationProfile.Covers(entry, IsolationRoot(home.Path)) && !IsolationProfile.Covers(entry, AccountRoot(home.Path))).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A place agentPolicy.hiddenPlaces adds that is not there is made empty first where a command could make it - inside a
    /// tree the work writes - so nothing makes it inside and has it read outside later: a file where it is spelt as one, a
    /// directory where it ends with a separator; both are hidden.
    /// </summary>
    [Fact]
    public async Task AnAddedPlaceThatIsNotThere_IsMadeEmpty_WhereACommandCouldMakeIt()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var token = Path.Combine(kit.Main, "vault", "token");
        var keys = Path.Combine(kit.Main, "keys");
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { HiddenPlaces = [token, keys + Path.DirectorySeparatorChar] } };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        var ground = SideTaskPolicy.Ground(layout, config, HiddenGround.Of([], UserCredentials.Of(config, home.Path, new HostPlatform().Current, _ => null, new SystemKept(null))));

        using var isolated = await isolation.ForLaunchAsync(config, ground, kit.Main, SideTaskLayout.Of(layout, "one").Directory, Token);

        IsolatedPath[] mirror = [new IsolatedPath(Path.Combine(kit.Main, ".git", GitMirrors.PlaceName), Directory: true), new IsolatedPath(GitWorkRecords.LocksIn(AccountRoot(home.Path)), Directory: true)];

        Assert.Equal([new IsolatedPath(token, Directory: false), new IsolatedPath(keys, Directory: true), .. mirror], isolated.ForClaudeCode!.Profile.Hidden.TakeLast(2 + mirror.Length));
        Assert.Equal((string.Empty, true), (await File.ReadAllTextAsync(token, Token), Directory.Exists(keys)));
        Assert.Empty(Directory.GetFileSystemEntries(keys));
    }

    /// <summary>
    /// A place the user keeps credentials in that holds a tree the work runs over keeps it from any isolation - hiding it
    /// would hide the tree - saying which and the remedy.
    /// </summary>
    [Fact]
    public async Task APlaceTheUserKeepsCredentialsInThatHoldsATree_LeavesNoIsolation()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { HiddenPlaces = [temp.Path] } };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        var ground = SideTaskPolicy.Ground(layout, config, HiddenGround.Of([], UserCredentials.Of(config, home.Path, new HostPlatform().Current, _ => null, new SystemKept(null))));

        using var isolated = await isolation.ForLaunchAsync(config, ground, kit.Main, SideTaskLayout.Of(layout, "one").Directory, Token);

        Assert.Equal(
            (true,
                $"'{temp.Path}' is hidden as a place the user keeps credentials in, and holds '{kit.Main}', which the isolated work needs, so hiding it would hide that too",
                "keep the trees and the isolation's own directory outside it - a place agentPolicy.hiddenPlaces adds may be taken out of it"),
            (isolated.Mechanism is null, isolated.Record.None, isolated.Remedy));
    }

    /// <summary>
    /// A tool's variable that names a place the user keeps credentials in on a device that is no drive and no share - whose
    /// place no reader can tell - refuses every execution of the agents' work under either mode, whether a mechanism is
    /// there or not, for that place could be hidden by none: a leg's work and the repository's hooks alike, each refusal
    /// saying the variable, what it holds, and the remedy, and nothing recorded as run without the isolation. A launch's
    /// decision says the same and says no notice, for no launch of an agent over it begins (AgentRunner refuses its step);
    /// and what a pull or the serving host asks the isolation to keep its reads from is refused the same, with nothing read.
    /// </summary>
    [Theory]
    [InlineData(AgentIsolationMode.Required, true)]
    [InlineData(AgentIsolationMode.Preferred, true)]
    [InlineData(AgentIsolationMode.Required, false)]
    [InlineData(AgentIsolationMode.Preferred, false)]
    public async Task AVariableNamingAPlaceOnADeviceNoReaderCanTell_RefusesEveryExecutionUnderEitherMode(string mode, bool mechanism)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a device prefix.");

        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { Isolation = mode } };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        string? Variable(string name) => name == "GNUPGHOME" ? @"\\?\Volume{00000000-0000-0000-0000-000000000000}\gnupg" : null;
        var availability = mechanism ? IsolationAvailability.Of(new PassThroughMechanism()) : IsolationAvailability.None("bubblewrap is not here", "install it");
        var records = Path.Combine(home.Path, "records", GitWorkRecords.FileName);
        var pins = new GitDirectoryPins(new GitWorkRecords(kit.Harness.FileSystem, new ProcessIdentity(new HostPlatform()), records));
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(availability), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), Variable, pins);
        var ground = SideTaskPolicy.Ground(layout, config, HiddenGround.Of([], UserCredentials.Of(config, home.Path, new HostPlatform().Current, Variable, new SystemKept(null))));
        const string Why = @"GNUPGHOME names '\\?\Volume{00000000-0000-0000-0000-000000000000}\gnupg', on a device that is no drive and no share, whose place its text cannot tell, so GnuPG's private keys there cannot be hidden";
        const string Remedy = "set GNUPGHOME to a whole path on a drive or a share whose names Windows keeps as they are spelt before this tool starts, or unset it";

        using var isolated = await isolation.ForLaunchAsync(config, ground, kit.Main, SideTaskLayout.Of(layout, "one").Directory, Token);
        using var legs = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);
        using var hooks = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfHooks(config, kit.Main, kit.Main, sshAgent: false), kit.Main, Token);

        Assert.Equal((true, Why, Remedy, (string?)null), (isolated.Mechanism is null, isolated.Record.None, isolated.Remedy, isolated.Notice));
        Assert.Equal(
            (true, $"'step' is refused: {Why}, and under either mode of agentPolicy.isolation nothing the agents wrote is built, tested or run here; {Remedy}", (string?)null),
            (legs.Refused, legs.Refusal("'step'"), legs.Notice));
        Assert.Equal(
            (true, $"'step' is refused: {Why}, and under either mode of agentPolicy.isolation no hook of the repository's runs over the agents' work here; {Remedy}", (string?)null),
            (hooks.Refused, hooks.Refusal("'step'"), hooks.Notice));
        var pulled = await Assert.ThrowsAsync<HarnessException>(() => isolation.HiddenAsync(config, kit.Main, Token));
        Assert.Equal(
            (HarnessExit.Refused, $"Nothing is read out of what isolated work wrote: {Why}, and no read may reach a place the isolation hides; {Remedy}."),
            (pulled.ExitCode, pulled.Message));
        Assert.False(File.Exists(records));
    }

    /// <summary>
    /// A place the user keeps credentials in whose spellings cannot all be told - one in a home folder on another machine's
    /// share behind a mapped letter, whose root this account may not list, or one a link leads to a drive's folder this
    /// account may not list - can be hidden from nothing: the isolation's start refuses it under either mode, naming it and
    /// why, so no launch begins and no execution runs, and a pull - the host serving its copy here, or through a host's
    /// mounts - asks the isolation what it hides and is refused alike, before anything is read.
    /// </summary>
    [Theory]
    [InlineData("GH_CONFIG_DIR", @"H:\AppData\Roaming\GitHub CLI", @"\\fs\users$\u")]
    [InlineData("AWS_SHARED_CREDENTIALS_FILE", @"C:\Users\u\.aws\credentials", @"D:\sync")]
    public async Task APlaceWhoseSpellingsCannotAllBeTold_IsRefusedByTheIsolationsStart_AndByAPull(string variable, string place, string untold)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a place through a mapped letter and spells one by its short names.");

        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        string? Variable(string name) => name == variable ? place : null;
        const string Denied = "this account may not list the folder holding it";
        var windows = WindowsDouble.Disks();
        windows.Devices["H:"] = @"\Device\LanmanRedirector\;H:0000000000012345\fs\users$\u";
        windows.Untold[untold] = Denied;
        var files = new LinkedAt(kit.Harness.FileSystem, @"C:\Users\u\.aws", @"D:\sync\aws");
        var platform = new HomedPlatform(home.Path);
        var isolation = new AgentIsolation(
            new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())),
            kit.Harness.GitClient,
            files,
            platform,
            windows,
            new HiddenGroundReader(files, platform, keys: null, Variable));
        var ground = SideTaskPolicy.Ground(layout, config, HiddenGround.Of([], UserCredentials.Of(config, home.Path, new HostPlatform().Current, Variable, new SystemKept(null))));
        UnplacedPlace? unplaced = new(place, $"the short name of '{untold}', on the way to the hidden place '{place}', cannot be told: {Denied}", PlaceSpellings.Remedy);

        using var isolated = await isolation.ForLaunchAsync(config, ground, kit.Main, SideTaskLayout.Of(layout, "one").Directory, Token);
        using var legs = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);
        var pulled = await Assert.ThrowsAsync<HarnessException>(() => isolation.HiddenAsync(config, kit.Main, Token));

        Assert.Equal((true, unplaced, (string?)null), (isolated.Mechanism is null, isolated.Unplaced, isolated.Notice));
        Assert.Equal(
            (true, $"'step' is refused: {unplaced.Why}, and under either mode of agentPolicy.isolation nothing the agents wrote is built, tested or run here; {unplaced.Remedy}"),
            (legs.Refused, legs.Refusal("'step'")));
        Assert.Equal(
            (HarnessExit.Refused, $"Nothing is read out of what isolated work wrote: {unplaced.Why}, and no read may reach a place the isolation hides; {unplaced.Remedy}."),
            (pulled.ExitCode, pulled.Message));
    }

    /// <summary>
    /// The tool's executions of the agents' work are kept from the places the user keeps credentials in as a launch is -
    /// found in its own home and where a tool's variable moves one - and a push over ssh reaches the user's SSH agent
    /// inside ssh's hidden directory, named to it at its real spelling, while an execution that reaches no agent is named
    /// none and reaches none; the directory the mirrors' locks are kept in is hidden beside them.
    /// </summary>
    [Fact]
    public async Task AnExecution_IsKeptFromThePlacesTheUserKeepsCredentialsIn_AndAPushReachesTheAgentInsideOne()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var ssh = Directory.CreateDirectory(Path.Combine(home.Path, ".ssh")).FullName;
        var keys = Directory.CreateDirectory(Path.Combine(elsewhere.Path, "private-keys-v1.d")).FullName;
        var socket = Path.Combine(ssh, "agent.sock");
        await File.WriteAllTextAsync(socket, string.Empty, Token);
        var variables = new Dictionary<string, string>(StringComparer.Ordinal) { [AgentIsolation.SshAgentSocketVariable] = socket, ["GNUPGHOME"] = elsewhere.Path };
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), name => variables.GetValueOrDefault(name));

        using var push = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfHooks(config, kit.Main, kit.Main, sshAgent: true), kit.Main, Token);
        using var leg = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);

        foreach (var profile in new[] { push.Profile!, leg.Profile! })
        {
            Assert.Equal([new IsolatedPath(ssh, Directory: true), new IsolatedPath(keys, Directory: true), new IsolatedPath(GitWorkRecords.LocksIn(AccountRoot(home.Path)), Directory: true)], profile.Hidden.Where(place => !IsolationProfile.Covers(kit.Main, place.Path)));
            Assert.Equal([Path.Combine(ssh, "known_hosts"), Path.Combine(ssh, "config")], profile.Reopened.Where(place => IsolationProfile.Covers(ssh, place)));
        }

        Assert.Equal([socket], push.Profile!.Sockets);
        Assert.Equal(new KeyValuePair<string, string>(AgentIsolation.SshAgentSocketVariable, socket), push.Profile.Environment[^1]);
        Assert.Empty(leg.Profile!.Sockets);
        Assert.DoesNotContain(leg.Profile.Environment, variable => variable.Key == AgentIsolation.SshAgentSocketVariable);
    }

    /// <summary>
    /// An isolation given a reader of the hidden places reads this machine's environment through it alone - the user's SSH
    /// agent a push reaches is the one the reader's environment names - the only environment an isolation is given, so the
    /// places the user keeps credentials in and every other place the isolation reads are never read apart.
    /// </summary>
    [Fact]
    public async Task AnIsolationGivenAReaderOfTheHiddenPlaces_ReadsThisMachinesEnvironmentThroughIt()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var ssh = Directory.CreateDirectory(Path.Combine(home.Path, ".ssh")).FullName;
        var socket = Path.Combine(ssh, "agent.sock");
        await File.WriteAllTextAsync(socket, string.Empty, Token);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var platform = new HomedPlatform(home.Path);
        var mechanism = new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism()));
        var reader = new HiddenGroundReader(kit.Harness.FileSystem, platform, keys: null, name => name == AgentIsolation.SshAgentSocketVariable ? socket : null);
        var isolation = new AgentIsolation(mechanism, kit.Harness.GitClient, kit.Harness.FileSystem, platform, WindowsDouble.Disks(), hidden: reader);

        using var push = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfHooks(config, kit.Main, kit.Main, sshAgent: true), kit.Main, Token);

        Assert.Equal([socket], push.Profile!.Sockets);
        Assert.Equal(new KeyValuePair<string, string>(AgentIsolation.SshAgentSocketVariable, socket), push.Profile.Environment[^1]);
    }

    /// <summary>
    /// An operation's state of two hundred megabytes is hashed whole as it streams: left as it was, it is no change, and
    /// one byte more is. Red with <c>OperationStateBound</c>, which read a state past 64 MiB as unread - a text no other
    /// equals - so the decision said it changed when nothing did.
    /// </summary>
    [Fact]
    public async Task ATwoHundredMegabyteOperationState_IsHashed()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var git = Path.Combine(kit.Main, ".git");
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        var rebase = Directory.CreateDirectory(Path.Combine(git, "rebase-merge")).FullName;
        var todo = Path.Combine(rebase, "git-rebase-todo");

        using (var large = File.Create(todo))
        {
            large.SetLength(200L * 1024 * 1024);
        }

        using var leftAsItWas = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfHooks(config, kit.Main, kit.Main, sshAgent: false), kit.Main, Token);

        Assert.Null(await leftAsItWas.AfterwardAsync(Token));

        await File.AppendAllTextAsync(todo, "exec touch more\n", Token);

        Assert.StartsWith($"'{rebase}' changed while it ran", await leftAsItWas.AfterwardAsync(Token), StringComparison.Ordinal);
    }

    /// <summary>
    /// A main checkout's commondir is read whole, as git reads it - every line end at its end taken off, however many -
    /// so one naming itself after five thousand characters of them leads to itself, and the launch is held. Red with the
    /// 4,096-byte buffer, which read a longer file as leading elsewhere and left the launch with no isolation.
    /// </summary>
    [Fact]
    public async Task AFiveThousandCharacterCommondir_IsReadWhole()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var ground = SideTaskPolicy.Ground(layout, config, HiddenGround.None);
        var records = SideTaskLayout.Of(layout, "one").Directory;
        var pointer = Path.Combine(kit.Main, ".git", AgentIsolation.CommonDirectoryFile);
        AgentIsolation Isolation() => IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);

        await File.WriteAllTextAsync(pointer, AgentIsolation.ItsOwnDirectory + new string('\n', 5000), Token);
        using var named = await Isolation().ForLaunchAsync(config, ground, kit.Main, records, Token);

        Assert.Equal((false, "test"), (named.Mechanism is null, named.Mechanism?.Name));

        await File.WriteAllTextAsync(pointer, "/elsewhere/.git" + new string('\n', 5000), Token);
        using var planted = await Isolation().ForLaunchAsync(config, ground, kit.Main, records, Token);

        Assert.Null(planted.Mechanism);
    }

    /// <summary>
    /// The listing of a repository's replacements once the work has run is waited for to its end, however long git takes,
    /// and told while it is waited for - every five minutes, on the clock the isolation is given - never cut off at a
    /// limit. Red with <c>AfterwardLimit</c>, which ended the listing after a minute and told nothing while it waited.
    /// </summary>
    [Fact]
    public async Task ForEachRef_IsWaitedAndTold()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var ground = SideTaskPolicy.Ground(layout, config, HiddenGround.None);
        var records = SideTaskLayout.Of(layout, "one").Directory;
        var clock = new TimerClock();
        var holding = false;
        var listed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var git = new InterceptingGitClient(kit.Harness.GitClient)
        {
            // Once the launch is made, the listing git answers is held until the test lets it go: a git that takes long.
            // Held awaited, never by a thread: the thread that would be held may be the row's own, which lets it go.
            RunInstead = async (arguments, token) =>
            {
                if (Volatile.Read(ref holding) && arguments.Contains("for-each-ref"))
                {
                    await listed.Task.WaitAsync(token);
                }

                return null;
            },
        };
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), git, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null, clock: clock);
        var told = new System.Collections.Concurrent.ConcurrentQueue<DssHarness.Core.Waiting.WaitTold>();

        using var launched = await isolation.ForLaunchAsync(config, ground, kit.Main, records, Token);
        Volatile.Write(ref holding, true);
        var afterward = launched.AfterwardAsync(told.Enqueue, Token);

        await clock.WaitingAsync().WaitAsync(ClockDrive.Within, Token);
        Assert.Empty(told);

        clock.Advance(DssHarness.Core.Waiting.Waits.SaidEvery);
        await clock.WaitingAsync().WaitAsync(ClockDrive.Within, Token);
        listed.SetResult();

        Assert.Null(await afterward.WaitAsync(ClockDrive.Within, Token));
        Assert.Contains("git to list the replacements of", Assert.Single(told).Subject, StringComparison.Ordinal);
    }

    /// <summary>
    /// What the git listing a repository's replacements once the work has run said it left, as the caller's stop ended it, is
    /// raised on with that stop, past the wait on it, never a bare stop in its place. Red where the wait's stop is raised bare
    /// (AgentIsolation's look at the replacements, WaitEnd.Stopped).
    /// </summary>
    [Fact]
    public async Task AReplacementsListingTheCallersStopEnded_RaisesTheStopWithWhatItLeft()
    {
        const string Left = "'x.part-1', the temporary copy made for 'x', could not be removed: it is held";
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        var ground = SideTaskPolicy.Ground(layout, config, HiddenGround.None);
        var records = SideTaskLayout.Of(layout, "one").Directory;
        var holding = false;
        var git = new InterceptingGitClient(kit.Harness.GitClient)
        {
            // Once the launch is made, the listing runs until the caller's stop ends it, and leaves something on its way out.
            RunInstead = (arguments, token) => Volatile.Read(ref holding) && arguments.Contains("for-each-ref") ? StoppedAsync(token) : Task.FromResult<GitCommandResult?>(null),
        };
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), git, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        using var launched = await isolation.ForLaunchAsync(config, ground, kit.Main, records, Token);
        Volatile.Write(ref holding, true);
        var afterward = launched.AfterwardAsync(stop.Token);
        await stop.CancelAsync();

        var raised = await Assert.ThrowsAsync<StoppedLeavingException>(() => afterward);
        Assert.Equal((Left, (string?)null, stop.Token), (raised.Left, raised.Undone, raised.CancellationToken));

        static async Task<GitCommandResult?> StoppedAsync(CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            throw new StoppedLeavingException(Left, token);
        }
    }

    /// <summary>The isolation's own directory under a test's home, as this machine places it.</summary>
    private static string IsolationRoot(string home) => UserState.IsolationDirectory(home, new HostPlatform().Current, _ => null);

    /// <summary>The account's isolation directory where the account's home is <paramref name="home"/>: the places' locks and the launches' records.</summary>
    private static string AccountRoot(string home) => UserState.AccountIsolationDirectory(new HomedPlatform(home))!;

    /// <summary>A mechanism that hands the program its own words and one more.</summary>
    private sealed class AddingMechanism : IIsolationMechanism
    {
        public string Name => "adding";

        public string Version => "1";

        public bool HoldsEveryCase => true;

        public bool Scoped { get; init; }

        public string? Leaves => null;

        public bool HoldsAnAbsentFile => true;

        public string? AnchorCost => null;

        public bool OwnTemp => false;

        public IsolatedCommand Command(IsolationProfile profile, string program, IReadOnlyList<string> arguments)
            => new(program, [.. arguments, "inside"], [.. profile.Hidden.Select(place => place.Path)]);
    }

    /// <summary>
    /// Runs every program through <paramref name="inner"/>, and git's list of its configuration with its origins with
    /// <paramref name="also"/> printed after what git printed, as git would print one more entry of its own form.
    /// </summary>
    private sealed class ConfigurationAlso(IProcessRunner inner, string also) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var result = await inner.RunAsync(request, cancellationToken);

            return request.Arguments is ["config", "--list", "--show-origin", "--includes", "-z"]
                ? result with { StandardOutput = result.StandardOutput + also }
                : result;
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>The machine's file system, keeping every path it was asked to open for reading.</summary>
    private sealed class OpeningFileSystem(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Every path opened for reading, in order.</summary>
        public List<string> OpenedFiles { get; } = [];

        public override Stream OpenRead(string path)
        {
            OpenedFiles.Add(path);
            return base.OpenRead(path);
        }
    }

    /// <summary>A file system that finds every name in any case, as a Windows drive under WSL does.</summary>
    private sealed class FoldingFileSystem(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override bool DirectoryExists(string path) => base.DirectoryExists(path) || base.DirectoryExists(Turned(path));

        public override bool FileExists(string path) => base.FileExists(path) || base.FileExists(Turned(path));

        /// <summary>The path with every letter of its last name's case turned.</summary>
        private static string Turned(string path)
            => Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, new string([.. Path.GetFileName(path).Select(letter => char.IsUpper(letter) ? char.ToLowerInvariant(letter) : char.ToUpperInvariant(letter))]));
    }

    /// <summary>
    /// This machine's files as a WSL distribution has them: the drive <c>C:</c> mounted at the first of
    /// <paramref name="points"/>, its <c>Users</c> at the second and the drive <c>D:</c> at the third, every name below one
    /// found in any case.
    /// </summary>
    internal sealed class WindowsDrive(IFileSystem inner, params string[] points) : PassThroughFileSystem(inner)
    {
        /// <summary>What the table of mounts is read as, from what it says.</summary>
        public Func<string, string> Table { get; set; } = table => table;

        /// <summary>The place of the Windows machine mounted at each point, in their order; the drives and the folder this double says where left out.</summary>
        public IReadOnlyList<string> Places { get; init; } = [@"C:\", @"C:\Users", @"D:\"];

        /// <summary>A directory whose names tell letter case apart, as Windows lets one; none where null.</summary>
        public string? TellsCaseApart { get; set; }

        /// <summary>An entry this process may not look at, nor read as a link: asking what it is fails; none where null.</summary>
        public string? Unread { get; set; }

        public override Stream OpenRead(string path) => path == WindowsDriveMounts.MountsFile ? Reading(Table(Mounts())) : base.OpenRead(path);

        public override string? SymbolicLinkTarget(string path) => path == Unread ? throw Denied() : base.SymbolicLinkTarget(path);

        public override PathKind KindOf(string path) => path == Unread && !base.IsLink(path) ? throw Denied() : base.KindOf(path);

        private static UnauthorizedAccessException Denied() => new("Access to the path is denied.");

        public override bool DirectoryExists(string path) => base.DirectoryExists(path) || (Folds(path) && base.DirectoryExists(Turned(path)));

        public override bool FileExists(string path) => base.FileExists(path) || (Folds(path) && base.FileExists(Turned(path)));

        private bool Folds(string path) => path != Unread && Path.GetDirectoryName(path) is { } above && above != TellsCaseApart && points.Any(point => IsolationProfile.Covers(point, above));

        private string Mounts()
        {
            return "25 1 8:32 / / rw,relatime - ext4 /dev/sdc rw\n"
                + string.Concat(points.Select((point, at) => $"{50 + at} 25 0:{50 + at} / {point} rw,noatime - 9p {Places[at].Replace(@"\", @"\134", StringComparison.Ordinal)} rw,aname=drvfs;path={Places[at]}\n"));
        }

        private static string Turned(string path)
            => Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, new string([.. Path.GetFileName(path).Select(letter => char.IsUpper(letter) ? char.ToLowerInvariant(letter) : char.ToUpperInvariant(letter))]));
    }

    /// <summary>This machine's files, where every place below <paramref name="link"/> is opened through a link leading to <paramref name="target"/>.</summary>
    private sealed class LinkedAt(IFileSystem inner, string link, string target) : PassThroughFileSystem(inner)
    {
        public override string FinalPathAt(string directory)
            => directory.StartsWith(link, StringComparison.OrdinalIgnoreCase) ? target + directory[link.Length..] : base.FinalPathAt(directory);
    }
}
