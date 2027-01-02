using System.Security.Cryptography;
using System.Text;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// A leg tool's call's commit of the tree's .harness-config, as its copy holds it - one copy for each address of it
/// (<see cref="CommittedHarness.AddressOf"/>), in the run's own place (<see cref="CommittedHarness.MaterializeAsync"/>):
/// every file as the commit holds it, whatever the tree holds since; a
/// link followed by the one rule of a link of the actions directory, or refused naming it a link; what a run in the tree
/// reads in its place; and what a copy of the tree is given of it.
/// </summary>
public sealed class CommittedHarnessTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly string Worktrees = new HarnessConfig().Worktrees.Root;

    /// <summary>What a write-out that is to leave nothing is handed to say what it left: failing where it is asked.</summary>
    private static void NeverLeft(string left) => Assert.Fail($"nothing was to be left, but: {left}");

    /// <summary>A step a path is read for, as a refusal of one names it.</summary>
    private const string Step = "Step 'make' of runner 'corpus'";

    /// <summary>A build a path is read for, as a refusal of one names it.</summary>
    private const string Build = "The build of leg 'native'";

    /// <summary>What of a build's names a path read for it, as a refusal of one names it.</summary>
    private const string By = "its CMAKE_TOOLCHAIN_FILE";

    /// <summary>
    /// A file in a credential slot spelt otherwise, as a file system may take it for the slot, is never told to be committed,
    /// and one a commit holds is left out of its copy, on any system.
    /// </summary>
    /// <param name="slot">The slot's name, spelt otherwise.</param>
    [Theory]
    [InlineData("SSHITEMS")]
    [InlineData("\u017f\u017fhItems")]
    public async Task AFileInASlotSpeltOtherwise_IsNeverAskedToBeCommitted_NorWrittenOut(string slot)
    {
        var file = $".harness-config/{slot}/mine/.env";

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        await harness.CommitAllAsync(temp.Path, "config", Token);
        temp.WriteFile(file, "HOST=example.invalid\n");
        await harness.RunGitAsync(temp.Path, ["add", "--force", "--", file], Token);

        Assert.Null(await HarnessConfigAtHead.RefusalAsync(harness.GitClient, temp.Path, Worktrees, "a run", Token));

        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "slot"], Token);

        var store = temp.Beside("committed-");

        try
        {
            var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
            var committed = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, CommittedHarness.Build, NeverLeft, Token);

            Assert.True(File.Exists(Path.Combine(committed.Root, ".harness-config", "config.json")));
            Assert.DoesNotContain(Directory.GetFiles(committed.Root, "*", SearchOption.AllDirectories), written => written.EndsWith(".env", StringComparison.Ordinal));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
        }
    }

    /// <summary>
    /// Every file of the commit's .harness-config is written out as the commit holds it - the configuration, read there, an
    /// action and a file beside it - never as the tree holds it since; and a link the commit holds inside the actions
    /// directory is followed as the tree's reader follows one: a link to a file written once in the link's place, a link to
    /// a directory written nowhere and read through where it leads - by a run's path and by the reader of an action alike.
    /// Red where the configuration is read from the tree (CommittedHarness.MaterializeAsync), a link is written as its own
    /// text (CommittedHarness.Written), or a path through a link is read where nothing was written (CommittedHarness.Through).
    /// </summary>
    [Fact]
    public async Task EachFileOfTheCommit_IsWrittenOutAsItHoldsIt_AndALinkInsideTheActionsDirectory_IsFollowed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var actions = Path.Combine(temp.Path, ".harness-config", "runner", "actions");

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        Directory.CreateDirectory(Path.Combine(actions, "common"));
        await File.WriteAllTextAsync(Path.Combine(actions, "common", "build.yml"), "committed build\n", Token);
        await File.WriteAllTextAsync(Path.Combine(actions, "common", "tool.txt"), "committed tool\n", Token);
        await harness.CommitAllAsync(temp.Path, "actions", Token);
        await LinkAsync(harness, temp, ".harness-config/runner/actions/ci", "common");
        await LinkAsync(harness, temp, ".harness-config/runner/actions/common/again.yml", "build.yml");
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "links"], Token);

        var head = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token))!;
        var configFile = Path.Combine(temp.Path, ".harness-config", "config.json");
        var config = await File.ReadAllTextAsync(configFile, Token);
        var store = new JsonConfigStore(harness.FileSystem);
        var changed = store.Load(configFile);

        // Written since the commit: a file beside an action, and the configuration.
        await File.WriteAllTextAsync(Path.Combine(actions, "common", "tool.txt"), "written since\n", Token);
        changed.PredefinedRunners["late"] = new RunnerConfig { Action = "common/build.yml" };
        store.Save(configFile, changed);

        var root = temp.Beside("committed-");

        try
        {
            var committed = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!, Worktrees, root, CommittedHarness.Build, NeverLeft, Token);
            var written = Path.Combine(committed.Root, ".harness-config", "runner", "actions");

            Assert.Equal((temp.Path, head, Path.Combine(root, await AddressAsync(harness, temp.Path, head, Worktrees))), (committed.Tree, committed.Commit, committed.Root));
            Assert.Equal(config, await File.ReadAllTextAsync(Path.Combine(committed.Root, ".harness-config", "config.json"), Token));
            Assert.Empty(committed.Config.PredefinedRunners);
            // init's keep file is the commit's too, so it is written out as the commit holds it.
            Assert.Equal(
                [
                    (HarnessLayout.GitKeepFileName, string.Empty),
                    ("common/again.yml", "committed build\n"),
                    ("common/build.yml", "committed build\n"),
                    ("common/tool.txt", "committed tool\n"),
                ],
                Directory.GetFiles(written, "*", SearchOption.AllDirectories)
                    .Select(file => (Path.GetRelativePath(written, file).Replace(Path.DirectorySeparatorChar, '/'), File.ReadAllText(file)))
                    .OrderBy(file => file.Item1, StringComparer.Ordinal));
            Assert.Equal(
                (Path.Combine(written, "common", "tool.txt"), Path.Combine(written, "common", "build.yml")),
                (HandedToTheBuild(committed, Path.Combine(actions, "ci", "tool.txt")), committed.ActionAt(Path.Combine(written, "ci", "again.yml"))));
        }
        finally
        {
            SyncKit.DeleteIfPresent(root);
        }
    }

    /// <summary>
    /// Legs read from a commit are held to what that commit's configuration leaves out inside an isolation, whatever the tree's file holds by then: red where the file is
    /// asked, which an agent puts back as it was once its commit holds the list.
    /// </summary>
    [Fact]
    public async Task LegsReadFromACommit_AreHeldToWhatItsConfigurationLeavesOut_NotToTheTreesFile()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        static HarnessConfig Of(params List<string> left) => new()
        {
            Projects = [new ProjectConfig { Name = "main", Type = "cmake", Test = new TestConfig { All = new TestInvocation { Runner = "ctest", SuccessPattern = "ok", ExcludeArg = "-LE", ExcludeJoin = "|", OwnIsolation = left } } }],
            BuildConfigs = { ["debug"] = new BuildConfiguration { CmakeBuildType = "Debug" } },
            Legs = new() { ["plain"] = new LegConfig { Os = "windows", Processor = "x86_64", Config = "debug", Project = "main" } },
        };
        await harness.InitializeHarnessAsync(temp.Path, Token, Of("*.RedTests"));
        await harness.CommitAllAsync(temp.Path, "leaves out more", Token);
        var root = temp.Beside("committed-");

        try
        {
            var committed = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!, Worktrees, root, CommittedHarness.Build, NeverLeft, Token);
            var store = new JsonConfigStore(harness.FileSystem);
            store.Save(Path.Combine(temp.Path, ".harness-config", "config.json"), Of());
            var started = 0;
            var legs = new FlowStepLegs(harness.FileSystem, harness.Output, harness.ChildSessions, new TestIsolation(), configs: store);
            var request = new FlowStepLegsRequest(Of(), temp.Path, temp.Path, temp.Combine("step"), temp.Combine("step"), RedLogs: false, "'checks'", "test") { Committed = committed };

            var ran = await legs.RunAsync(request, watch: null, (_, _) => { started++; return Task.FromResult<LegRunResult>(null!); }, Token);

            Assert.Contains("leave out '*.RedTests' (leg 'plain')", ran.Refusal, StringComparison.Ordinal);
            Assert.Equal(0, started);
        }
        finally
        {
            SyncKit.DeleteIfPresent(root);
        }
    }

    /// <summary>
    /// Each file of the commit is written out able to run where the commit holds it so, and not where it does not - at its
    /// own name and at each place a link to it is written - so a committed script a step starts runs on Linux and macOS as
    /// in the tree. Red where the bit of a file's first place, or of a place a link to it is written at, is not the
    /// commit's (CommittedHarness.MaterializeAsync).
    /// </summary>
    [Fact]
    public async Task AFileTheCommitHoldsExecutable_IsWrittenOutExecutable_AtEveryPlace()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var bench = Path.Combine(".harness-config", "runner", "actions", "bench");

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(bench, "run.sh"), "echo run\n");
        temp.WriteFile(Path.Combine(bench, "notes.txt"), "notes\n");
        await harness.RunGitAsync(temp.Path, ["add", "-A"], Token);
        await harness.RunGitAsync(temp.Path, ["update-index", "--chmod=+x", "--", ".harness-config/runner/actions/bench/run.sh"], Token);
        await LinkAsync(harness, temp, ".harness-config/runner/actions/bench/again.sh", "run.sh");
        await LinkAsync(harness, temp, ".harness-config/runner/actions/bench/more.txt", "notes.txt");
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "bench"], Token);

        var permissions = new RecordingPermissions(harness.FilePermissions);
        var root = temp.Beside("committed-");

        try
        {
            var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;

            await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, permissions, head, Worktrees, root, CommittedHarness.Build, NeverLeft, Token);

            // Each set where it is written, in the copy's part before it is moved into place.
            Assert.Equal(
                [("again.sh", true), ("more.txt", false), ("notes.txt", false), ("run.sh", true)],
                permissions.Executable
                    .Where(place => place.Key.StartsWith(root, StringComparison.Ordinal)
                        && Path.GetDirectoryName(place.Key)!.EndsWith(Path.DirectorySeparatorChar + bench, StringComparison.Ordinal))
                    .Select(place => (Path.GetFileName(place.Key), place.Value))
                    .OrderBy(place => place.Item1, StringComparer.Ordinal));
        }
        finally
        {
            SyncKit.DeleteIfPresent(root);
        }
    }

    /// <summary>
    /// A name the commit holds that is not in UTF-8 opens no file here: it is never written out, and it refuses the runner
    /// whose action's directory holds it alone, by the one wording of such a name - never every runner, and never git's
    /// words of a repository to check. Red where the name is read as any other (CommittedHarness.MaterializeAsync).
    /// </summary>
    [Fact]
    public async Task ANameTheCommitHoldsNotInUtf8_IsNeverWrittenOut_AndRefusesTheRunnerWhoseActionHoldsItAlone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var actions = Path.Combine(".harness-config", "runner", "actions");

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(actions, "bench", "bench.yml"), "bench\n");
        temp.WriteFile(Path.Combine(actions, "other", "other.yml"), "other\n");
        await harness.RunGitAsync(temp.Path, ["add", "-A"], Token);
        await harness.StageAsync(temp.Path, "\".harness-config/runner/actions/bench/caf\\351.sh\"", "echo\n", Token);
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "bench"], Token);

        var root = temp.Beside("committed-");

        try
        {
            var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
            var committed = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, root, CommittedHarness.Build, NeverLeft, Token);
            var written = Path.Combine(committed.Root, actions);

            var refused = Assert.Throws<HarnessException>(() => committed.ActionAt(Path.Combine(written, "bench", "bench.yml")));

            Assert.Equal(
                (HarnessExit.ConfigInvalid,
                    @"'.harness-config/runner/actions/bench/caf\351.sh' is not named in UTF-8: each \ooo in it is a byte of the name that "
                        + $"is not, as git quotes it. This tool opens a file only by a UTF-8 name, so it is not written out of {head.Named}, "
                        + "and a runner whose action's directory holds it is refused. Rename it in UTF-8."),
                (refused.ExitCode, refused.Message));
            Assert.Equal(Path.Combine(written, "other", "other.yml"), committed.ActionAt(Path.Combine(written, "other", "other.yml")));
            Assert.Equal([HarnessLayout.GitKeepFileName, "bench/bench.yml", "other/other.yml"], Directory.GetFiles(written, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(written, file).Replace(Path.DirectorySeparatorChar, '/'))
                .Order(StringComparer.Ordinal));
        }
        finally
        {
            SyncKit.DeleteIfPresent(root);
        }
    }

    /// <summary>
    /// The commit a leg tool reads is taken with the tree as git names the top of its work tree - the spelling every leg's
    /// tree has, each link on its way resolved where git resolves it - never as its caller spelled it, so a tree reached
    /// through a link has its .harness-config read from the commit. Red where the tree is taken as its caller spelled it
    /// (HarnessConfigAtHead.HeadAsync).
    /// </summary>
    [Fact]
    public async Task TheCommitsTree_IsTakenAsGitNamesTheTopOfItsWorkTree_NeverAsItsCallerSpelledIt()
    {
        var linked = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "linked", "orch", "agent"));
        var resolved = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "elsewhere", "orch", "agent"));
        var git = Substitute.For<IGitClient>();

        git.GetWorkTreeTopAsync(linked, Arg.Any<CancellationToken>()).Returns(Task.FromResult<string?>(resolved));
        git.ResolveCommitAsync(linked, "HEAD", Arg.Any<CancellationToken>()).Returns(Task.FromResult<string?>("c0"));

        var head = await HarnessConfigAtHead.HeadAsync(git, linked, HeadTaken.AsTheCallBegan, Token);

        Assert.NotNull(head);
        Assert.Equal(
            (resolved, "c0", "the commit c0 the tree's HEAD named as the call began, before its check"),
            (head.Tree, head.Commit, head.Named));
    }

    /// <summary>
    /// A tree reached through a link - a worktrees root that links to another disk - is the tree its commit is of: the
    /// commit's tree is the one every leg's run works in, as git names it there, so each path its legs name in its
    /// .harness-config is read from the commit written out, never from the working tree. Red where the commit's tree is the
    /// link's spelling (HarnessConfigAtHead.HeadAsync) on a system whose git resolves the link.
    /// </summary>
    [Fact]
    public async Task ATreeReachedThroughALink_HasItsHarnessConfigReadFromTheCommit_WhereItsLegsNameIt()
    {
        using var real = new TempDirectory();
        using var links = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(real.Path, Token, new HarnessConfig());
        real.WriteFile(Path.Combine(".harness-config", "runner", "actions", "bench", "tool.sh"), "committed\n");
        await harness.CommitAllAsync(real.Path, "bench", Token);

        var linked = links.Combine("tree");
        TestLinks.DirectoryLink(linked, real.Path);

        var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, linked, HeadTaken.AsTheCallBegan, Token))!;
        var legs = (await harness.GitClient.GetRepositoryRootAsync(linked, Token))!;
        var root = links.Combine("committed");
        var committed = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, root, CommittedHarness.Build, NeverLeft, Token);

        Assert.Equal(legs, committed.Tree);
        Assert.Equal(
            Path.Combine(committed.Root, ".harness-config", "runner", "actions", "bench", "tool.sh"),
            HandedToTheBuild(committed, Path.Combine(legs, ".harness-config", "runner", "actions", "bench", "tool.sh")));
    }

    /// <summary>
    /// A link the commit holds outside the actions directory, or one there that leads out of it - or to it, or nowhere the
    /// commit holds anything, or back around the links it is reached through - is refused by the one rule of a link
    /// (ActionPath.Leads), naming it a link and what it holds: never read as a file whose text is a path, nor as one the
    /// commit does not hold; and it refuses the runner whose action's directory holds it alone, the commit written out
    /// whole. Red where a link is followed out of the directory (ActionPath.Leads), not refused at all
    /// (CommittedHarness.Written), or refusing nothing an action reads (CommittedHarness.ActionAt).
    /// </summary>
    [Theory]
    [InlineData(".harness-config/notes.txt", "config.json", "lies outside the actions directory", false)]
    [InlineData(".harness-config/runner/actions/bench/out.yml", "../../config.json", "leads out of the actions directory, or to it", true)]
    [InlineData(".harness-config/runner/actions/bench/up", "..", "leads out of the actions directory, or to it", true)]
    [InlineData(".harness-config/runner/actions/bench/gone.yml", "nothing.yml", "leads to nothing the commit holds", true)]
    [InlineData(".harness-config/runner/actions/bench/loop", "loop", "leads back around the links it is reached through", true)]
    public async Task ALinkOutsideTheActionsDirectory_OrLeadingOutOfIt_OrNowhere_OrAround_IsRefused_NamingItALink(string link, string target, string why, bool held)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var bench = Path.Combine(temp.Path, ".harness-config", "runner", "actions", "bench");

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        Directory.CreateDirectory(bench);
        await File.WriteAllTextAsync(Path.Combine(bench, "bench.yml"), "name: bench\n", Token);
        await harness.CommitAllAsync(temp.Path, "bench", Token);
        await LinkAsync(harness, temp, link, target);
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "link"], Token);

        var head = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token))!;
        var root = temp.Beside("committed-");

        try
        {
            var committed = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!, Worktrees, root, CommittedHarness.Build, NeverLeft, Token);
            var said = $"'{link}' is a link to '{target}' in the commit {head}, and it {why}. A link is followed only inside the "
                + "actions directory, to a file or a directory the commit holds there, so that what a reviewer reads there is what runs: "
                + "commit the file itself.";
            var action = Path.Combine(committed.ActionsDirectory, "bench", "bench.yml");

            var only = Assert.Single(committed.Refused);

            Assert.Equal((link, said), (only.Key, only.Value));

            if (held)
            {
                var refused = Assert.Throws<HarnessException>(() => committed.ActionAt(action));

                Assert.Equal((HarnessExit.ConfigInvalid, said), (refused.ExitCode, refused.Message));
            }
            else
            {
                Assert.Equal(action, committed.ActionAt(action));
            }
        }
        finally
        {
            SyncKit.DeleteIfPresent(root);
        }
    }

    /// <summary>
    /// A link whose text climbs by '..' after a link on its way, and a path that does, lead where the tree's reader leads
    /// them on this machine: on Linux and macOS each '..' taken where the walk then stands, after the link before it is
    /// followed (actions/lib to deep/inner, so lib/.. is deep); on Windows taken off with the name before it, as Windows
    /// does - and a path a link of the commit leads out of the directory, the place that link leads to in the tree, never
    /// the tree's link of that name. Red on Linux and macOS where a '..' is taken off as text before the links before it are
    /// followed (LinkPaths.Way, CommittedHarness.Written's walk, LinkPaths.NamesBelow, CommittedHarness.Through), or a path
    /// led out of the directory is handed as it is spelt (CommittedHarness.HandedToTheBuild).
    /// </summary>
    [Fact]
    public async Task ADotDotAfterALinkOfTheCommit_LeadsWhereTheTreesReaderLeadsIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var actions = Path.Combine(temp.Path, ".harness-config", "runner", "actions");

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(actions, "deep", "inner", "keep.txt"), "keep\n");
        temp.WriteFile(Path.Combine(actions, "deep", "shared.yml"), "name: deep\n");
        temp.WriteFile(Path.Combine(actions, "shared.yml"), "name: top\n");
        await harness.CommitAllAsync(temp.Path, "actions", Token);
        await LinkAsync(harness, temp, ".harness-config/runner/actions/lib", "deep/inner");
        await LinkAsync(harness, temp, ".harness-config/runner/actions/a/a.yml", "../lib/../shared.yml");
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "links"], Token);

        var root = temp.Beside("committed-");

        try
        {
            var committed = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!, Worktrees, root, CommittedHarness.Build, NeverLeft, Token);
            var lib = Path.Combine(committed.Tree, ".harness-config", "runner", "actions", "lib");
            var outside = Path.Combine(lib, "..", "..", "..", "..", "..", "src", "x.txt");
            var (text, place, led) = OperatingSystem.IsWindows()
                ? ("name: top\n", Path.Combine(committed.ActionsDirectory, "shared.yml"), outside)
                : ("name: deep\n", Path.Combine(committed.ActionsDirectory, "deep", "shared.yml"), Path.Combine(committed.Tree, "src", "x.txt"));

            Assert.Empty(committed.Refused);
            Assert.Equal(
                (text, place, led),
                (await File.ReadAllTextAsync(Path.Combine(committed.ActionsDirectory, "a", "a.yml"), Token),
                    HandedToTheBuild(committed, Path.Combine(lib, "..", "shared.yml")),
                    HandedToTheBuild(committed, outside)));
        }
        finally
        {
            SyncKit.DeleteIfPresent(root);
        }
    }

    /// <summary>
    /// A call whose commit's copy is kept but cannot be read - its config.json held by another program - runs nothing,
    /// refused saying the copy could not be read, where it is, never that it could not be written out, for nothing was
    /// written. Red where a failed read of the copy is worded as a failed write (CommittedHarness.WrittenOutAsync).
    /// </summary>
    [Fact]
    public async Task ACallWhoseKeptCopyCannotBeRead_IsRefusedSayingSo_NeverAsAWriteThatFailed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        await harness.CommitAllAsync(temp.Path, "harness", Token);

        var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
        var store = temp.Beside("committed-");

        try
        {
            var (first, _) = await CommittedHarness.WrittenOutAsync(
                harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, own: null, "the measure call 'm1' of 'implement'", NeverLeft, Token);
            var held = new HeldFile(harness.FileSystem, store, "config.json");
            var (second, refusal) = await CommittedHarness.WrittenOutAsync(
                harness.GitClient, held, harness.FilePermissions, head, Worktrees, store, own: null, "the measure call 'm2' of 'implement'", NeverLeft, Token);

            Assert.Equal(
                ((CommittedHarness?)null, $"the measure call 'm2' of 'implement' reads .harness-config as {head.Named} holds it, from its copy at "
                    + $"'{first!.Root}', which could not be read: The file is held by another program. Nothing was run.", 0),
                (second, refusal, held.Writes));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
        }
    }

    /// <summary>
    /// A configuration the commit holds as a link - refused, as every link outside the actions directory is - refuses the
    /// call in the link's own words, never as a file the commit lacks. Red where a refused configuration is said as none
    /// (CommittedHarness.MaterializeAsync).
    /// </summary>
    [Fact]
    public async Task AConfigurationTheCommitHoldsAsALink_RefusesTheCallInTheLinksWords()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        const string Link = ".harness-config/config.json";

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "notes.txt"), "notes", Token);
        await harness.CommitAllAsync(temp.Path, "notes", Token);
        await LinkAsync(harness, temp, Link, "elsewhere.json");
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "link"], Token);

        var head = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token))!;
        var root = temp.Beside("committed-");

        try
        {
            var (committed, refusal) = await CommittedHarness.WrittenOutAsync(
                harness.GitClient,
                harness.FileSystem,
                harness.FilePermissions,
                (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!,
                Worktrees,
                root,
                own: null,
                "the measure call 'm1' of 'implement'", NeverLeft,
                Token);

            Assert.Equal(
                ((CommittedHarness?)null, $"'{Link}' is a link to 'elsewhere.json' in the commit {head}, and it lies outside the actions directory. "
                    + "A link is followed only inside the actions directory, to a file or a directory the commit holds there, so that what a "
                    + "reviewer reads there is what runs: commit the file itself."),
                (committed, refusal));
        }
        finally
        {
            SyncKit.DeleteIfPresent(root);
        }
    }

    /// <summary>
    /// What a run in the tree reads in place of a path: the same path under the commit's copy where it lies in the
    /// tree's .harness-config - the directory itself, a script beside an action - and every other path, and a program's
    /// bare name, as it is; and a place the tool writes or keeps there - a credential slot, a run's records, an action's
    /// own build directory, the worktrees root - as it is, the tree's, which no commit holds, an action's build directory
    /// reached by another case of its way among them where paths are compared without case. Red where a path in the directory is read from the
    /// tree (CommittedHarness.HandedToTheBuild), where a kept place is read from the commit (CommittedHarness.Kept), or where its case
    /// is compared exactly by such a machine (HarnessDirectorySync.IsRunState).
    /// </summary>
    [Fact]
    public void APathInTheTreesHarnessConfig_IsReadFromTheCommit_AndEveryOtherAsItIs()
    {
        var tree = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "tree"));
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "records", "committed"));
        var committed = CommittedHarness.Of(tree, "c0", root, new HarnessConfig(), Worktrees, new HarnessFactory().Platform.PathComparison);
        var script = Path.Combine(tree, ".harness-config", "runner", "actions", "bench", "tool.sh");
        string[] kept =
        [
            Path.Combine(tree, ".harness-config", "runner", ".env", "x.env"),
            Path.Combine(tree, ".harness-config", "runs", "r", "x"),
            Path.Combine(tree, ".harness-config", "runner", "actions", "bench", "build", "r", "l", "s"),
            Path.Combine(tree, ".harness-config", "worktrees", "w"),
        ];
        var miscased = Path.Combine(tree, ".harness-config", "Runner", "Actions", "bench", "build", "r");

        Assert.Equal(
            [Path.Combine(root, ".harness-config"), Path.Combine(root, ".harness-config", "runner", "actions", "bench", "tool.sh"), Path.Combine(tree, "src", "a.c"), "dotnet", .. kept],
            [HandedToTheBuild(committed, Path.Combine(tree, ".harness-config")), HandedToTheBuild(committed, script), HandedToTheBuild(committed, Path.Combine(tree, "src", "a.c")), HandedToTheBuild(committed, "dotnet"), .. kept.Select(path => HandedToTheBuild(committed, path))]);

        // By the comparison of the machine it was written out on, which it carries: one that takes a case for another.
        Assert.Equal(miscased, HandedToTheBuild(CommittedHarness.Of(tree, "c0", root, new HarnessConfig(), Worktrees, StringComparison.OrdinalIgnoreCase), miscased));
    }

    /// <summary>
    /// A path ending in a separator is read as one that does not: one naming no place in the tree's .harness-config - a
    /// directory of the tree, an option or an address read from the tree's top, a place the tool keeps there - exactly as
    /// written, and one naming a place there - the directory itself, a directory in it, a file in it - at the commit's place,
    /// the separator kept, so a program reads the commit's directory, and fails on its file as it would on the tree's. Red
    /// where a path ending in a separator is read as a path of the tree, for its walked name never matches its spelling
    /// (CommittedHarness.HandedToTheBuild, by the walk's CommittedHarness.Reach), or where the separator is dropped
    /// (CommittedHarness.Spelt).
    /// </summary>
    [Fact]
    public void APathEndingInASeparator_IsReadAsWritten_OrAtTheCommitsPlace_TheSeparatorKept()
    {
        var tree = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "tree"));
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "records", "committed"));
        var committed = CommittedHarness.Of(tree, "c0", root, new HarnessConfig(), Worktrees, new HarnessFactory().Platform.PathComparison);
        var separator = Path.DirectorySeparatorChar;
        string[] asWritten =
        [
            Path.Combine(tree, "scripts") + separator,
            Path.Combine(tree, "--output=out") + separator,
            Path.Combine(tree, "http:", "localhost:5000") + separator,
            Path.Combine(tree, ".harness-config", "runs") + separator,
            tree + separator,
        ];

        Assert.Equal(
            [
                .. asWritten,
                Path.Combine(root, ".harness-config") + separator,
                Path.Combine(root, ".harness-config", "tools") + separator,
                Path.Combine(root, ".harness-config", "tools", "tool.txt") + separator,
            ],
            [
                .. asWritten.Select(path => HandedToTheBuild(committed, path)),
                HandedToTheBuild(committed, Path.Combine(tree, ".harness-config") + separator),
                HandedToTheBuild(committed, Path.Combine(tree, ".harness-config", "tools") + separator),
                HandedToTheBuild(committed, Path.Combine(tree, ".harness-config", "tools", "tool.txt") + separator),
            ]);
    }

    /// <summary>
    /// A place the tool keeps in the tree's .harness-config - an action's own build directory - reached through a link of
    /// the commit to a directory is the place that link leads to in the tree, as a path a link leads out of the directory
    /// is: never the tree's link of that name, which is not what the commit holds. Red where a kept place is read as it is
    /// spelt, through the tree's link (CommittedHarness.HandedToTheBuild, by the walk's CommittedHarness.Reach).
    /// </summary>
    [Fact]
    public void AKeptPlaceReachedThroughALinkOfTheCommit_IsThePlaceTheLinkLeadsToInTheTree()
    {
        var tree = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "tree"));
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "records", "committed"));
        var committed = CommittedHarness.Of(
            tree,
            "c0",
            root,
            new HarnessConfig(),
            Worktrees,
            new HarnessFactory().Platform.PathComparison,
            followed: new Dictionary<string, string>(StringComparer.Ordinal) { [".harness-config/runner/actions/lib"] = ".harness-config/runner/actions/deep" });
        var actions = Path.Combine(tree, ".harness-config", "runner", "actions");

        Assert.Equal(
            (Path.Combine(actions, "deep", "build", "r", "out.txt"), Path.Combine(root, ".harness-config", "runner", "actions", "deep", "tool.sh")),
            (HandedToTheBuild(committed, Path.Combine(actions, "lib", "build", "r", "out.txt")), HandedToTheBuild(committed, Path.Combine(actions, "lib", "tool.sh"))));
    }

    /// <summary>
    /// A path whose way reaches a name of the commit that is refused - a link it holds outside the actions directory, never
    /// followed, at which nothing was written - is refused in that name's words by a build's reading of the copy every call
    /// reads, as by a step's of its own, never read as a place nothing is at - each naming who reached it and by what of
    /// theirs: a build by the value it sets, a step by its program, the directory it starts in, a word as its line writes
    /// it (LineWord.WrittenAs), never as filled in, or a variable of an env by its name, never its value. Red where the
    /// reading drops the refusal (CommittedHarness.Read, by CommittedHarness.Refusing), or names the name alone
    /// (CommittedHarness.Refusing), or a word as filled in (CommittedHarness.Started, by LineWord.WrittenAs).
    /// </summary>
    [Fact]
    public void APathThroughARefusedNameOfTheCommit_IsRefusedByABuildsReading_AsByAStepsAlike()
    {
        const string Refusal = "the link '.harness-config/tools/out' leads out of the commit's .harness-config, and is never followed";
        var tree = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "tree"));
        var committed = CommittedHarness.Of(
            tree,
            "c0",
            Path.GetFullPath(Path.Combine(Path.GetTempPath(), "records", "committed")),
            new HarnessConfig(),
            Worktrees,
            new HarnessFactory().Platform.PathComparison,
            refused: new Dictionary<string, string>(StringComparer.Ordinal) { [".harness-config/tools/out"] = Refusal },
            own: Path.GetFullPath(Path.Combine(Path.GetTempPath(), "records", "own")));
        var path = Path.Combine(tree, ".harness-config", "tools", "out", "x.cmake");
        var filled = LegPathNames.ExpandWord("{harnessDir}/tools/out/x.cmake", new LegPaths(tree, Path.Combine(tree, "build")), "a step's line");
        const string Reaches = "reaches a refused name of the commit by";
        (Func<object>, string)[] readings =
        [
            (() => committed.HandedToTheBuild(LineWord.Written(path), tree, "The build of leg 'native'", "its CMAKE_TOOLCHAIN_FILE"), $"The build of leg 'native' {Reaches} its CMAKE_TOOLCHAIN_FILE"),
            (() => committed.Handed(LineWord.Written(path), tree, Step, "its word 'x'"), $"{Step} {Reaches} its word 'x'"),
            (() => committed.Started(path, [], tree, Step), $"{Step} {Reaches} its program"),
            (() => committed.Started("git", [], Path.GetDirectoryName(path)!, Step), $"{Step} {Reaches} the directory it starts in"),
            (() => committed.Started("git", [LineWord.Written("--x"), filled], tree, Step), $"{Step} {Reaches} its word '{{harnessDir}}/tools/out/x.cmake'"),
            (() => committed.HandedVariables([KeyValuePair.Create("HOOK", path)], tree, Step, "its runner's env"), $"{Step} {Reaches} the variable 'HOOK' of its runner's env"),
        ];

        foreach (var (reading, by) in readings)
        {
            var refused = Assert.Throws<HarnessException>(reading);

            Assert.Equal((HarnessExit.ConfigInvalid, $"{by}: {Refusal}"), (refused.ExitCode, refused.Message));
        }
    }

    /// <summary>
    /// On Linux and macOS a path climbing by '..' out of a name in the tree's .harness-config that is no directory the
    /// commit holds - a file of it, or nothing it holds - is refused, naming who reached it and by what, and the commit's
    /// file, as this system's reader fails it, never read at the place the '..' would reach were it text, by a build's
    /// reading as by a step's; one
    /// climbing out of a directory the commit holds, or out of a place the tool keeps there, is read where it leads. Windows
    /// takes a '..' off with the name before it, as text. Red where a '..' after what is no directory is taken as text
    /// (CommittedHarness.Through, by CommittedHarness.Climbed), where the reading drops the refusal
    /// (CommittedHarness.HandedToTheBuild, by CommittedHarness.Refusing), or where one after a kept place is refused
    /// (CommittedHarness.Climbed, by CommittedHarness.Kept).
    /// </summary>
    [Fact]
    public void ADotDotAfterWhatIsNoDirectoryOfTheCommit_IsRefused_AsThisSystemReadsIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes a '..' off with the name before it, as text.");

        var tree = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "tree"));
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "records", "committed"));
        var committed = CommittedHarness.Of(
            tree,
            "c0",
            root,
            new HarnessConfig(),
            Worktrees,
            new HarnessFactory().Platform.PathComparison,
            directories: CommittedHarness.DirectoriesOf([".harness-config/runner/actions/x/x.yml", ".harness-config/runner/actions/a.yml"]));
        var actions = Path.Combine(tree, ".harness-config", "runner", "actions");
        var kept = Path.Combine(actions, "x", "build", "r", "..", "s");

        Assert.Equal(
            [
                $"{Build} reaches a refused name of the commit by {By}: A path climbs by '..' out of 'c0:.harness-config/runner/actions/a.yml', which is no directory the commit holds, so it leads nowhere, as this system reads a path: name the place without climbing out of what is not a directory.",
                $"{Build} reaches a refused name of the commit by {By}: A path climbs by '..' out of 'c0:.harness-config/runner/actions/gone', which is no directory the commit holds, so it leads nowhere, as this system reads a path: name the place without climbing out of what is not a directory.",
            ],
            new[] { Path.Combine(actions, "a.yml", "..", "b.yml"), Path.Combine(actions, "gone", "..", "b.yml") }
                .Select(path => Assert.Throws<HarnessException>(() => HandedToTheBuild(committed, path)))
                .Select(refusal => refusal.Message));
        Assert.Equal(
            (Path.Combine(root, ".harness-config", "runner", "actions", "b.yml"), kept),
            (HandedToTheBuild(committed, Path.Combine(actions, "x", "..", "b.yml")), HandedToTheBuild(committed, kept)));
    }

    /// <summary>
    /// A directory of the commit's .harness-config holding only names that are never written - one not in UTF-8 - is one
    /// the commit holds all the same: on Linux and macOS a path climbing by '..' out of it is read where it leads, as the
    /// tree's reader, which finds the directory, reads it. Red where the directories are read from what is written alone
    /// (CommittedHarness.MaterializeAsync, by CommittedHarness.DirectoriesOf).
    /// </summary>
    [Fact]
    public async Task ADirectoryHoldingOnlyNamesNeverWritten_IsOneTheCommitHolds()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes a '..' off with the name before it, as text.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var actions = Path.Combine(".harness-config", "runner", "actions");

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(actions, "bench", "bench.yml"), "bench\n");
        await harness.RunGitAsync(temp.Path, ["add", "-A"], Token);
        await harness.StageAsync(temp.Path, "\".harness-config/runner/actions/lone/caf\\351.sh\"", "echo\n", Token);
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "bench"], Token);

        var root = temp.Beside("committed-");

        try
        {
            var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
            var committed = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, root, CommittedHarness.Build, NeverLeft, Token);

            Assert.Equal(
                Path.Combine(committed.Root, actions, "bench", "bench.yml"),
                HandedToTheBuild(committed, Path.Combine(committed.Tree, actions, "lone", "..", "bench", "bench.yml")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(root);
        }
    }

    /// <summary>
    /// A reading of the tree given the call's commit of its .harness-config gives each copy that commit's - the
    /// configuration, an action and the file beside it - whatever the tree holds since, and the rest of the tree as the tree
    /// holds it. Red where the reading takes the tree's .harness-config (SyncManifest.Overlaid, and SyncManifest.RootOf as
    /// each file is carried).
    /// </summary>
    [Fact]
    public async Task ACopyMadeFromTheCallsCommit_HoldsItsHarnessConfig_AndTheRestOfTheTreeAsItIs()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var bench = Path.Combine(temp.Path, ".harness-config", "runner", "actions", "bench");
        var configFile = Path.Combine(temp.Path, ".harness-config", "config.json");

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        Directory.CreateDirectory(bench);
        await File.WriteAllTextAsync(Path.Combine(bench, "bench.yml"), "committed action\n", Token);
        await File.WriteAllTextAsync(Path.Combine(bench, "tool.txt"), "committed tool\n", Token);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "a.c"), "a\n", Token);
        await harness.CommitAllAsync(temp.Path, "bench", Token);

        var head = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token))!;
        var config = await File.ReadAllTextAsync(configFile, Token);
        var root = temp.Beside("committed-");
        var copy = SyncKit.CopyPath(temp);

        try
        {
            var committed = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!, Worktrees, root, CommittedHarness.Build, NeverLeft, Token);

            await File.WriteAllTextAsync(Path.Combine(bench, "bench.yml"), "written since\n", Token);
            await File.WriteAllTextAsync(Path.Combine(bench, "tool.txt"), "written since\n", Token);
            await File.WriteAllTextAsync(configFile, config + "\n", Token);
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "a.c"), "a written since\n", Token);

            var service = SyncKit.Service(harness);

            using (var reading = await service.ReadCommittedSourceAsync(temp.Path, committed, Token))
            {
                await service.SyncAsync(reading, SyncKit.Transport(harness), copy, new SyncOptions(), Token);
            }

            var copied = Path.Combine(copy, ".harness-config", "runner", "actions", "bench");

            Assert.Equal(
                (config, "committed action\n", "committed tool\n", "a written since\n"),
                (await File.ReadAllTextAsync(Path.Combine(copy, ".harness-config", "config.json"), Token),
                    await File.ReadAllTextAsync(Path.Combine(copied, "bench.yml"), Token),
                    await File.ReadAllTextAsync(Path.Combine(copied, "tool.txt"), Token),
                    await File.ReadAllTextAsync(Path.Combine(copy, "a.c"), Token)));
        }
        finally
        {
            SyncKit.DeleteIfPresent(root);
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A copy given the call's commit is given each file of its .harness-config as one that can be run where the commit holds
    /// it so, whatever the tree's index records by then. Red where the reading took it from the tree, or from the commit's
    /// files as this machine's disk keeps them, which on Windows says nothing (CommittedHarness.ExecutableFiles).
    /// </summary>
    [Fact]
    public async Task ACopyMadeFromTheCallsCommit_IsGivenTheFilesThatCanBeRun_AsTheCommitHoldsThem()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        const string Tool = ".harness-config/runner/actions/bench/tool.sh";
        const string Action = ".harness-config/runner/actions/bench/bench.yml";

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        await harness.RunGitAsync(temp.Path, ["config", "core.filemode", "false"], Token);
        temp.WriteFile(Tool, "#!/bin/sh\n");
        temp.WriteFile(Action, "committed action\n");
        await harness.RunGitAsync(temp.Path, ["add", "-A"], Token);
        await harness.RunGitAsync(temp.Path, ["update-index", "--chmod=+x", Tool], Token);
        await harness.CommitAllAsync(temp.Path, "bench", Token);

        var root = temp.Beside("committed-");

        try
        {
            var committed = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!, Worktrees, root, CommittedHarness.Build, NeverLeft, Token);

            await harness.RunGitAsync(temp.Path, ["update-index", "--chmod=-x", Tool], Token);
            await harness.RunGitAsync(temp.Path, ["update-index", "--chmod=+x", Action], Token);

            using var reading = await SyncKit.Service(harness).ReadCommittedSourceAsync(temp.Path, committed, Token);

            Assert.Equal((true, false), (reading.Files.Entries[Tool].Executable, reading.Files.Entries[Action].Executable));
        }
        finally
        {
            SyncKit.DeleteIfPresent(root);
        }
    }

    /// <summary>
    /// A copy given the call's commit is carried each file the commit wrote of its .harness-config, never what the copy
    /// every call reads holds besides by then: a file put there since - by a build that wrote beside its toolchain's file,
    /// or by anything else - reaches no copy, as it reaches no call's own copy. Red where the reading lists the copy every
    /// call reads (SyncService.ReadAsync, by IManifestBuilder.BuildListedAsync over CommittedHarness.WrittenFiles).
    /// </summary>
    [Fact]
    public async Task ACopyMadeFromTheCallsCommit_IsCarriedWhatTheCommitWrote_NeverWhatTheCopyEveryCallReadsHoldsBesides()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var bench = Path.Combine(".harness-config", "runner", "actions", "bench");

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(bench, "bench.yml"), "committed action\n");
        await harness.CommitAllAsync(temp.Path, "bench", Token);

        var root = temp.Beside("committed-");
        var copy = SyncKit.CopyPath(temp);

        try
        {
            var committed = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!, Worktrees, root, CommittedHarness.Build, NeverLeft, Token);

            await File.WriteAllTextAsync(Path.Combine(committed.Root, bench, "stray.txt"), "put there since\n", Token);

            var service = SyncKit.Service(harness);

            using (var reading = await service.ReadCommittedSourceAsync(temp.Path, committed, Token))
            {
                await service.SyncAsync(reading, SyncKit.Transport(harness), copy, new SyncOptions(), Token);
            }

            Assert.Equal(
                ("committed action\n", false),
                (await File.ReadAllTextAsync(Path.Combine(copy, bench, "bench.yml"), Token), File.Exists(Path.Combine(copy, bench, "stray.txt"))));
        }
        finally
        {
            SyncKit.DeleteIfPresent(root);
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// What a copy given the call's commit is carried is decided by that commit's sync keys, never by the tree's
    /// config.json as it stands when the copy is read: a file the commit's sync.exclude, or its sync.neverTransfer, leaves
    /// out is not sent, though the tree's configuration names it no longer. Red where the reading decides by the tree's
    /// configuration (SyncService.ReadAsync, by IHarnessContextLoader.LoadAtAsync).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyMadeFromTheCallsCommit_IsCarriedWhatItsSyncKeysSay_NeverTheTreesWrittenSince(bool neverTransfer)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sync = neverTransfer ? new SyncConfig { NeverTransfer = ["build", "left.txt"] } : new SyncConfig { Exclude = ["left.txt"] };

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig { Sync = sync });
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "left.txt"), "left\n", Token);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "a.c"), "a\n", Token);
        await harness.CommitAllAsync(temp.Path, "sync", Token);

        var head = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token))!;
        var root = temp.Beside("committed-");
        var copy = SyncKit.CopyPath(temp);

        try
        {
            var committed = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!, Worktrees, root, CommittedHarness.Build, NeverLeft, Token);

            harness.WriteConfig(temp.Path, new HarnessConfig());

            var service = SyncKit.Service(harness);

            using (var reading = await service.ReadCommittedSourceAsync(temp.Path, committed, Token))
            {
                await service.SyncAsync(reading, SyncKit.Transport(harness), copy, new SyncOptions(), Token);
            }

            Assert.Equal((true, false), (File.Exists(Path.Combine(copy, "a.c")), File.Exists(Path.Combine(copy, "left.txt"))));
        }
        finally
        {
            SyncKit.DeleteIfPresent(root);
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// The no-action-inside-another rule is judged on the path a commit's link leads to, as the tree's reader judges it on
    /// the path its links lead to on the disk: an action reached through a link to a directory inside another action is
    /// refused by the commit's reader of an action, naming the action it is inside and its file as the commit's - never the
    /// commit's copy. Red where the commit's reader judges the link's own place (CommittedHarness.ActionAt, through
    /// ActionPath.Resolve), or names the copy (CommittedHarness.Named).
    /// </summary>
    [Fact]
    public async Task AnActionReachedThroughALinkIntoAnotherAction_IsRefusedByTheCommitsReader_AsByTheTrees()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var x = Path.Combine(temp.Path, ".harness-config", "runner", "actions", "x");

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        Directory.CreateDirectory(Path.Combine(x, "b"));
        await File.WriteAllTextAsync(Path.Combine(x, "x.yml"), "name: x\n", Token);
        await File.WriteAllTextAsync(Path.Combine(x, "b", "b.yml"), "name: b\n", Token);
        await harness.CommitAllAsync(temp.Path, "x", Token);
        await LinkAsync(harness, temp, ".harness-config/runner/actions/a", "x");
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "link"], Token);

        var head = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token))!;
        var root = temp.Beside("committed-");

        try
        {
            var committed = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!, Worktrees, root, CommittedHarness.Build, NeverLeft, Token);
            var refused = await Assert.ThrowsAsync<HarnessException>(
                () => new ActionFileParser(harness.FileSystem, harness.Output, harness.Platform).LoadAsync(ActionsAt.Commit(committed), "a/b/b.yml", Token));
            Assert.Equal(
                (HarnessExit.ConfigInvalid, $"A runner's action 'a/b/b.yml' is inside 'x', which is itself an action: '{head}:.harness-config/runner/actions/x/x.yml' is there. An action owns its "
                    + "directory and everything beside its file belongs to it, so one cannot contain another. Directories that only group "
                    + "actions carry no file of their own name."),
                (refused.ExitCode, refused.Message));
        }
        finally
        {
            SyncKit.DeleteIfPresent(root);
        }
    }

    /// <summary>
    /// Writing out the commit's .harness-config is linear in what it holds there, however its links lead to one another:
    /// two links to one directory level after level (each read through where it leads, nothing written for it, once), a
    /// chain of links to directories each holding files and the next link, a long chain of links to files (each followed
    /// by the walk with no recursion, written once in its own place), and a link whose way meets one link after another
    /// not yet followed. Red where a directory a link leads to is sought by reading every name, or a link's way is walked
    /// again from its start after each link on it is followed (CommittedHarness.Written).
    /// </summary>
    [Fact]
    public void WritingOutTheCommitsLinks_IsLinearInWhatItHolds_HoweverTheyLeadToOneAnother()
    {
        const string Actions = ".harness-config/runner/actions/";
        var file = new GitEntry(GitEntry.FileMode, "blob", "0");
        var link = new GitEntry(GitEntry.LinkMode, "blob", "0");

        LinearWork.Holds(size => Of(size, diamond: true), 200, "two links to one directory, level after level");
        LinearWork.Holds(size => Of(size, diamond: false), 200, "a chain of links to directories");
        LinearWork.Holds(Chain, 20000, "a chain of links to files");
        LinearWork.Holds(Meets, 200, "a link whose way meets links not yet followed, one after another");

        // Level i holds two links to level i + 1 (or one, and a file), the last level a script.
        Action Of(int size, bool diamond)
        {
            var listed = new SortedDictionary<string, GitEntry>(StringComparer.Ordinal);
            var targets = new Dictionary<string, string?>(StringComparer.Ordinal);

            for (var level = 0; level < size; level++)
            {
                listed[$"{Actions}d{level}/p"] = link;
                targets[$"{Actions}d{level}/p"] = $"../d{level + 1}";
                listed[$"{Actions}d{level}/{(diamond ? "q" : "f.txt")}"] = diamond ? link : file;

                if (diamond)
                {
                    targets[$"{Actions}d{level}/q"] = $"../d{level + 1}";
                }
            }

            listed[$"{Actions}d{size}/x.sh"] = file;

            return () =>
            {
                var (written, followed, refused) = CommittedHarness.Written("c0", listed, targets, CommittedHarness.DirectoriesOf(listed.Keys));

                Assert.Equal(
                    (size * (diamond ? 2 : 1), 0, $"{Actions}d{size}/x.sh"),
                    (followed.Count, refused.Count, Assert.Single(written[$"{Actions}d{size}/x.sh"]).At));
            };
        }

        // Each link to the next, the last to a file.
        Action Chain(int size)
        {
            var listed = new SortedDictionary<string, GitEntry>(StringComparer.Ordinal) { [$"{Actions}f.yml"] = file };
            var targets = new Dictionary<string, string?>(StringComparer.Ordinal);

            for (var each = 0; each < size; each++)
            {
                listed[$"{Actions}l{each}"] = link;
                targets[$"{Actions}l{each}"] = each + 1 < size ? $"l{each + 1}" : "f.yml";
            }

            return () =>
            {
                var (written, followed, _) = CommittedHarness.Written("c0", listed, targets, CommittedHarness.DirectoriesOf(listed.Keys));

                Assert.Equal((size, size + 1), (followed.Values.Count(led => led == $"{Actions}f.yml"), written[$"{Actions}f.yml"].Count));
            };
        }

        // The link 'a' leads through m1, r1/m2, r2/m3 and on, each a link to the next directory, the first it meets
        // ahead of them all: each is followed as the way meets it.
        Action Meets(int size)
        {
            var listed = new SortedDictionary<string, GitEntry>(StringComparer.Ordinal) { [$"{Actions}a"] = link, [$"{Actions}r{size}/x.sh"] = file };
            var targets = new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                [$"{Actions}a"] = string.Join('/', Enumerable.Range(1, size).Select(each => $"m{each}")) + "/x.sh",
            };

            for (var each = 1; each <= size; each++)
            {
                var at = each == 1 ? $"{Actions}m1" : $"{Actions}r{each - 1}/m{each}";

                listed[at] = link;
                targets[at] = each == 1 ? "r1" : $"../r{each}";
            }

            return () =>
            {
                var (written, followed, refused) = CommittedHarness.Written("c0", listed, targets, CommittedHarness.DirectoriesOf(listed.Keys));

                Assert.Equal(
                    (size + 1, 0, $"{Actions}r{size}/x.sh", 2),
                    (followed.Count, refused.Count, followed[$"{Actions}a"], written[$"{Actions}r{size}/x.sh"].Count));
            };
        }
    }

    /// <summary>
    /// Two calls on commits that hold one .harness-config - the second's change outside it - read one copy of it, kept by
    /// a digest of its git tree id in the run's own place: the second writes nothing, and a build is handed one toolchain path, so it
    /// configures once; a commit whose .harness-config changed is read from another copy, handed another path, the first
    /// copy as its commit holds it still. Red where a copy is kept by the commit or by the call (CommittedHarness.AddressOf),
    /// or written again where it is there (CommittedHarness.MaterializeAsync).
    /// </summary>
    [Fact]
    public async Task CommitsHoldingOneHarnessConfig_ReadOneCopyWrittenOnce_HandingOneToolchainPath_AndAChangedOneAnother()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var toolchain = Path.Combine(".harness-config", "toolchains", "tc.cmake");

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(toolchain, "set(ONE 1)\n");
        await harness.CommitAllAsync(temp.Path, "toolchain", Token);

        var first = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;

        temp.WriteFile("a.c", "a\n");
        await harness.CommitAllAsync(temp.Path, "outside", Token);

        var second = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;

        temp.WriteFile(toolchain, "set(TWO 2)\n");
        await harness.CommitAllAsync(temp.Path, "changed", Token);

        var changed = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
        var store = temp.Beside("committed-");
        var files = new StoreWrites(harness.FileSystem, store);
        var word = LineWord.Written(Path.Combine(temp.Path, toolchain));

        try
        {
            var one = await CommittedHarness.MaterializeAsync(harness.GitClient, files, harness.FilePermissions, first, Worktrees, store, CommittedHarness.Build, NeverLeft, Token);
            var wrote = files.Count;
            var again = await CommittedHarness.MaterializeAsync(harness.GitClient, files, harness.FilePermissions, second, Worktrees, store, CommittedHarness.Build, NeverLeft, Token);
            var rewrote = files.Count - wrote;
            var other = await CommittedHarness.MaterializeAsync(harness.GitClient, files, harness.FilePermissions, changed, Worktrees, store, CommittedHarness.Build, NeverLeft, Token);
            var (firstAt, changedAt) = (await AddressAsync(harness, temp.Path, first.Commit, Worktrees), await AddressAsync(harness, temp.Path, changed.Commit, Worktrees));

            Assert.Equal(
                (Path.Combine(store, firstAt), Path.Combine(store, firstAt), Path.Combine(store, changedAt)),
                (one.Root, again.Root, other.Root));
            Assert.Equal(firstAt, await AddressAsync(harness, temp.Path, second.Commit, Worktrees));
            Assert.NotEqual(firstAt, changedAt);
            Assert.Equal(
                (Path.Combine(one.Root, toolchain), Path.Combine(one.Root, toolchain), Path.Combine(other.Root, toolchain)),
                (one.HandedToTheBuild(word, temp.Path, Build, By), again.HandedToTheBuild(word, temp.Path, Build, By), other.HandedToTheBuild(word, temp.Path, Build, By)));
            Assert.Equal((true, 0), (wrote > 0, rewrote));
            Assert.Equal(
                ("set(ONE 1)\n", "set(TWO 2)\n"),
                (await File.ReadAllTextAsync(Path.Combine(one.Root, toolchain), Token), await File.ReadAllTextAsync(Path.Combine(other.Root, toolchain), Token)));
            Assert.Equal(
                new[] { firstAt, changedAt }.Order(StringComparer.Ordinal),
                Directory.GetFileSystemEntries(store).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
        }
    }

    /// <summary>
    /// Two calls that write one tree's copy at once leave one whole copy, and each reads it whole: the second to start
    /// finishes its copy while the first is still writing its own, and the first, its copy no longer needed, takes the
    /// second's and leaves nothing of its own behind. Red where a copy is written in its place, so a call reads one being
    /// written (CommittedHarness.WriteOnceAsync), where a move that finds the copy there fails the call, or where the part
    /// it wrote is left (CommittedHarness.Discard).
    /// </summary>
    [Fact]
    public async Task TwoCallsWritingOneTreesCopyAtOnce_LeaveOneWholeCopy_EachReadingIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var bench = Path.Combine(".harness-config", "runner", "actions", "bench");

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(bench, "bench.yml"), "name: bench\n");
        temp.WriteFile(Path.Combine(bench, "tool.txt"), "tool\n");
        await harness.CommitAllAsync(temp.Path, "bench", Token);

        var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
        var store = temp.Beside("committed-");
        var config = await File.ReadAllTextAsync(Path.Combine(temp.Path, ".harness-config", "config.json"), Token);
        List<(string, string)>? seen = null;
        CommittedHarness? later = null;

        var files = new Interleaved(harness.FileSystem, store, async () =>
        {
            later = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, CommittedHarness.Build, NeverLeft, Token);
            seen = Held(later.Root);
        });

        try
        {
            var earlier = await CommittedHarness.MaterializeAsync(harness.GitClient, files, harness.FilePermissions, head, Worktrees, store, CommittedHarness.Build, NeverLeft, Token);
            var at = Path.Combine(store, await AddressAsync(harness, temp.Path, head.Commit, Worktrees));

            Assert.Equal((at, at), (earlier.Root, later!.Root));
            Assert.Equal([at], Directory.GetFileSystemEntries(store));
            Assert.Equal((config, "name: bench\n", "tool\n"), Whole(seen!));
            Assert.Equal(seen, Held(at));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
        }

        // Each file of the copy, by its name under it, with what it holds.
        static List<(string, string)> Held(string root)
            => [.. Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .Select(file => (Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/'), File.ReadAllText(file)))
                .OrderBy(file => file.Item1, StringComparer.Ordinal)];

        // The configuration, the action and the file beside it, as the copy holds them.
        static (string?, string?, string?) Whole(List<(string, string)> held)
        {
            string? Of(string name) => held.Where(file => string.Equals(file.Item1, name, StringComparison.Ordinal)).Select(file => file.Item2).FirstOrDefault();

            return (Of(".harness-config/config.json"), Of(".harness-config/runner/actions/bench/bench.yml"), Of(".harness-config/runner/actions/bench/tool.txt"));
        }
    }

    /// <summary>
    /// A call whose own writing of its copy fails - the disk full as its part is made - while another call's copy of the same
    /// tree is there by then, whole, raises its failure: only a move refused as another's copy moved in first keeps that
    /// copy, never a failure of the call's own writing because one is there. Red where any file failure that finds the
    /// copy's place there is taken for another call's copy (CommittedHarness.WriteOnceAsync).
    /// </summary>
    [Fact]
    public async Task ACallWhoseOwnWritingFails_WhileAnotherCallsCopyIsThereWhole_RaisesItsFailure()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(".harness-config", "runner", "actions", "bench", "bench.yml"), "name: bench\n");
        await harness.CommitAllAsync(temp.Path, "bench", Token);

        var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
        var store = temp.Beside("committed-");
        var full = new IOException("There is not enough space on the disk.");
        var files = new PartRefused(harness.FileSystem, store, full, async () =>
            await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, CommittedHarness.Build, NeverLeft, Token));

        try
        {
            var raised = await Record.ExceptionAsync(()
                => CommittedHarness.MaterializeAsync(harness.GitClient, files, harness.FilePermissions, head, Worktrees, store, CommittedHarness.Build, NeverLeft, Token));
            var at = Path.Combine(store, await AddressAsync(harness, temp.Path, head.Commit, Worktrees));

            Assert.Same(full, raised);
            Assert.Equal([at], Directory.GetFileSystemEntries(store));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
        }
    }

    /// <summary>
    /// A call whose copy's move into place is refused where what stands at the copy's place by then is no whole copy - a
    /// directory that holds none of the files - raises the move's failure, its part removed: only a copy there whole, every
    /// file this call wrote there read back by name, is taken for another call's. Red where whatever stands there is taken
    /// for another call's copy (CommittedHarness.WriteOnceAsync).
    /// </summary>
    [Fact]
    public async Task ACallWhoseMoveIsRefused_WhereNoWholeCopyStands_RaisesTheMovesFailure()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(".harness-config", "runner", "actions", "bench", "bench.yml"), "name: bench\n");
        await harness.CommitAllAsync(temp.Path, "bench", Token);

        var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
        var store = temp.Beside("committed-");
        var refused = new IOException("Cannot create a file when that file already exists.");
        var files = new MoveMetByEmpty(harness.FileSystem, refused);

        try
        {
            var raised = await Record.ExceptionAsync(()
                => CommittedHarness.MaterializeAsync(harness.GitClient, files, harness.FilePermissions, head, Worktrees, store, CommittedHarness.Build, NeverLeft, Token));
            var at = Path.Combine(store, await AddressAsync(harness, temp.Path, head.Commit, Worktrees));

            Assert.Same(refused, raised);
            Assert.Equal([at], Directory.GetFileSystemEntries(store));
            Assert.Empty(Directory.GetFileSystemEntries(at));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
        }
    }

    /// <summary>
    /// A call whose copy's move into place is refused where no whole copy stands, and whose part is held so it cannot be
    /// removed, raises the move's failure with its part named after it - where it is, what it was a part of, and why it
    /// stays - never dropped unsaid. Red where a part that cannot be removed is left without a word
    /// (CommittedHarness.WriteOnceAsync).
    /// </summary>
    [Fact]
    public async Task ACallWhoseMoveIsRefused_WhosePartCannotBeRemoved_RaisesTheMovesFailure_ThePartNamedAfterIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(".harness-config", "runner", "actions", "bench", "bench.yml"), "name: bench\n");
        await harness.CommitAllAsync(temp.Path, "bench", Token);

        var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
        var store = temp.Beside("committed-");
        var refused = new IOException("Cannot create a file when that file already exists.");
        var files = new MoveMetByEmptyPartHeld(harness.FileSystem, refused);

        try
        {
            var raised = await Record.ExceptionAsync(()
                => CommittedHarness.MaterializeAsync(harness.GitClient, files, harness.FilePermissions, head, Worktrees, store, CommittedHarness.Build, NeverLeft, Token));
            var at = Path.Combine(store, await AddressAsync(harness, temp.Path, head.Commit, Worktrees));

            Assert.Same(refused, TemporaryBeside.Ending(Assert.IsType<TemporaryLeftException>(raised)));
            Assert.Equal(
                $"Cannot create a file when that file already exists. Then, met beside it: '{files.Part}', the temporary copy made for '{at}', could not be removed: it is held.",
                raised.Message);
            Assert.True(Directory.Exists(files.Part));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
        }
    }

    /// <summary>
    /// Two calls writing one tree's copy at once, the one whose move comes second holding a part it cannot remove, reads the
    /// copy that came first - the call ends as it was asked - and says the part it left: where it is, what it was a part of,
    /// why it stays, and that it is never read and goes with its place - never dropped unsaid. Red where the part of a call
    /// whose move came second is left without a word (CommittedHarness.WriteOnceAsync).
    /// </summary>
    [Fact]
    public async Task ACallWhoseMoveComesSecond_WhosePartCannotBeRemoved_ReadsTheCopyThatCameFirst_SayingThePartLeft()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(".harness-config", "runner", "actions", "bench", "bench.yml"), "name: bench\n");
        await harness.CommitAllAsync(temp.Path, "bench", Token);

        var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
        var store = temp.Beside("committed-");
        var files = new InterleavedPartHeld(harness.FileSystem, store, async () =>
            await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, CommittedHarness.Build, NeverLeft, Token));
        var left = new List<string>();

        try
        {
            var second = await CommittedHarness.MaterializeAsync(harness.GitClient, files, harness.FilePermissions, head, Worktrees, store, CommittedHarness.Build, left.Add, Token);
            var at = Path.Combine(store, await AddressAsync(harness, temp.Path, head.Commit, Worktrees));

            Assert.Equal(at, second.Root);
            Assert.Equal([$"'{files.Part}', the temporary copy made for '{at}', could not be removed: it is held; it is never read, and goes with its place"], left);
            Assert.True(Directory.Exists(files.Part));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
        }
    }

    /// <summary>
    /// A call stopped as its copy moves into place, whose part cannot be removed, raises the stop, saying the part it left -
    /// where it is, what it was a part of, and why it stays - never dropped with the stop. Red where a part a stop, a refusal
    /// or a defect leaves is taken back with its removal's failure dropped (CommittedHarness.WriteOnceAsync).
    /// </summary>
    [Fact]
    public async Task ACallStoppedAsItsCopyMovesIntoPlace_WhosePartCannotBeRemoved_RaisesTheStop_SayingThePartLeft()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(".harness-config", "runner", "actions", "bench", "bench.yml"), "name: bench\n");
        await harness.CommitAllAsync(temp.Path, "bench", Token);

        var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
        var store = temp.Beside("committed-");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var files = new MoveEndedPartHeld(harness.FileSystem, () =>
        {
            stop.Cancel();

            return new OperationCanceledException(stop.Token);
        });

        try
        {
            var raised = await Record.ExceptionAsync(()
                => CommittedHarness.MaterializeAsync(harness.GitClient, files, harness.FilePermissions, head, Worktrees, store, CommittedHarness.Build, NeverLeft, stop.Token));
            var at = Path.Combine(store, await AddressAsync(harness, temp.Path, head.Commit, Worktrees));
            var stopped = Assert.IsType<StoppedLeavingException>(raised);

            Assert.Equal(
                (stop.Token, $"The work was stopped, and '{files.Part}', the temporary copy made for '{at}', could not be removed: it is held."),
                (stopped.CancellationToken, stopped.Message));
            Assert.True(Directory.Exists(files.Part));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
        }
    }

    /// <summary>
    /// A call whose copy's move into place is refused - a refusal, no file failure - and whose part cannot be removed, raises
    /// the refusal in its own words and code, then the part it left, the refusal kept as it came beside it
    /// (TemporaryBeside.Came) - never the part dropped unsaid. Red where a part a stop, a refusal or a defect leaves is taken
    /// back with its removal's failure dropped (CommittedHarness.WriteOnceAsync).
    /// </summary>
    [Fact]
    public async Task ACallWhoseMoveIsRefusedNotFailed_WhosePartCannotBeRemoved_RaisesTheRefusal_ThePartNamedAfterIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(".harness-config", "runner", "actions", "bench", "bench.yml"), "name: bench\n");
        await harness.CommitAllAsync(temp.Path, "bench", Token);

        var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
        var store = temp.Beside("committed-");
        var refused = new HarnessException(HarnessExit.CommandFailed, "the move is refused.");
        var files = new MoveEndedPartHeld(harness.FileSystem, () => refused);

        try
        {
            var raised = Assert.IsType<HarnessException>(await Record.ExceptionAsync(()
                => CommittedHarness.MaterializeAsync(harness.GitClient, files, harness.FilePermissions, head, Worktrees, store, CommittedHarness.Build, NeverLeft, Token)));
            var at = Path.Combine(store, await AddressAsync(harness, temp.Path, head.Commit, Worktrees));

            Assert.Equal(
                (HarnessExit.CommandFailed, $"the move is refused. Then, met beside it: '{files.Part}', the temporary copy made for '{at}', could not be removed: it is held."),
                (raised.ExitCode, raised.Message));
            Assert.Same(refused, TemporaryBeside.Came(raised));
            Assert.True(Directory.Exists(files.Part));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
        }
    }

    /// <summary>
    /// A call whose copy's move into place waits on a holder when the call is asked to stop ends as asked: the move's wait
    /// is handed the call's stop, which ends it, and the part it wrote is removed - no copy, nor any part of one, left in the
    /// store. Red where the move is handed a wait no stop of the call's ends (CommittedHarness.WriteOnceAsync).
    /// </summary>
    [Fact]
    public async Task ACallWhoseCopysMoveIntoPlaceWaitsOnAHolder_EndsWhenItIsAskedToStop_NothingLeftInTheStore()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(".harness-config", "runner", "actions", "bench", "bench.yml"), "name: bench\n");
        await harness.CommitAllAsync(temp.Path, "bench", Token);

        var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
        var store = temp.Beside("committed-");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var files = new StoppedWhileHeld(harness.FileSystem, nameof(IFileSystem.MoveDirectoryAsync), stop);

        try
        {
            var ended = await Record.ExceptionAsync(()
                => CommittedHarness.MaterializeAsync(harness.GitClient, files, harness.FilePermissions, head, Worktrees, store, CommittedHarness.Build, NeverLeft, stop.Token));
            var at = Path.Combine(store, await AddressAsync(harness, temp.Path, head.Commit, Worktrees));

            Assert.IsAssignableFrom<OperationCanceledException>(ended);
            Assert.Equal((at, true), (files.Held, files.Stopped));
            Assert.Empty(Directory.GetFileSystemEntries(store));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
        }
    }

    /// <summary>
    /// Two calls whose commits hold one tree of .harness-config read one copy of it by name - a toolchain's file handed to
    /// both as one path - whose files are read-only, so no one edits it; and each starts a step that starts in the directory
    /// in a copy of its own, in its records, written so a step may write there: what one call's step writes there the
    /// other's never sees, nor does the copy every call reads. Red where a step starts in the copy every call reads
    /// (CommittedHarness.StartsIn), where the call's own copy is not written (CommittedHarness.OwnCopy, by
    /// CommittedHarness.WrittenOutAsync), or where the copy's files are left writable (CommittedHarness.WriteOnceAsync).
    /// </summary>
    [Fact]
    public async Task TwoCallsStartingInTheCommitsDirectory_EachStartInACopyOfItsOwn_ReadingOneReadOnlyCopyByName()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var bench = Path.Combine(".harness-config", "runner", "actions", "bench");

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(bench, "bench.yml"), "name: bench\n");
        temp.WriteFile(Path.Combine(".harness-config", "toolchain.cmake"), "set(X 1)\n");
        await harness.CommitAllAsync(temp.Path, "bench", Token);

        var store = temp.Beside("committed-");
        var records = temp.Beside("records-");

        try
        {
            var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
            var (first, _) = await CommittedHarness.WrittenOutAsync(
                harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, Path.Combine(records, "m1", CommittedHarness.DirectoryName), "the measure call 'm1' of 'implement'", NeverLeft, Token);
            var (second, _) = await CommittedHarness.WrittenOutAsync(
                harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, Path.Combine(records, "m2", CommittedHarness.DirectoryName), "the measure call 'm2' of 'implement'", NeverLeft, Token);
            var starts = Path.Combine(first!.Tree, bench);
            var (one, two) = (first.StartsIn(starts, Step), second!.StartsIn(starts, Step));

            await File.WriteAllTextAsync(Path.Combine(one, "out.txt"), "the first call's", Token);

            Assert.Equal(
                (Path.Combine(records, "m1", CommittedHarness.DirectoryName, bench), Path.Combine(records, "m2", CommittedHarness.DirectoryName, bench), "name: bench\n", false, false),
                (one, two, await File.ReadAllTextAsync(Path.Combine(two, "bench.yml"), Token), File.Exists(Path.Combine(two, "out.txt")), File.Exists(Path.Combine(first.Root, bench, "out.txt"))));
            Assert.Equal(
                (first.Root, Path.Combine(first.Root, ".harness-config", "toolchain.cmake")),
                (second.Root, second.HandedToTheBuild(LineWord.Written(Path.Combine(first.Tree, ".harness-config", "toolchain.cmake")), first.Tree, Build, By)));
            Assert.All(Directory.GetFiles(first.Root, "*", SearchOption.AllDirectories), file => Assert.True(ReadOnly(file), file));
            Assert.All(Directory.GetFiles(Path.Combine(records, "m2"), "*", SearchOption.AllDirectories), file => Assert.False(ReadOnly(file), file));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
            SyncKit.DeleteIfPresent(records);
        }
    }

    /// <summary>
    /// The call's own copy of the commit's directory holds each file able to run where the commit holds it so, and not
    /// where it does not, so a script beside an action runs for a step that starts there, as in the tree, on Linux and
    /// macOS. Red where the call's own copy loses the bit (CommittedHarness.OwnCopy).
    /// </summary>
    [Fact]
    public async Task TheCallsOwnCopy_HoldsEachFileAbleToRunAsTheCommitHoldsIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no execute bit with a file.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var bench = Path.Combine(".harness-config", "runner", "actions", "bench");

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(bench, "run.sh"), "echo run\n");
        temp.WriteFile(Path.Combine(bench, "notes.txt"), "notes\n");
        await harness.RunGitAsync(temp.Path, ["add", "-A"], Token);
        await harness.RunGitAsync(temp.Path, ["update-index", "--chmod=+x", "--", ".harness-config/runner/actions/bench/run.sh"], Token);
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "bench"], Token);

        var store = temp.Beside("committed-");
        var own = Path.Combine(temp.Beside("records-"), CommittedHarness.DirectoryName);

        try
        {
            var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
            var (committed, refusal) = await CommittedHarness.WrittenOutAsync(
                harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, own, "the measure call 'm1' of 'implement'", NeverLeft, Token);

            Assert.Equal(
                (true, true, false, (string?)null),
                (committed is not null, harness.FilePermissions.IsExecutable(Path.Combine(own, bench, "run.sh")), harness.FilePermissions.IsExecutable(Path.Combine(own, bench, "notes.txt")), refusal));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
            SyncKit.DeleteIfPresent(Path.GetDirectoryName(own)!);
        }
    }

    /// <summary>
    /// A step whose program lies in the commit's directory is started at the program in the call's own copy, and handed a
    /// word naming a file there in that copy too - never the copy every call reads, which is handed to no step: what the
    /// program writes beside itself lands in its call's own copy, and the next call of the same tree finds none of it, in
    /// its own copy nor in the copy every call reads. Red where a step's program or word is read at the copy every call
    /// reads (CommittedHarness.Started, by CommittedHarness.Read).
    /// </summary>
    [Fact]
    public async Task AStepWhoseProgramWritesBesideItself_WritesInItsCallsOwnCopy_TheNextCallFindingNoneOfIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var gen = Path.Combine(".harness-config", "runner", "actions", "gen");

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(gen, "make.sh"), "committed\n");
        temp.WriteFile(Path.Combine(gen, "seed.txt"), "seed\n");
        await harness.CommitAllAsync(temp.Path, "gen", Token);

        var store = temp.Beside("committed-");
        var records = temp.Beside("records-");
        var (m1, m2) = (Path.Combine(records, "m1", CommittedHarness.DirectoryName), Path.Combine(records, "m2", CommittedHarness.DirectoryName));

        try
        {
            var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
            var (first, _) = await CommittedHarness.WrittenOutAsync(
                harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, m1, "the measure call 'm1' of 'implement'", NeverLeft, Token);
            var (program, words, working) = first!.Started(Path.Combine(first.Tree, gen, "make.sh"), [LineWord.Written(Path.Combine(first.Tree, gen, "seed.txt"))], first.Tree, Step);

            // The program writes beside itself, as a script that changes to its own directory does.
            await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(program)!, "fixture.db"), "the first call's", Token);

            var (second, _) = await CommittedHarness.WrittenOutAsync(
                harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, m2, "the measure call 'm2' of 'implement'", NeverLeft, Token);

            Assert.Equal(
                (Path.Combine(m1, gen, "make.sh"), Path.Combine(m1, gen, "seed.txt"), first.Tree),
                (program, Assert.Single(words), working));
            Assert.Equal(
                (false, false, "committed\n"),
                (File.Exists(Path.Combine(m2, gen, "fixture.db")), File.Exists(Path.Combine(second!.Root, gen, "fixture.db")), await File.ReadAllTextAsync(Path.Combine(m2, gen, "make.sh"), Token)));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
            SyncKit.DeleteIfPresent(records);
        }
    }

    /// <summary>
    /// A call's own copy is made of what the commit wrote, never of what the copy every call reads holds besides by then: a
    /// file put there since - by a program that wrote there, or by anything else - is in no call's own copy, and each file
    /// the commit holds is. Red where the call's own copy is made by listing the copy every call reads
    /// (CommittedHarness.OwnCopy).
    /// </summary>
    [Fact]
    public async Task ACallsOwnCopy_HoldsWhatTheCommitWrote_NeverWhatTheCopyEveryCallReadsHoldsBesides()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var bench = Path.Combine(".harness-config", "runner", "actions", "bench");

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(bench, "bench.yml"), "name: bench\n");
        await harness.CommitAllAsync(temp.Path, "bench", Token);

        var store = temp.Beside("committed-");
        var own = Path.Combine(temp.Beside("records-"), CommittedHarness.DirectoryName);

        try
        {
            var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
            var written = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, CommittedHarness.Build, NeverLeft, Token);
            var listed = Files(written.Root);

            await File.WriteAllTextAsync(Path.Combine(written.Root, bench, "stray.txt"), "put there since", Token);

            var (committed, refusal) = await CommittedHarness.WrittenOutAsync(
                harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, own, "the measure call 'm1' of 'implement'", NeverLeft, Token);

            Assert.Equal((written.Root, (string?)null), (committed!.Root, refusal));
            Assert.Contains(".harness-config/runner/actions/bench/bench.yml", listed);
            Assert.Equal(listed, Files(own));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
            SyncKit.DeleteIfPresent(Path.GetDirectoryName(own)!);
        }

        // Each file under a copy, by its name from the copy's top with forward separators.
        static List<string> Files(string root)
            => [.. Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/'))
                .Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// A call whose own copy cannot be made because a file of the copy every call reads cannot be read - held by another
    /// program - runs nothing, refused saying that copy could not be read, where it is, never that it could not be written
    /// out. Red where a failed read of the copy as the call's own is made is worded as a failed write
    /// (CommittedHarness.OwnCopy, by CommittedHarness.WrittenOutAsync).
    /// </summary>
    [Fact]
    public async Task ACallWhoseOwnCopyCannotReadTheCopyEveryCallReads_IsRefusedSayingSo_NeverAsAWriteThatFailed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(".harness-config", "runner", "actions", "bench", "bench.yml"), "name: bench\n");
        await harness.CommitAllAsync(temp.Path, "bench", Token);

        var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
        var store = temp.Beside("committed-");
        var records = temp.Beside("records-");

        try
        {
            var (first, _) = await CommittedHarness.WrittenOutAsync(
                harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, own: null, "the measure call 'm1' of 'implement'", NeverLeft, Token);
            var (second, refusal) = await CommittedHarness.WrittenOutAsync(
                harness.GitClient,
                new HeldFile(harness.FileSystem, store, "bench.yml"),
                harness.FilePermissions,
                head,
                Worktrees,
                store,
                Path.Combine(records, "m2", CommittedHarness.DirectoryName),
                "the measure call 'm2' of 'implement'", NeverLeft,
                Token);

            Assert.Equal(
                ((CommittedHarness?)null, $"the measure call 'm2' of 'implement' reads .harness-config as {head.Named} holds it, from its copy at "
                    + $"'{first!.Root}', which could not be read: The file is held by another program. Nothing was run."),
                (second, refusal));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
            SyncKit.DeleteIfPresent(records);
        }
    }

    /// <summary>
    /// A call whose own copy's write ends because a file of the copy every call reads cannot be read as it is copied, and
    /// whose part-copy then cannot be removed - held, as on Windows - is refused saying that copy could not be read, the
    /// part-copy left named after it: never as a write that failed, nor the part-copy unsaid. Red where the part-copy left
    /// turns the read that failed into a write that failed (CommittedHarness.WrittenOutAsync, read through
    /// TemporaryBeside.Ending).
    /// </summary>
    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task ACallWhoseOwnCopyCannotReadTheCopy_AndCannotRemoveItsPartCopy_IsRefusedAsTheReadItWas_ThePartCopyNamed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to remove a file held without its deletion shared.");

        using var temp = new TempDirectory();
        using var records = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(".harness-config", "runner", "actions", "bench", "bench.yml"), "name: bench\n");
        await harness.CommitAllAsync(temp.Path, "bench", Token);

        var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
        var store = temp.Beside("committed-");
        var own = Path.Combine(records.Path, "m2", CommittedHarness.DirectoryName);
        var unread = new UnreadAsCopied(harness.FileSystem, store, "bench.yml");

        try
        {
            var (first, _) = await CommittedHarness.WrittenOutAsync(
                harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, own: null, "the measure call 'm1' of 'implement'", NeverLeft, Token);
            var (second, refusal) = await CommittedHarness.WrittenOutAsync(
                harness.GitClient, unread, harness.FilePermissions, head, Worktrees, store, own, "the measure call 'm2' of 'implement'", NeverLeft, Token);
            var left = Assert.Single(Directory.GetFiles(own, "bench.yml.tmp-*", SearchOption.AllDirectories));

            Assert.Equal(
                ((CommittedHarness?)null, $"the measure call 'm2' of 'implement' reads .harness-config as {head.Named} holds it, from its copy at "
                    + $"'{first!.Root}', which could not be read: The file is held by another program. Then, met beside it: '{left}', the temporary "
                    + $"copy made for '{left[..left.LastIndexOf(".tmp-", StringComparison.Ordinal)]}', could not be removed: The process cannot access "
                    + $"the file '{left}' because it is being used by another process. Nothing was run."),
                (second, refusal));
        }
        finally
        {
            unread.Holder?.Dispose();
            SyncKit.DeleteIfPresent(store);
        }
    }

    /// <summary>
    /// A copy is named by its address, a digest of what it holds and of the build of the tool that writes it - the names it
    /// leaves out among what tells what it holds - so one tree read with another worktrees root, which leaves out a name
    /// the commit holds there, is another copy, never one holding a file the other's lacks. Red where a copy is named alike
    /// however much of it is left out (CommittedHarness.AddressOf).
    /// </summary>
    [Fact]
    public async Task ACopy_IsNamedByADigestOfWhatItHolds_TheNamesLeftOutOfItAmongThem()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        const string Inside = ".harness-config/wt";

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(".harness-config", "wt", "keep.txt"), "kept\n");
        await harness.CommitAllAsync(temp.Path, "wt", Token);

        // Every name the tool leaves out of the copy, taken out of the commit.
        var unheld = HarnessConfigAtHead.Unheld(Worktrees);
        var all = (await harness.RunGitAsync(temp.Path, ["ls-tree", "-r", "--name-only", "-z", "HEAD", "--", ".harness-config"], Token)).StandardOutput
            .Split('\0', StringSplitOptions.RemoveEmptyEntries);

        foreach (var name in all.Where(name => PathPatterns.Matches(unheld, name)))
        {
            await harness.RunGitAsync(temp.Path, ["rm", "--cached", "--quiet", "--", name], Token);
        }

        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "--allow-empty", "-m", "unheld"], Token);

        var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
        var tree = (await harness.RunGitAsync(temp.Path, ["rev-parse", $"{head.Commit}:.harness-config"], Token)).StandardOutput.Trim();
        var store = temp.Beside("committed-");

        try
        {
            var whole = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, CommittedHarness.Build, NeverLeft, Token);
            var inside = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Inside, store, CommittedHarness.Build, NeverLeft, Token);
            var keep = Path.Combine(".harness-config", "wt", "keep.txt");

            Assert.Equal(
                (Path.Combine(store, Digest(tree, CommittedHarness.Build, [])), Path.Combine(store, Digest(tree, CommittedHarness.Build, [".harness-config/wt/keep.txt"]))),
                (whole.Root, inside.Root));
            Assert.Equal((true, false), (File.Exists(Path.Combine(whole.Root, keep)), File.Exists(Path.Combine(inside.Root, keep))));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
        }
    }

    /// <summary>
    /// Two builds of the tool reading one commit's .harness-config read two copies of it, each named by its build, so a
    /// copy one build wrote - which may write what the commit holds otherwise - is never read by another; and one build
    /// reading it again reads its own copy. Red where a copy's name holds no build (CommittedHarness.AddressOf), or the
    /// build that writes it is not the one it is given (CommittedHarness.MaterializeAsync).
    /// </summary>
    [Fact]
    public async Task TwoBuildsOfTheTool_ReadingOneTree_ReadTwoCopies()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());
        temp.WriteFile(Path.Combine(".harness-config", "toolchain.cmake"), "set(X 1)\n");
        await harness.CommitAllAsync(temp.Path, "toolchain", Token);

        var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, temp.Path, HeadTaken.AsTheCallBegan, Token))!;
        var store = temp.Beside("committed-");
        const string Older = "0.7.2+1111111111111111111111111111111111111111";
        const string Newer = "0.7.3+2222222222222222222222222222222222222222";

        try
        {
            var older = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, Older, NeverLeft, Token);
            var newer = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, Newer, NeverLeft, Token);
            var again = await CommittedHarness.MaterializeAsync(harness.GitClient, harness.FileSystem, harness.FilePermissions, head, Worktrees, store, Older, NeverLeft, Token);

            // Each address holds the names init's keep files leave out of the copy, as every copy's does.
            Assert.Equal(
                (Path.Combine(store, await AddressAsync(harness, temp.Path, head.Commit, Worktrees, Older)), Path.Combine(store, await AddressAsync(harness, temp.Path, head.Commit, Worktrees, Newer)), older.Root, true),
                (older.Root, newer.Root, again.Root, File.Exists(Path.Combine(newer.Root, ".harness-config", "toolchain.cmake"))));
        }
        finally
        {
            SyncKit.DeleteIfPresent(store);
        }
    }

    /// <summary>
    /// A copy's name is one digest, as long as a SHA-256 is in hex whatever the tree id's length - a SHA-1 repository's
    /// 40 characters or a SHA-256 one's 64 - of the tree id, the build of the tool and each name left out, each ended by a
    /// NUL; and another tree, another build or another name left out is another name. Red where the name is the tree id
    /// and a digest side by side, or the digest leaves the tree, the build or the names out of it
    /// (CommittedHarness.AddressOf).
    /// </summary>
    [Fact]
    public void ACopysName_IsOneDigestOfItsTreeBuildAndNamesLeftOut_AsLongAsADigestWhateverTheTreeIds()
    {
        const string Sha1Tree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";
        const string Sha256Tree = "6ef19b41225c5369f1c104d45d8d85efa9b057b53b14b4b9b939dd74decc5321";
        const string Build = "0.7.3+2222222222222222222222222222222222222222";
        string[] none = [];
        string[] one = [".harness-config/wt/keep.txt"];

        var names = new[]
        {
            CommittedHarness.AddressOf(Sha1Tree, Build, none),
            CommittedHarness.AddressOf(Sha256Tree, Build, none),
            CommittedHarness.AddressOf(Sha1Tree, "0.7.2+1111111111111111111111111111111111111111", none),
            CommittedHarness.AddressOf(Sha1Tree, Build, one),
        };

        Assert.Equal(
            [Digest(Sha1Tree, Build, none), Digest(Sha256Tree, Build, none), Digest(Sha1Tree, "0.7.2+1111111111111111111111111111111111111111", none), Digest(Sha1Tree, Build, one)],
            names);
        Assert.Equal([64, 64, 64, 64], names.Select(name => name.Length));
        Assert.Equal(4, names.Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>
    /// The name the copy of <paramref name="commit"/>'s .harness-config is kept by, as git tells it: the SHA-256 of the tree
    /// id of the directory, the build of the tool that writes it - <paramref name="build"/>, this one's where none is given -
    /// and each name the tool leaves out of the copy, each ended by a NUL, the names in git's order.
    /// </summary>
    internal static async Task<string> AddressAsync(HarnessFactory harness, string tree, string commit, string worktrees, string? build = null)
    {
        var id = (await harness.RunGitAsync(tree, ["rev-parse", $"{commit}:.harness-config"], Token)).StandardOutput.Trim();
        var unheld = HarnessConfigAtHead.Unheld(worktrees);
        var leftOut = (await harness.RunGitAsync(tree, ["ls-tree", "-r", "--name-only", "-z", commit, "--", ".harness-config"], Token)).StandardOutput
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(name => TreeFloor.Covers(unheld, name));

        return Digest(id, build ?? CommittedHarness.Build, leftOut);
    }

    /// <summary>
    /// The SHA-256, in lower-case hex, of <paramref name="tree"/>, <paramref name="build"/> and each of
    /// <paramref name="names"/>, each ended by a NUL.
    /// </summary>
    private static string Digest(string tree, string build, IEnumerable<string> names)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(names.Prepend(build).Prepend(tree).Select(name => name + "\0")))));

    /// <summary>Whether <paramref name="file"/> is marked as one no one writes: its read-only attribute on Windows, no write bit elsewhere.</summary>
    private static bool ReadOnly(string file)
    {
        if (OperatingSystem.IsWindows())
        {
            return File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly);
        }

        return (File.GetUnixFileMode(file) & (UnixFileMode.UserWrite | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) == 0;
    }

    /// <summary>Puts a link at <paramref name="link"/>, from the tree's top, holding <paramref name="target"/>, in the index alone.</summary>
    private static async Task LinkAsync(HarnessFactory harness, TempDirectory temp, string link, string target)
    {
        var text = Path.Combine(temp.Path, "..", $"link-{Guid.NewGuid():N}.txt");

        await File.WriteAllTextAsync(text, target, Token);

        try
        {
            var blob = (await harness.RunGitAsync(temp.Path, ["hash-object", "-w", "--", text], Token)).StandardOutput.Trim();

            await harness.RunGitAsync(temp.Path, ["update-index", "--add", "--cacheinfo", $"120000,{blob},{link}"], Token);
        }
        finally
        {
            File.Delete(text);
        }
    }

    /// <summary>
    /// Where a run given <paramref name="committed"/> hands a build <paramref name="path"/>, a word as configured read from
    /// the tree's top - a toolchain's file (CommittedHarness.HandedToTheBuild): a whole path at the copy every call reads.
    /// </summary>
    private static string HandedToTheBuild(CommittedHarness committed, string path)
        => committed.HandedToTheBuild(LineWord.Written(path), committed.Tree, Build, By);

    /// <summary>
    /// A file system whose read of <paramref name="name"/> under <paramref name="store"/> opens and then fails as it is
    /// copied, and which holds the part-copy that read is copied into open as it is written, as another program would on
    /// Windows, so the part-copy cannot be removed.
    /// </summary>
    private sealed class UnreadAsCopied(IFileSystem inner, string store, string name) : PassThroughFileSystem(inner)
    {
        /// <summary>What holds the part-copy, once it is begun.</summary>
        public FileStream? Holder { get; private set; }

        public override Stream OpenRead(string path)
            => path.StartsWith(store, StringComparison.Ordinal) && string.Equals(Path.GetFileName(path), name, StringComparison.Ordinal)
                ? new FailingRead()
                : base.OpenRead(path);

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
            => base.WriteAtomic(path, written =>
            {
                if (string.Equals(Path.GetFileName(path), name, StringComparison.Ordinal))
                {
                    Holder = new FileStream(((FileStream)written).Name, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                }

                write(written);
            }, cancellationToken);

        /// <summary>A file opened that cannot then be read, as one another program holds.</summary>
        private sealed class FailingRead : MemoryStream
        {
            public override int Read(byte[] buffer, int offset, int count) => throw new IOException("The file is held by another program");

            public override int Read(Span<byte> buffer) => throw new IOException("The file is held by another program");
        }
    }

    /// <summary>
    /// The file system, whose every read of a file named <paramref name="name"/> in <paramref name="store"/> is refused as
    /// one another program holds, and which counts each write there.
    /// </summary>
    private sealed class HeldFile(IFileSystem inner, string store, string name) : PassThroughFileSystem(inner)
    {
        public int Writes { get; private set; }

        public override Stream OpenRead(string path)
            => path.StartsWith(store, StringComparison.Ordinal) && string.Equals(Path.GetFileName(path), name, StringComparison.Ordinal)
                ? throw new IOException("The file is held by another program")
                : base.OpenRead(path);

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Writes += path.StartsWith(store, StringComparison.Ordinal) ? 1 : 0;
            base.WriteAtomic(path, write, cancellationToken);
        }

        public override void CreateDirectory(string path)
        {
            Writes += path.StartsWith(store, StringComparison.Ordinal) ? 1 : 0;
            base.CreateDirectory(path);
        }
    }

    /// <summary>Counts each write under <paramref name="store"/>: a file written or copied there, a directory made or moved there.</summary>
    private sealed class StoreWrites(IFileSystem inner, string store) : PassThroughFileSystem(inner)
    {
        public int Count { get; private set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Counted(path);
            base.WriteAtomic(path, write, cancellationToken);
        }

        public override void CopyFile(string source, string destination, bool overwrite = false)
        {
            Counted(destination);
            base.CopyFile(source, destination, overwrite);
        }

        public override void CreateDirectory(string path)
        {
            Counted(path);
            base.CreateDirectory(path);
        }

        public override Task MoveDirectoryAsync(string source, string destination, CancellationToken cancellationToken)
        {
            Counted(destination);
            return base.MoveDirectoryAsync(source, destination, cancellationToken);
        }

        private void Counted(string path)
        {
            if (path.StartsWith(store, StringComparison.Ordinal))
            {
                Count++;
            }
        }
    }

    /// <summary>
    /// A file system whose move of a directory finds a directory put at its destination first - empty, no copy - and is
    /// refused with <paramref name="failure"/>, as a move that refuses a place already there is.
    /// </summary>
    private sealed class MoveMetByEmpty(IFileSystem inner, Exception failure) : PassThroughFileSystem(inner)
    {
        public override Task MoveDirectoryAsync(string source, string destination, CancellationToken cancellationToken)
        {
            base.CreateDirectory(destination);

            return Task.FromException(failure);
        }
    }

    /// <summary>
    /// Refuses every move of a part into place with <paramref name="failure"/>, an empty directory made where it was to go,
    /// as <see cref="MoveMetByEmpty"/> does, and holds the part so it cannot be removed (<see cref="Part"/>).
    /// </summary>
    private sealed class MoveMetByEmptyPartHeld(IFileSystem inner, Exception failure) : PassThroughFileSystem(inner)
    {
        /// <summary>The part whose move was refused, once one was.</summary>
        public string? Part { get; private set; }

        public override Task MoveDirectoryAsync(string source, string destination, CancellationToken cancellationToken)
        {
            Part = source;
            base.CreateDirectory(destination);

            return Task.FromException(failure);
        }

        public override void DeleteDirectory(string path)
        {
            if (string.Equals(path, Part, StringComparison.Ordinal))
            {
                throw new IOException("it is held");
            }

            base.DeleteDirectory(path);
        }
    }

    /// <summary>
    /// Ends every move of a part into place by what <paramref name="ending"/> makes - a stop, a refusal - and holds the part
    /// so it cannot be removed (<see cref="Part"/>).
    /// </summary>
    private sealed class MoveEndedPartHeld(IFileSystem inner, Func<Exception> ending) : PassThroughFileSystem(inner)
    {
        /// <summary>The part whose move was ended, once one was.</summary>
        public string? Part { get; private set; }

        public override Task MoveDirectoryAsync(string source, string destination, CancellationToken cancellationToken)
        {
            Part = source;

            return Task.FromException(ending());
        }

        public override void DeleteDirectory(string path)
        {
            if (string.Equals(path, Part, StringComparison.Ordinal))
            {
                throw new IOException("it is held");
            }

            base.DeleteDirectory(path);
        }
    }

    /// <summary>
    /// Runs <paramref name="during"/> whole as the first part of a copy under <paramref name="store"/> is about to be made -
    /// another call writing the same copy, finished first - then refuses that part with <paramref name="failure"/>, as a
    /// full disk refuses a directory.
    /// </summary>
    private sealed class PartRefused(IFileSystem inner, string store, Exception failure, Func<Task> during) : PassThroughFileSystem(inner)
    {
        private bool _ran;

        public override void CreateDirectory(string path)
        {
            if (!_ran && path.StartsWith(store, StringComparison.Ordinal) && path.Contains(CommittedHarness.PartMark, StringComparison.Ordinal))
            {
                _ran = true;
                Task.Run(during).GetAwaiter().GetResult();
                throw failure;
            }

            base.CreateDirectory(path);
        }
    }

    /// <summary>
    /// Runs <paramref name="during"/> whole as the first file under <paramref name="store"/> is about to be written: another
    /// call writing the same copy at once, finished before this one writes on.
    /// </summary>
    private sealed class Interleaved(IFileSystem inner, string store, Func<Task> during) : PassThroughFileSystem(inner)
    {
        private bool _ran;

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (!_ran && path.StartsWith(store, StringComparison.Ordinal))
            {
                _ran = true;
                Task.Run(during).GetAwaiter().GetResult();
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>
    /// Runs <paramref name="during"/> whole as the first file under <paramref name="store"/> is about to be written, as
    /// <see cref="Interleaved"/> does - another call writing the same copy, its move first - and holds this call's part so
    /// it cannot be removed (<see cref="Part"/>).
    /// </summary>
    private sealed class InterleavedPartHeld(IFileSystem inner, string store, Func<Task> during) : PassThroughFileSystem(inner)
    {
        private bool _ran;

        /// <summary>The part whose removal was refused, once one was.</summary>
        public string? Part { get; private set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (!_ran && path.StartsWith(store, StringComparison.Ordinal))
            {
                _ran = true;
                Task.Run(during).GetAwaiter().GetResult();
            }

            base.WriteAtomic(path, write, cancellationToken);
        }

        public override void DeleteDirectory(string path)
        {
            if (path.StartsWith(store, StringComparison.Ordinal) && path.Contains(CommittedHarness.PartMark, StringComparison.Ordinal))
            {
                Part = path;

                throw new IOException("it is held");
            }

            base.DeleteDirectory(path);
        }
    }

    /// <summary>
    /// This machine's permissions, with whether each file was last set able to run - on every system, Windows among them,
    /// which keeps no such bit with a file.
    /// </summary>
    private sealed class RecordingPermissions(IFilePermissions real) : IFilePermissions
    {
        public Dictionary<string, bool> Executable { get; } = new(StringComparer.Ordinal);

        public bool KeepsExecutable => real.KeepsExecutable;

        public bool IsRecordedExecutable(string path) => real.IsRecordedExecutable(path);

        public void ProtectSecret(string path) => real.ProtectSecret(path);

        public bool IsExecutable(string path) => real.IsExecutable(path);

        public void SetExecutable(string path, bool executable)
        {
            Executable[path] = executable;
            real.SetExecutable(path, executable);
        }

        public void SetReadOnly(string path) => real.SetReadOnly(path);

        public void CopyMode(string from, string to) => real.CopyMode(from, to);

        public bool IsPrivate(string path) => real.IsPrivate(path);

        public bool IsWritableByOthers(string path) => real.IsWritableByOthers(path);
    }
}
