using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Codebase;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// What the codebase graph starts and loads of a tree's own toolchain (<see cref="GraphToolchain"/>): inside the operating
/// system's isolation where the tree may hold what agents wrote, nothing at all where one is required and there is none, and as
/// a person's own build runs it where the tree is theirs.
/// </summary>
public sealed class GraphToolchainTests
{
    private const string Project = "app/app.toyproj";

    private static readonly CancellationToken Token = TestContext.Current.CancellationToken;

    /// <summary>A tree whose toy project its toolchain installs before its files are bound, committed.</summary>
    private static async Task<CodebaseGraphTree> TreeAsync(TestIsolation isolation, HarnessConfig? config = null, bool onceFolded = false)
    {
        var tree = await CodebaseGraphTree.CreateAsync();
        tree.Isolation = isolation;
        tree.AgentsWork = config is null ? null : new GraphAgentsWork(config, tree.Layout) { OnceFolded = onceFolded };
        tree.Resolving(new ToyResolver([], installs: true));
        tree.ToyProject(Project);
        tree.Write("app/kept.toy", "class Kept\n");
        tree.Write("app/caller.toy", "class Caller\ncall Kept\n");
        await tree.CommitAsync();
        return tree;
    }

    /// <summary>
    /// What a tree that may hold agents' work starts is held inside the isolation decided for it, which lets it write the tree and
    /// the graph's one folder for its files, and never the graph's records; it is decided once for the tree, whatever syncs follow, what could not be made ready before it said then. Red where a
    /// resolver's child is started plain.
    /// </summary>
    [Fact]
    public async Task TheToolchainOfATreeOfAgentsWork_RunsInsideTheIsolation_DecidedOnce()
    {
        var mechanism = new PassThroughMechanism();
        var isolation = TestIsolation.Under(mechanism, unreadied: "no first command ran");
        using var tree = await TreeAsync(isolation, new HarnessConfig());

        await tree.SyncAsync();

        Assert.Same(mechanism, Assert.Single(tree.ToyToolchain.Started).Isolation?.Mechanism);
        var ground = Assert.Single(isolation.Executions);
        var temporary = Path.Combine(tree.Run.GraphResolvedDirectory("base"), GraphToolchains.TemporaryFolder);
        Assert.Equal((IsolatedExecution.Toolchain, false), (ground.Kind, ground.WritesGit));
        Assert.Equal([tree.Tree], ground.Trees);
        Assert.Equal([tree.Tree, temporary], ground.WritableRoots);
        Assert.True(Directory.Exists(temporary));

        File.Delete(Path.Combine(tree.Tree, "app", ToyToolchain.Lock));
        await tree.SyncAsync();

        Assert.Equal(2, tree.ToyToolchain.Started.Count);
        Assert.Single(isolation.Executions);
        Assert.Null(GraphToolchain.Current);
        tree.Output.Received(1).Info("graph", "no first command ran");
    }

    /// <summary>
    /// A resolver is asked of agents' work with its toolchain held inside the isolation outside a sync too: as a change's sides are compared, and as a view is read by a process
    /// that never synced it, which links it again and asks which generators its build runs. Red where either is asked with nothing held.
    /// </summary>
    [Fact]
    public async Task AComparisonAndARead_AskAResolverOfAgentsWorkInsideTheIsolation_AsASyncDoes()
    {
        var isolation = TestIsolation.Under(new PassThroughMechanism());
        using var tree = await CodebaseGraphTree.CreateAsync();
        var asked = new Asked(new ToyResolver([]));
        tree.Isolation = isolation;
        tree.AgentsWork = new GraphAgentsWork(new HarnessConfig(), tree.Layout);
        tree.Resolving(asked);
        tree.Write("a.toy", "class A\n");
        tree.Write("b.toy", "class B\ncall A\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        tree.Write("a.toy", "class A2\n");
        asked.Held.Clear();

        var file = Path.Combine(tree.Tree, "a.toy");
        var side = new CodeFileSides("a.toy", new CodeFileSide.Blob((await tree.RunGitAsync("rev-parse", "HEAD:a.toy")).Trim()), new CodeFileSide.Bytes(file, DssHarness.Core.FileSystem.FileContentHash.Of(await File.ReadAllBytesAsync(file, Token))));
        await tree.Service.CompareAsync(tree.Request(), [side], reach: true, Token);

        Assert.Contains((nameof(ICodeGraphResolver.BindVersionAsync), true), asked.Held);
        Assert.DoesNotContain(asked.Held, one => !one.Inside);
        asked.Held.Clear();

        Directory.Delete(tree.Run.GraphLookupsDirectory, recursive: true);
        using var read = (await tree.Restarted().ReadOnlyAsync())!;

        Assert.Equal([(nameof(ICodeGraphResolver.GeneratingAsync), true)], asked.Held);
        Assert.False(GraphToolchain.IsDecided);
    }

    /// <summary><paramref name="inner"/>, keeping of each question that may start a toolchain whether a child of it would start inside the isolation.</summary>
    private sealed class Asked(ICodeGraphResolver inner) : ICodeGraphResolver
    {
        public List<(string Member, bool Inside)> Held { get; } = [];

        public string Language => inner.Language;

        public IResolverPreparationEntry? Preparation => inner.Preparation;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => Seen(inner.JudgeAsync(tree, cancellationToken));

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default) => Seen(inner.BindAsync(request, cancellationToken));

        public Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(CodeGraphVersion version, CancellationToken cancellationToken = default) => Seen(inner.BindVersionAsync(version, cancellationToken));

        public bool TellsOfGenerators(CodeGraphFile file) => true;

        public Task<CodeGraphGenerated> GeneratingAsync(CodeGraphGenerating request, CancellationToken cancellationToken = default) => Seen(inner.GeneratingAsync(request, cancellationToken));

        public Task<Func<string, CodeGraphUnits>> UnitsOfAsync(CodeGraphTree tree, Func<string, FileExtract?> held, IReadOnlySet<string> changed, CancellationToken cancellationToken = default) => Seen(inner.UnitsOfAsync(tree, held, changed, cancellationToken));

        private T Seen<T>(T answer, [System.Runtime.CompilerServices.CallerMemberName] string member = "")
        {
            Held.Add((member, GraphToolchain.Held(new ProcessRequest { FileName = "tool" }).Isolation is not null));
            return answer;
        }
    }

    /// <summary>
    /// A person's own tree is started as their build of it is, and nothing is asked of the isolation; so is the checkout a run starts
    /// from, until the run folded something into it. Red where a run's base is held from its first sync, or never.
    /// </summary>
    [Fact]
    public async Task APersonsOwnTree_RunsAsItsBuildDoes_AndARunsBaseUntilSomethingIsFoldedIntoIt()
    {
        var own = TestIsolation.Under(new PassThroughMechanism());
        using var persons = await TreeAsync(own);
        await persons.SyncAsync();
        Assert.Null(Assert.Single(persons.ToyToolchain.Started).Isolation);
        Assert.Empty(own.Executions);

        var isolation = TestIsolation.Under(new PassThroughMechanism());
        using var tree = await TreeAsync(isolation, new HarnessConfig(), onceFolded: true);
        await tree.SyncAsync();
        Assert.Null(Assert.Single(tree.ToyToolchain.Started).Isolation);

        await File.WriteAllTextAsync(tree.Run.FoldsFile, "{}\n", Token);
        File.Delete(Path.Combine(tree.Tree, "app", ToyToolchain.Lock));
        await tree.SyncAsync();
        Assert.NotNull(tree.ToyToolchain.Started[^1].Isolation);
        Assert.Single(isolation.Executions);
    }

    /// <summary>
    /// What an earlier run folded into the main checkout is agents' work while no commit took it, for a run that starts from it as for a person's own ask there; once it is committed the
    /// checkout is a person's again, for the next process. A ledger that does not read may owe anything. Red where a run asks only its own folds.
    /// </summary>
    [Fact]
    public async Task AFoldOfARunBefore_IsAgentsWork_UntilItIsCommitted()
    {
        var isolation = TestIsolation.Under(new PassThroughMechanism());
        using var tree = await TreeAsync(isolation, new HarnessConfig(), onceFolded: true);
        var earlier = OrchestratorLayout.Of(tree.Layout, "earlier");
        tree.Harness.RunStands(earlier, DateTimeOffset.UnixEpoch);
        await tree.SyncAsync();
        Assert.Null(Assert.Single(tree.ToyToolchain.Started).Isolation);

        tree.Write("app/kept.toy", "class Kept\nclass Folded\n");
        tree.Store.UpdateFolds(earlier, _ => new FlowFoldChange(Folds:
        [
            new FlowFoldEntry("f1", "fold", 1, "fold", "a1", "applied", DateTimeOffset.UnixEpoch, [new FlowFoldPath("app/kept.toy", "written", null, new string('a', 64), Changed: true)], [], SettledAt: DateTimeOffset.UnixEpoch),
        ]));
        await tree.SyncAsync();
        await AgainAsync();
        Assert.NotNull(tree.ToyToolchain.Started[^1].Isolation);

        await tree.CommitAsync();
        await AgainAsync();
        Assert.NotNull(tree.ToyToolchain.Started[^1].Isolation);
        tree.Restarted();
        await AgainAsync();
        Assert.Null(tree.ToyToolchain.Started[^1].Isolation);

        await File.WriteAllTextAsync(earlier.FoldsFile, "no ledger", Token);
        await AgainAsync();
        Assert.NotNull(tree.ToyToolchain.Started[^1].Isolation);

        var context = new HarnessContext(tree.Layout, new HarnessConfig());
        Assert.True(GraphAgentsWork.OfCheckout(context, tree.Harness.Platform)!.OnceFolded);

        async Task AgainAsync()
        {
            File.Delete(Path.Combine(tree.Tree, "app", ToyToolchain.Lock));
            await tree.SyncAsync();
        }
    }

    /// <summary>
    /// A refusal that passes is asked again by the next sync, which then binds inside the isolation, and one that was decided is kept; what it said of the one that ran without is said once a tree.
    /// Red where the first decision is kept whatever it was.
    /// </summary>
    [Fact]
    public async Task ADecisionWithNoMechanism_IsAskedAgain_ByTheNextSync()
    {
        var refusing = true;
        var none = TestIsolation.UnavailableToExecutions("no sandbox is here", "install one");
        var held = TestIsolation.Under(new PassThroughMechanism());
        var isolation = new TestIsolation(execution: (config, ground) => (refusing ? none : held).ForExecutionAsync(config, ground, "main", Token).GetAwaiter().GetResult());
        using var tree = await TreeAsync(isolation, new HarnessConfig());
        await tree.SyncAsync();
        await tree.SyncAsync();
        Assert.Empty(tree.ToyToolchain.Started);

        refusing = false;
        await tree.SyncAsync();
        await tree.SyncAsync();

        Assert.NotNull(Assert.Single(tree.ToyToolchain.Started).Isolation);
        Assert.Empty((await CodebaseGraphToolTests.QueriesAsync(tree)).Affecting.Lacking);
        Assert.Single(held.Executions);
        Assert.True(none.Executions.Count > 1);
    }

    /// <summary>
    /// Where the isolation is required and this machine has none, a comparison of a C# tree's change is answered, not ended: what tells its files' build units may not run, so each file is said not compared, with
    /// why. Red where the refusal passes out of it.
    /// </summary>
    [Fact]
    public async Task WithNoMechanismWhereItIsRequired_AComparisonOfCSharp_IsAnswered_SayingWhy()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Isolation = TestIsolation.UnavailableToExecutions("no sandbox is here", "install one");
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.AgentsWork = new GraphAgentsWork(new HarnessConfig(), tree.Layout);
        tree.Project("App.csproj");
        tree.Write("A.cs", "public class A { }\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        tree.Write("A.cs", "public class B { }\n");

        var file = Path.Combine(tree.Tree, "A.cs");
        var side = new CodeFileSides("A.cs", new CodeFileSide.Blob((await tree.RunGitAsync("rev-parse", "HEAD:A.cs")).Trim()), new CodeFileSide.Bytes(file, DssHarness.Core.FileSystem.FileContentHash.Of(await File.ReadAllBytesAsync(file, Token))));
        var compared = await tree.Service.CompareAsync(tree.Request(), [side], reach: true, Token);

        Assert.Contains("no sandbox is here", Assert.Single(compared.Files).Uncompared, StringComparison.Ordinal);
    }

    /// <summary>
    /// Where the isolation is required and this machine has none, nothing of the tree's toolchain is started: its language is said
    /// lacking, in the isolation's words, so what a change reaches runs whole. Where it is preferred, it runs with none, as a build
    /// of agents' work does, which is said once.
    /// </summary>
    [Fact]
    public async Task WithNoMechanism_NothingRunsWhereItIsRequired_AndItIsSaidWhereItIsPreferred()
    {
        using var required = await TreeAsync(TestIsolation.UnavailableToExecutions("no sandbox is here", "install one"), new HarnessConfig());
        await required.SyncAsync();

        Assert.Empty(required.ToyToolchain.Started);
        var why = Assert.Single((await CodebaseGraphToolTests.QueriesAsync(required)).Affecting.Lacking).Lack.Why;
        Assert.Contains("no toolchain is run here over what the agents wrote", why, StringComparison.Ordinal);
        Assert.Contains("no sandbox is here", why, StringComparison.Ordinal);

        var preferred = new HarnessConfig { AgentPolicy = new AgentPolicyConfig { Isolation = AgentIsolationMode.Preferred } };
        using var tree = await TreeAsync(TestIsolation.UnavailableToExecutions("no sandbox is here", "install one"), preferred);
        await tree.SyncAsync();
        File.Delete(Path.Combine(tree.Tree, "app", ToyToolchain.Lock));
        await tree.SyncAsync();

        Assert.Equal(2, tree.ToyToolchain.Started.Count);
        Assert.All(tree.ToyToolchain.Started, started => Assert.Null(started.Isolation));
        tree.Output.Received(1).Info("graph", Arg.Is<string>(said => said.Contains("no isolation of the operating system's", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A file is loaded into this process for a tree of agents' work only where it stands in none of the folders they write - their tree, and every
    /// cache of the isolation's, another scope's as this tree's own - told of the file as it is open, whatever it was opened by: a link that leads there, and on Windows a
    /// device's name of it or this machine's own share. One that is no local file, or cannot be told, is not loaded either; for a person's own tree, any is.
    /// Red where its path is judged by its spelling, or the places are this tree's alone.
    /// </summary>
    [Fact]
    public async Task WhatStandsWhereAgentsWrite_IsNotLoadedHere_HoweverItIsReached()
    {
        using var outside = new TempDirectory();
        using var home = new TempDirectory();
        using var tree = new TempDirectory();
        var harness = new HarnessFactory();
        var isolation = new TestIsolation { GroundReader = Homed(harness, home) };
        var platform = new HomedPlatform(home.Path);
        var cache = Path.Combine(UserState.IsolationDirectory(home.Path, platform.Current, _ => null), IsolationCaches.Directory, "another", "sdk");
        string[] Put(string folder)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "tool.dll"), "it");
            return [Path.Combine(folder, "tool.dll")];
        }

        var inside = Put(tree.Combine("sdk"))[0];
        var cached = Put(cache)[0];
        var installed = Put(outside.Combine("sdk"))[0];
        TestLinks.DirectoryLink(outside.Combine("latest"), tree.Combine("sdk"));
        TestLinks.DirectoryLink(tree.Combine("leaving"), outside.Combine("sdk"));
        var layout = new HarnessLayout(tree.Path, tree.Path);
        using var toolchains = new GraphToolchains(isolation, harness.FileSystem, WindowsDouble.Disks(), platform, harness.Output, new AgentsWork(harness.FileSystem, harness.GitClient, harness.OrchestrationStore, new ProcessIdentity(new HostPlatform())));
        var request = new CodebaseGraphSync(layout, CodebaseGraphTree.RecordLess(layout, "run"), CodebaseGraphShape.Default, "worktrees", false, "test") { AgentsWork = new GraphAgentsWork(new HarnessConfig(), layout) };
        List<string> reached = [inside, cached, outside.Combine("latest", "tool.dll")];

        if (OperatingSystem.IsWindows())
        {
            reached.AddRange([$@"\\?\{inside}", $@"\\.\{inside}"]);
        }

        Assert.All(reached, path => Assert.Null(KeptOut(path)));

        using (var held = (await toolchains.OfAsync(request.AgentsWork, request.Run, request.Tree, tree.Combine("resolved"), [], Token))!.Enter())
        {
            Assert.Null(KeptOut(installed));
            Assert.Null(KeptOut(tree.Combine("leaving", "tool.dll")));
            Assert.All(reached, path => Assert.StartsWith($"'{path}' stands in '", KeptOut(path)!, StringComparison.Ordinal));
            Assert.Contains("cannot be told", GraphToolchain.KeptOut(harness.FileSystem, new MemoryStream(), "it")!, StringComparison.Ordinal);

            if (OperatingSystem.IsWindows() && $@"\\localhost\{installed[0]}$\{installed[3..]}" is var shared && File.Exists(shared))
            {
                Assert.Contains("is on no drive of this machine", KeptOut(shared)!, StringComparison.Ordinal);
            }
        }

        string? KeptOut(string path)
        {
            using var opened = harness.FileSystem.OpenRead(path);
            return GraphToolchain.KeptOut(harness.FileSystem, opened, path);
        }
    }

    /// <summary>
    /// What a child is to run with no repository's folder above it is copied where the tool alone writes: below the isolation's own directory, in no tree and no
    /// folder the tree's work may write, and with nothing isolated in the machine's temporary directory; and the isolation is told a child reads it, or one below
    /// the system's temporary directory would not stand inside. Red where it is a folder a child writes, or one it is not told of.
    /// </summary>
    [Fact]
    public async Task WhatAChildRunsOutsideEveryTree_StandsWhereNoChildWrites()
    {
        using var home = new TempDirectory();
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var platform = new HomedPlatform(home.Path);
        var profile = new IsolationProfile([], [new IsolatedWrite(temp.Combine("tree"), Directory: true, Writable: true)]);
        var isolation = new TestIsolation(execution: (config, ground) => new ExecutionIsolation(ground.Kind, AgentIsolationMode.Of(config), new PassThroughMechanism(), profile, null, null)) { GroundReader = Homed(harness, home) };
        var layout = new HarnessLayout(temp.Path, temp.Path);
        using var toolchains = new GraphToolchains(isolation, harness.FileSystem, WindowsDouble.Disks(), platform, harness.Output, new AgentsWork(harness.FileSystem, harness.GitClient, harness.OrchestrationStore, new ProcessIdentity(new HostPlatform())));
        var request = new CodebaseGraphSync(layout, CodebaseGraphTree.RecordLess(layout, "run"), CodebaseGraphShape.Default, "worktrees", false, "test") { AgentsWork = new GraphAgentsWork(new HarnessConfig(), layout) };

        Assert.Equal(harness.FileSystem.TemporaryDirectory, GraphToolchain.OutsideTreesIn(harness.FileSystem));

        using (var held = (await toolchains.OfAsync(request.AgentsWork, request.Run, request.Tree, temp.Combine("resolved"), [], Token))!.Enter())
        {
            var outside = GraphToolchain.OutsideTreesIn(harness.FileSystem);
            Assert.True(Directory.Exists(outside));
            Assert.Equal(Path.Combine(UserState.IsolationDirectory(home.Path, platform.Current, _ => null), IsolationCaches.OutsideDirectory), outside);
            Assert.Equal([outside], Assert.Single(isolation.Executions).Reads);
            Assert.DoesNotContain(profile.Writes, write => PathContainment.IsInsideOrSame(write.Path, outside, platform.PathComparison));
        }
    }

    private static HiddenGroundReader Homed(HarnessFactory harness, TempDirectory home)
        => new(harness.FileSystem, Elevation.User, new DssHarness.Core.Secrets.AgentKeyStore(harness.FileSystem, FilePermissionsFactory.Create(), Elevation.User), _ => null);

    /// <summary>
    /// What a child wrote is copied into another folder a child writes with when each file was written, its folders are named and its files read, and none of
    /// these by a link: one in place of a folder is no folder, holds no file, and ends the copy, named; one where the copy goes is refused, never written through.
    /// </summary>
    [Fact]
    public void AFolderAChildWrites_IsCopiedIntoAnotherAndRead_WithNoLinkFollowed()
    {
        using var temp = new TempDirectory();
        using var victim = new TempDirectory();
        victim.WriteFile("theirs.txt", "theirs");
        var files = new HarnessFactory().FileSystem;
        var (from, into) = (new ToolFolder(files, temp.Path, temp.Combine("from")), new ToolFolder(files, temp.Path, temp.Combine("into")));
        Assert.Null(from.TakeInto(into, Token));
        Assert.Empty(from.Folders());

        var written = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(temp.WriteFile("from/a/b/one.txt", "one"), written);
        temp.WriteFile("from/a/two.txt", "two");

        Assert.Null(from.TakeInto(into, Token));
        Assert.Equal("one", File.ReadAllText(temp.Combine("into", "a", "b", "one.txt")));
        Assert.Equal(written, File.GetLastWriteTimeUtc(temp.Combine("into", "a", "b", "one.txt")));
        Assert.Equal("two"u8.ToArray(), into.Below("a").Read("two.txt"));
        Assert.Null(into.Below("a").Read("b"));
        Assert.Null(into.Below("a").Read("none.txt"));

        TestLinks.DirectoryLink(temp.Combine("from", "linked"), victim.Path);
        Assert.Equal(["a"], from.Folders());
        Assert.Null(from.Below("linked").Read("theirs.txt"));
        Assert.Equal("linked", from.TakeInto(into, Token));

        Directory.Delete(temp.Combine("into", "a"), recursive: true);
        TestLinks.DirectoryLink(temp.Combine("into", "a"), victim.Path);
        Assert.Throws<LinkOnTheWayException>(() => from.Below("a").TakeInto(into.Below("a"), Token));
        Assert.Equal(["theirs.txt"], Directory.EnumerateFileSystemEntries(victim.Path).Select(Path.GetFileName));
    }

    /// <summary>
    /// A folder a child writes is made, emptied, removed and taken from without following a link a child left in it, or in place of a folder above it:
    /// the link goes as itself, and what it leads to stays as it was. A link or a pipe among what is taken ends the taking, named. Red where
    /// any of them is done by its path.
    /// </summary>
    [Fact]
    public void AFolderAChildWrites_IsActedOnWithNoLinkFollowed()
    {
        using var temp = new TempDirectory();
        using var victim = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(victim.Combine("0")).FullName, "theirs.txt"), "theirs");
        var written = new ToolFolder(files, temp.Path, temp.Combine("written"));
        var run = written.Below("record").Below("0");

        void Untouched() => Assert.Equal(["0", Path.Combine("0", "theirs.txt")], Directory.EnumerateFileSystemEntries(victim.Path, "*", SearchOption.AllDirectories).Select(entry => Path.GetRelativePath(victim.Path, entry)).Order(StringComparer.Ordinal));

        void Linked(string at)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(at)!);
            TestLinks.DirectoryLink(at, victim.Path);
        }

        // In place of a folder above the one made, then of one removed, then of the one it is in.
        Linked(temp.Combine("written", "record"));
        run.Fresh();
        Untouched();
        Assert.Empty(Directory.EnumerateFileSystemEntries(run.Path));
        Assert.False(files.IsLink(temp.Combine("written", "record")));

        written.Remove();
        Linked(temp.Combine("written", "record"));
        run.Remove();
        Untouched();
        Assert.False(Path.Exists(temp.Combine("written", "record")));

        // A child took its whole folder away, and left a link by its name.
        Directory.Delete(temp.Combine("written"));

        Linked(temp.Combine("written"));
        written.Keep(new HashSet<string>());
        Untouched();
        written.Remove();
        Untouched();
        Assert.False(Path.Exists(temp.Combine("written")));

        // Among what is kept, and among what is taken.
        written.Fresh();
        Linked(temp.Combine("written", "gone"));
        Directory.CreateDirectory(temp.Combine("written", "kept"));
        written.Keep(new HashSet<string>(["kept"]));
        Untouched();
        Assert.Equal([temp.Combine("written", "kept")], Directory.EnumerateFileSystemEntries(written.Path));

        File.WriteAllText(temp.Combine("written", "kept", "made.cs"), "made");
        Assert.Null(written.TakeInto(temp.Combine("taken"), Token));
        Assert.Equal("made", File.ReadAllText(temp.Combine("taken", "kept", "made.cs")));

        Linked(temp.Combine("written", "a"));
        Assert.Equal("a", written.TakeInto(temp.Combine("again"), Token));
        Untouched();
        Assert.False(File.Exists(temp.Combine("again", "a", "0", "theirs.txt")));

        written.TakeFile("a", temp.Combine("file"));
        Assert.False(File.Exists(temp.Combine("file")));
        written.Remove("a");
        Untouched();
        Assert.False(Path.Exists(temp.Combine("written", "a")));
    }

    /// <summary>
    /// Where a place of the isolation's own is on a device this tool cannot tell, no work is held over it: nothing of the tree's
    /// toolchain is started, its language said lacking with the place, and the sync ends well. Red where the sync fails for it. The device is a double's.
    /// </summary>
    [Fact]
    public async Task WhereTheIsolationCannotBeHeld_NothingRuns_AndTheSyncSaysWhy()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows links a drive letter to a device; see SpeltPathTests.ADriveLetter_IsAnotherMachines_UnlessItsDeviceIsADisks.");

        var windows = WindowsDouble.Disks();
        windows.Devices["W:"] = @"\Device\VendorDisk\Volume0";
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var isolation = new TestIsolation(execution: (config, ground) => new ExecutionIsolation(
            ground.Kind, AgentIsolationMode.Of(config), new PassThroughMechanism(), new IsolationProfile([], [new IsolatedWrite(@"W:\tree", Directory: true, Writable: true)]), null, null));
        using var toolchains = new GraphToolchains(isolation, harness.FileSystem, windows, harness.Platform, harness.Output, new AgentsWork(harness.FileSystem, harness.GitClient, harness.OrchestrationStore, new ProcessIdentity(new HostPlatform())));
        var request = new CodebaseGraphSync(layout, CodebaseGraphTree.RecordLess(layout, "run"), CodebaseGraphShape.Default, "worktrees", false, "test") { AgentsWork = new GraphAgentsWork(new HarnessConfig(), layout) };

        using (var held = (await toolchains.OfAsync(request.AgentsWork, request.Run, request.Tree, temp.Combine("resolved"), [], Token))!.Enter())
        {
            var lacking = Assert.Throws<CodeGraphLackingException>(() => GraphToolchain.Held(new ProcessRequest { FileName = "tool" }));
            Assert.Contains(@"'W:\tree' is on drive W:", lacking.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The user's own packages are read by a child of the toolchain in place, and written by none: a restore inside the isolation is
    /// told where they are, and keeps its own in the isolation's cache. Red where a package an agent's project restores comes to the user's folder.
    /// </summary>
    [Fact]
    public async Task ARestoreInsideTheIsolation_ReadsTheUsersPackagesInPlace_AndKeepsItsOwnInTheIsolationsCache()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var own = Directory.CreateDirectory(home.Combine(".nuget", "packages")).FullName;
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var isolation = new TestIsolation(execution: (config, ground) => new ExecutionIsolation(
            ground.Kind,
            AgentIsolationMode.Of(config),
            new PassThroughMechanism(),
            new IsolationProfile([], [.. ground.WritableRoots.Select(root => new IsolatedWrite(root, Directory: true, Writable: true))]) { Environment = [new("NUGET_PACKAGES", temp.Combine("cache"))] },
            null,
            null))
        {
            GroundReader = new HiddenGroundReader(harness.FileSystem, Elevation.User, new DssHarness.Core.Secrets.AgentKeyStore(harness.FileSystem, FilePermissionsFactory.Create(), Elevation.User), _ => null),
        };
        using var toolchains = new GraphToolchains(isolation, harness.FileSystem, WindowsDouble.Disks(), new HomedPlatform(home.Path), harness.Output, new AgentsWork(harness.FileSystem, harness.GitClient, harness.OrchestrationStore, new ProcessIdentity(new HostPlatform())));
        var request = new CodebaseGraphSync(layout, CodebaseGraphTree.RecordLess(layout, "run"), CodebaseGraphShape.Default, "worktrees", false, "test") { AgentsWork = new GraphAgentsWork(new HarnessConfig(), layout) };

        using var held = (await toolchains.OfAsync(request.AgentsWork, request.Run, request.Tree, temp.Combine("resolved"), [], Token))!.Enter();

        Assert.Equal((temp.Combine("cache"), own), GraphToolchain.Current!.Packages);
        Assert.Equal(own, GraphToolchain.Held(new ProcessRequest { FileName = "dotnet" }).Environment["NUGET_FALLBACK_PACKAGES"]);
    }

    /// <summary>
    /// A child of the toolchain of a tree of agents' work finds, where the user has no configuration of NuGet's, a home of the harness's own that holds the one NuGet would make -
    /// which it cannot in theirs -, below the isolation's own folder no child writes, and nothing is made in the user's; where they have one, and on Windows, whose place for it no
    /// variable moves, the child is given no other home. Red where a child is started with the user's own home and no configuration is in it.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task AChildInsideTheIsolation_IsGivenAHomeWithNuGetsConfiguration_OnlyWhereTheUserHasNone(bool theirs, bool windows)
    {
        const string Text = "<configuration><packageSources><add key=\"theirs\" value=\"https://feed.test/v3/index.json\" /></packageSources></configuration>";
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var configuration = home.Combine(".nuget", "NuGet", "NuGet.Config");

        if (theirs)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(configuration)!);
            File.WriteAllText(configuration, Text);
        }

        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var platform = new HomedPlatform(home.Path, roaming: windows ? home.Combine("AppData", "Roaming") : null, current: PlatformId.Linux);
        var isolation = new TestIsolation(execution: (config, ground) => new ExecutionIsolation(
            ground.Kind,
            AgentIsolationMode.Of(config),
            new PassThroughMechanism(),
            new IsolationProfile([], [.. ground.WritableRoots.Select(root => new IsolatedWrite(root, Directory: true, Writable: true))]),
            null,
            null))
        {
            GroundReader = new HiddenGroundReader(harness.FileSystem, platform, new DssHarness.Core.Secrets.AgentKeyStore(harness.FileSystem, FilePermissionsFactory.Create(), platform), name => name == "XDG_STATE_HOME" ? temp.Combine("state") : null),
        };
        using var toolchains = new GraphToolchains(isolation, harness.FileSystem, WindowsDouble.Disks(), platform, harness.Output, new AgentsWork(harness.FileSystem, harness.GitClient, harness.OrchestrationStore, new ProcessIdentity(new HostPlatform())));

        for (var sync = 0; sync < 2; sync++)
        {
            using var held = (await toolchains.OfAsync(new GraphAgentsWork(new HarnessConfig(), layout), CodebaseGraphTree.RecordLess(layout, "run"), temp.Path, temp.Combine("resolved"), [], Token))!.Enter();
            var given = GraphToolchain.Held(new ProcessRequest { FileName = "dotnet" }).Environment.GetValueOrDefault("DOTNET_CLI_HOME");

            if (theirs || windows)
            {
                Assert.Null(given);
                continue;
            }

            Assert.Equal(GraphToolchain.OutsideTreesIn(harness.FileSystem), Path.GetDirectoryName(given));
            Assert.Equal(DotnetHome.DefaultConfiguration, File.ReadAllText(Path.Combine(given!, ".nuget", "NuGet", "NuGet.Config")));
        }

        Assert.Equal(theirs ? [configuration] : [], new[] { ".nuget", ".dotnet" }.Select(place => home.Combine(place)).Where(Directory.Exists).SelectMany(place => Directory.EnumerateFiles(place, "*", SearchOption.AllDirectories)));
        Assert.Equal(theirs ? Text : null, theirs ? File.ReadAllText(configuration) : null);
    }

    /// <summary>
    /// An agent's C# project is bound inside this machine's own isolation for a user whose home holds nothing of .NET's or NuGet's yet, and nothing is made there; and for one who has
    /// a configuration of NuGet's, which its restore reads, and what is theirs beside it. Red where NuGet is left to make its configuration in a home it cannot write.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InsideTheSystemsOwnIsolation_ACSharpProject_IsBound_WhetherTheUserHasAConfigurationOfNuGets(bool theirs)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows no child is given a place of its own for NuGet's configuration: APPDATA, which moves it, moves every program's folder.");
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var configuration = home.Combine(".nuget", "NuGet", "NuGet.Config");
        var feed = home.Combine("feed");

        if (theirs)
        {
            Directory.CreateDirectory(feed);
            Directory.CreateDirectory(Path.GetDirectoryName(configuration)!);
            File.WriteAllText(configuration, $"<configuration><packageSources><add key=\"theirs\" value=\"{feed}\" /></packageSources></configuration>");
        }

        var kit = await OrchestrationKit.PrepareAsync(temp);
        var platform = RealIsolation.Platform();
        await RealIsolation.ProvedAsync(platform, kit.Main, system: true, string.Empty, "isolation");
        var files = new IsolatedFiles(kit.Harness.FileSystem);
        var store = new OrchestrationStore(files, kit.Harness.Output);
        var homed = new HomedPlatform(home.Path);
        var runner = new ManagedIgnoreCheckTests.ProcessesWith(RealIsolation.Runner(), new Dictionary<string, string?> { ["HOME"] = home.Path });
        using var toolchains = new GraphToolchains(RealIsolation.Isolation(platform, kit.Harness.GitClient, kit.Harness.FileSystem, home.Path), files, WindowsDouble.Disks(), homed, kit.Harness.Output, new AgentsWork(kit.Harness.FileSystem, kit.Harness.GitClient, kit.Harness.OrchestrationStore, new ProcessIdentity(new HostPlatform())));
        var graphs = new CodebaseGraphService(kit.Harness.GitClient, files, store, CodeGraphExtractors.OfThisBuild, new HostPlatform(), new RunningToolDouble(), kit.Harness.Output, TimeProvider.System, CodeGraphResolvers.OfThisBuild(runner, files, store, TestHost.System), toolchains);
        var worktree = await kit.CreateAgentAsync("a1");
        Directory.CreateDirectory(Path.Combine(worktree, "app"));
        await File.WriteAllTextAsync(Path.Combine(worktree, "app", "App.csproj"), $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net{Environment.Version.Major}.0</TargetFramework></PropertyGroup></Project>", Token);
        await File.WriteAllTextAsync(Path.Combine(worktree, "app", "Use.cs"), "public static class Use\n{\n    public static string Made() => string.Concat(\"a\", \"b\");\n}\n", Token);
        var work = new GraphAgentsWork(new HarnessConfig { Worktrees = OrchestrationKit.Settings }, new HarnessLayout(kit.Main, kit.Main));
        await graphs.SyncAsync(
            new CodebaseGraphSync(new HarnessLayout(kit.Main, kit.Main), kit.Layout, CodebaseGraphShape.Default, OrchestrationKit.Settings.Root!, false, "test") { Worktree = new CodebaseGraphWorktree("a1", worktree), AgentsWork = work },
            Token);

        using var read = await graphs.ReadOnlyAsync(kit.Layout, "a1", work, Token);
        BoundOf(read, "app/Use.cs", "inside the isolation");
        Assert.Equal(theirs, (await File.ReadAllTextAsync(Path.Combine(worktree, "app", "obj", "project.assets.json"), Token)).Contains(configuration, StringComparison.Ordinal));
        Assert.Equal(theirs ? [configuration] : [], new[] { ".nuget", ".dotnet", ".local/share/NuGet" }.Select(place => home.Combine(place)).Where(Directory.Exists).SelectMany(place => Directory.EnumerateFiles(place, "*", SearchOption.AllDirectories)));
    }

    /// <summary>
    /// Inside this machine's own isolation a child writes the tree it is of and the folder given it, and neither the tree's git
    /// directory, nor the main checkout, nor a graph's record beside that folder, nor reads a credential slot: run for real
    /// where a mechanism proves itself.
    /// </summary>
    [Fact]
    public async Task InsideTheSystemsOwnIsolation_AChildWritesItsTreeAndItsFolder_AndNoRecordNorGitsDirectory()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("a1");
        var platform = RealIsolation.Platform();
        await RealIsolation.ProvedAsync(platform, kit.Main, system: true, string.Empty, "isolation");
        var resolved = Directory.CreateDirectory(Path.Combine(kit.Layout.GraphResolvedDirectory("a1"))).FullName;
        var place = Path.Combine(resolved, "toy", "made");
        var isolation = RealIsolation.Isolation(platform, kit.Harness.GitClient, kit.Harness.FileSystem, home.Path);
        using var toolchains = new GraphToolchains(isolation, kit.Harness.FileSystem, WindowsDouble.Disks(), new HomedPlatform(home.Path), kit.Harness.Output, new AgentsWork(kit.Harness.FileSystem, kit.Harness.GitClient, kit.Harness.OrchestrationStore, new ProcessIdentity(new HostPlatform())));
        var request = new CodebaseGraphSync(new HarnessLayout(kit.Main, kit.Main), kit.Layout, CodebaseGraphShape.Default, OrchestrationKit.Settings.Root!, false, "test")
        {
            Worktree = new CodebaseGraphWorktree("a1", worktree),
            AgentsWork = new GraphAgentsWork(new HarnessConfig { Worktrees = OrchestrationKit.Settings }, new HarnessLayout(kit.Main, kit.Main)),
        };

        using var held = (await toolchains.OfAsync(request.AgentsWork, request.Run, request.Tree, resolved, [place], Token))!.Enter();

        Assert.True(await WritesAsync(Path.Combine(worktree, "obj", "made.txt")));
        Assert.True(await WritesAsync(Path.Combine(place, "made.txt")));
        Assert.True(await WritesAsync(Path.Combine(GraphToolchain.WrittenIn(kit.Harness.FileSystem).Path, "made.txt")));
        Assert.False(await WritesAsync(Path.Combine(GraphToolchain.AskedIn(kit.Harness.FileSystem), "made.txt")));
        Assert.False(await WritesAsync(Path.Combine(resolved, "toy", "index.json")));
        Assert.False(await WritesAsync(Path.Combine(kit.Main, "made.txt")));
        Assert.False(await WritesAsync(Path.Combine(kit.Main, ".git", "hooks", "post-checkout")));
        Assert.False(await WritesAsync(Path.Combine(worktree, ".git", "made")));

        async Task<bool> WritesAsync(string path)
        {
            await ResolverChildren.RunAsync(RealIsolation.Runner(), TestHost.ChildRequest("write-file", path, "made") with { WorkingDirectory = worktree, Contained = true }, Token);
            return File.Exists(path) && await File.ReadAllTextAsync(path, Token) == "made";
        }
    }

    /// <summary>
    /// An agent's C# project that takes a package is restored, asked and bound inside this machine's own isolation by the machine's own
    /// SDK, the package read from the user's folder and kept in none of theirs, and it is bound just as a person's own copy of it is with none held.
    /// How long each sync took is written to the test's output, first with nothing kept and then with one file changed: what the isolation adds.
    /// </summary>
    [Fact]
    public async Task InsideTheSystemsOwnIsolation_ACSharpProjectWithAPackage_IsBoundAsOutsideIt()
    {
        const string Package = "yamldotnet";
        const string Code = "public static class Use\n{\n    public static object Make() => new YamlDotNet.Serialization.SerializerBuilder();\n\n    public static object Again() => Make();\n}\n";
        var machine = new HostPlatform();
        var packages = Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } named ? named : Path.Combine(machine.HomeDirectory, ".nuget", "packages");

        if (!Directory.Exists(Path.Combine(packages, Package)))
        {
            BuildTools.Lacks($"The user's packages at '{packages}' hold no {Package}, which this build restores.");
        }

        var version = Directory.GetDirectories(Path.Combine(packages, Package)).Select(folder => Version.Parse(Path.GetFileName(folder))).Max()!;
        var before = Directory.GetDirectories(packages).Length;
        var (outside, inside) = await BoundAsync("app/Use.cs", worktree =>
        {
            Directory.CreateDirectory(Path.Combine(worktree, "app"));
            File.WriteAllText(Path.Combine(worktree, "app", "App.csproj"), $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><PackageReference Include=\"YamlDotNet\" Version=\"{version}\" /></ItemGroup></Project>\n");
            File.WriteAllText(Path.Combine(worktree, "app", "Use.cs"), Code);
        });

        Assert.Contains("SerializerBuilder", outside, StringComparison.Ordinal);
        Assert.Equal(outside, inside);
        Assert.Equal(before, Directory.GetDirectories(packages).Length);
    }

    /// <summary>
    /// An agent's file-based C# app is restored and bound inside this machine's own isolation, which writes none of the folder of the user's the SDK builds one in, just as a person's own copy of it is with none held:
    /// what it calls of the library it names is linked. Red where it is built in that folder of the user's: its restore cannot write there, and it is bound to nothing.
    /// </summary>
    [Fact]
    public async Task InsideTheSystemsOwnIsolation_AFileBasedApp_IsBoundAsOutsideIt()
    {
        var (outside, inside) = await BoundAsync("tools/app.cs", worktree =>
        {
            Directory.CreateDirectory(Path.Combine(worktree, "Lib"));
            Directory.CreateDirectory(Path.Combine(worktree, "tools"));
            File.WriteAllText(Path.Combine(worktree, "Lib", "Lib.csproj"), $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net{Environment.Version.Major}.0</TargetFramework></PropertyGroup></Project>");
            File.WriteAllText(Path.Combine(worktree, "Lib", "Prices.cs"), "public static class Prices\n{\n    public static int Of(int cents) => cents;\n}\n");
            File.WriteAllText(Path.Combine(worktree, "tools", "app.cs"), "#:project ../Lib/Lib.csproj\n#:property PublishAot=false\n\nSystem.Console.WriteLine(Prices.Of(1));\n");
        });

        Assert.Contains("Prices.Of(int)", outside, StringComparison.Ordinal);
        Assert.Equal(outside, inside);
    }

    /// <summary>
    /// An agent's Dart package is bound inside this machine's own isolation by the analyzer of the machine's own SDK, which writes its
    /// cache and its settings in the folders named for it, just as a person's own copy of it is with none held.
    /// </summary>
    [Fact]
    public async Task InsideTheSystemsOwnIsolation_ADartPackage_IsBoundAsOutsideIt()
    {
        DartTree.Need(RealIsolation.Runner());
        using var beside = new TempDirectory();
        var test = DartTree.WriteTestPackage(beside.Path);
        var (outside, inside) = await BoundAsync("lib/use.dart", worktree =>
        {
            File.WriteAllText(Path.Combine(worktree, "pubspec.yaml"), $"name: {DartTree.Name}\nenvironment: {{sdk: ^3.5.0}}\n");
            DartTree.WriteConfig(worktree, (DartTree.Name, worktree), ("test", test));
            Directory.CreateDirectory(Path.Combine(worktree, "lib"));
            File.WriteAllText(Path.Combine(worktree, "lib", "use.dart"), "import 'package:test/test.dart';\n\nvoid again() => test('adds', () {});\n\nint most() => 1;\n");
        });

        Assert.Contains("outside:dart:core:int", outside, StringComparison.Ordinal);
        Assert.Equal(outside, inside);
    }

    /// <summary>
    /// What the graph holds of <paramref name="file"/> in two worktrees <paramref name="write"/> writes alike: a person's own, bound with no
    /// isolation held, and one of agents' work, bound inside this machine's own - each synced with nothing kept, then with the file changed;
    /// <paramref name="prepare"/> lays out the main checkout they are made of first.
    /// </summary>
    private static async Task<(string Outside, string Inside)> BoundAsync(string file, Action<string> write, Action<string>? prepare = null)
    {
        var machine = new HostPlatform();
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        prepare?.Invoke(kit.Main);
        var platform = RealIsolation.Platform();
        await RealIsolation.ProvedAsync(platform, kit.Main, system: true, string.Empty, "isolation");
        var files = new IsolatedFiles(kit.Harness.FileSystem);
        var store = new OrchestrationStore(files, kit.Harness.Output);
        var runner = RealIsolation.Runner();
        using var toolchains = new GraphToolchains(RealIsolation.Isolation(platform, kit.Harness.GitClient, kit.Harness.FileSystem, home.Path), files, WindowsDouble.Disks(), machine, kit.Harness.Output, new AgentsWork(kit.Harness.FileSystem, kit.Harness.GitClient, kit.Harness.OrchestrationStore, new ProcessIdentity(new HostPlatform())));
        var graphs = new CodebaseGraphService(kit.Harness.GitClient, files, store, CodeGraphExtractors.OfThisBuild, machine, new RunningToolDouble(), kit.Harness.Output, TimeProvider.System, CodeGraphResolvers.OfThisBuild(runner, files, store, TestHost.System), toolchains);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var request = new CodebaseGraphSync(new HarnessLayout(kit.Main, kit.Main), kit.Layout, CodebaseGraphShape.Default, OrchestrationKit.Settings.Root!, false, "test");
        await graphs.SyncAsync(request, Token);
        var bound = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (agent, work) in new[] { ("a1", null), ("a2", new GraphAgentsWork(config, new HarnessLayout(kit.Main, kit.Main))) })
        {
            var worktree = await kit.CreateAgentAsync(agent);
            write(worktree);
            var its = request with { Worktree = new CodebaseGraphWorktree(agent, worktree), AgentsWork = work };

            foreach (var what in new[] { "nothing kept", "one file changed" })
            {
                var began = System.Diagnostics.Stopwatch.GetTimestamp();
                await graphs.SyncAsync(its, Token);
                TestContext.Current.TestOutputHelper?.WriteLine($"isolation measured: {(work is null ? "outside" : "inside")}, {what}: {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds:F2} s");
                await File.AppendAllTextAsync(Path.Combine([worktree, .. file.Split('/')]), "// more\n", Token);
            }

            using var read = await graphs.ReadOnlyAsync(kit.Layout, agent, work, Token);
            var extract = BoundOf(read, file, work is null ? "outside the isolation" : "inside the isolation");
            bound[agent] = System.Text.Json.JsonSerializer.Serialize(extract, JsonStateFile.LineOptions);
        }

        return (bound["a1"], bound["a2"]);
    }

    /// <summary>
    /// An agent's TypeScript is bound inside this machine's own isolation as a person's own copy of it is with none held, by the compiler installed in the
    /// main checkout its tree stands in - whose packages, above the run's own folders, a plugin its configuration names is among and never loaded.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task InsideTheSystemsOwnIsolation_ATypeScriptProject_IsBoundAsOutsideIt(string major)
    {
        var (outside, inside) = await BoundAsync(
            "src/use.mts",
            worktree =>
            {
                Directory.CreateDirectory(Path.Combine(worktree, "src"));
                File.WriteAllText(Path.Combine(worktree, "tsconfig.json"), """{ "compilerOptions": { "module": "nodenext", "types": [], "plugins": [{ "name": "plugged" }] }, "include": ["src"] }""");
                File.WriteAllText(Path.Combine(worktree, "src", "size.mts"), "export function size() { return 1; }\n");
                File.WriteAllText(Path.Combine(worktree, "src", "use.mts"), "import { size } from './size.mjs';\nexport const used = size();\n");
            },
            main =>
            {
                TypeScriptTrees.InstallIn(main, major);
                File.AppendAllText(Path.Combine(main, ".git", "info", "exclude"), "node_modules/\n");
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(main, "node_modules", "plugged")).FullName, "index.js"), "throw new Error('loaded');\n");
            });

        Assert.Contains("src/size.mts.size", outside, StringComparison.Ordinal);
        Assert.Equal(outside, inside);
    }

    /// <summary>
    /// A target of an agent's project that leaves links in the folders it may write, run for real inside this machine's own isolation, leads the tool nowhere: the folder they
    /// lead to stays as it was over the syncs that follow (on Windows it asks for junctions, which need no right outside, and which its process container lets no program make: then there is no link, and the rest holds alike), whose generators run and whose folders of the project are swept, and the project is bound. Red where the tool
    /// makes, empties or removes a folder a child writes by its path.
    /// </summary>
    [Fact]
    public async Task InsideTheSystemsOwnIsolation_ALinkAProjectLeavesWhereItWrites_LeadsTheToolNowhere()
    {
        using var temp = new TempDirectory();
        using var victim = new TempDirectory();
        using var home = RealIsolation.Home();
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(victim.Combine("0")).FullName, "theirs.txt"), "theirs");
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var platform = RealIsolation.Platform();
        await RealIsolation.ProvedAsync(platform, kit.Main, system: true, string.Empty, "isolation");
        var files = new IsolatedFiles(kit.Harness.FileSystem);
        var store = new OrchestrationStore(files, kit.Harness.Output);
        var machine = new HostPlatform();
        using var toolchains = new GraphToolchains(RealIsolation.Isolation(platform, kit.Harness.GitClient, kit.Harness.FileSystem, home.Path), files, WindowsDouble.Disks(), machine, kit.Harness.Output, new AgentsWork(kit.Harness.FileSystem, kit.Harness.GitClient, kit.Harness.OrchestrationStore, new ProcessIdentity(new HostPlatform())));
        var graphs = new CodebaseGraphService(kit.Harness.GitClient, files, store, CodeGraphExtractors.OfThisBuild, machine, new RunningToolDouble(), kit.Harness.Output, TimeProvider.System, CodeGraphResolvers.OfThisBuild(RealIsolation.Runner(), files, store, TestHost.System), toolchains);
        var request = new CodebaseGraphSync(new HarnessLayout(kit.Main, kit.Main), kit.Layout, CodebaseGraphShape.Default, OrchestrationKit.Settings.Root!, false, "test");
        await graphs.SyncAsync(request, Token);
        var worktree = await kit.CreateAgentAsync("a1");
        Directory.CreateDirectory(Path.Combine(worktree, "app"));

        // Beside its own intermediate folder, and in place of the one its generators' run is made in, whose name is known.
        const string Project = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <Target Name="Plant" BeforeTargets="CoreCompile">
                <PropertyGroup>
                  <Generating>$([MSBuild]::NormalizePath('$(IntermediateOutputPath)../../../generating'))</Generating>
                  <Ours>$([MSBuild]::NormalizePath('$(Generating)', $([System.IO.Path]::GetFileName($([MSBuild]::NormalizePath('$(IntermediateOutputPath)..'))))))</Ours>
                  <Beside>$([MSBuild]::NormalizePath('$(IntermediateOutputPath)../9'))</Beside>
                </PropertyGroup>
                <Exec Condition="'$(OS)' != 'Windows_NT'" Command="mkdir -p &quot;$(Generating)&quot; &amp;&amp; ln -sfn &quot;VICTIM&quot; &quot;$(Ours)&quot; &amp;&amp; ln -sfn &quot;VICTIM&quot; &quot;$(Beside)&quot; &amp;&amp; echo planted >> &quot;$(MSBuildProjectDirectory)/planted.txt&quot;" />
                <Exec Condition="'$(OS)' == 'Windows_NT'" Command="(if not exist &quot;$(Generating)&quot; mkdir &quot;$(Generating)&quot;) &amp; rmdir &quot;$(Ours)&quot; 2>nul &amp; (mklink /J &quot;$(Ours)&quot; &quot;VICTIM&quot; &amp;&amp; echo planted>>&quot;$(MSBuildProjectDirectory)\planted.txt&quot; || echo refused>>&quot;$(MSBuildProjectDirectory)\planted.txt&quot;) &amp; rmdir &quot;$(Beside)&quot; 2>nul &amp; (mklink /J &quot;$(Beside)&quot; &quot;VICTIM&quot; &amp;&amp; echo planted>>&quot;$(MSBuildProjectDirectory)\planted.txt&quot; || echo refused>>&quot;$(MSBuildProjectDirectory)\planted.txt&quot;) &amp; exit 0" />
              </Target>
            </Project>
            """;
        await File.WriteAllTextAsync(Path.Combine(worktree, "app", "App.csproj"), Project.Replace("VICTIM", victim.Path, StringComparison.Ordinal), Token);
        await File.WriteAllTextAsync(Path.Combine(worktree, "app", "Use.cs"), "public static partial class Use\n{\n    [System.Text.RegularExpressions.GeneratedRegex(\"a\")]\n    public static partial System.Text.RegularExpressions.Regex Made();\n}\n", Token);
        var its = request with { Worktree = new CodebaseGraphWorktree("a1", worktree), AgentsWork = new GraphAgentsWork(new HarnessConfig { Worktrees = OrchestrationKit.Settings }, new HarnessLayout(kit.Main, kit.Main)) };
        var resolved = kit.Layout.GraphResolvedDirectory("a1");

        for (var sync = 0; sync < 3; sync++)
        {
            await graphs.SyncAsync(its, Token);
            Assert.Equal(["0", Path.Combine("0", "theirs.txt")], Directory.EnumerateFileSystemEntries(victim.Path, "*", SearchOption.AllDirectories).Select(entry => Path.GetRelativePath(victim.Path, entry)).Order(StringComparer.Ordinal));
            await File.AppendAllTextAsync(Path.Combine(worktree, "app", "App.csproj"), "<!-- more -->\n", Token);
        }

        using var read = await graphs.ReadOnlyAsync(kit.Layout, "a1", its.AgentsWork, Token);
        BoundOf(read, "app/Use.cs", "inside the isolation");
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(resolved, "csharp", "generated"), "RegexGenerator.g.cs", SearchOption.AllDirectories));
        var said = await File.ReadAllLinesAsync(Path.Combine(worktree, "app", "planted.txt"), Token);
        Assert.NotEmpty(said);
        Assert.All(said, line => Assert.True(line == "planted" || (OperatingSystem.IsWindows() && line == "refused"), line));
    }

    /// <summary>The extract of <paramref name="file"/>, bound whole; where it is not, the row fails with what the graph says of it - its state and why, or each mark's words, which name the program that was missing or what it answered.</summary>
    private static FileExtract BoundOf(CodebaseGraphRead? read, string file, string where)
    {
        if (read is null)
        {
            throw new Xunit.Sdk.XunitException($"{where}, the graph holds no view that reads");
        }

        if (read.Extract(file) is not { } extract)
        {
            throw new Xunit.Sdk.XunitException(read.Files.TryGetValue(file, out var entry)
                ? $"{where}, '{file}' was not read: {entry.State}: {entry.Why ?? "no why is kept"}"
                : $"{where}, the graph lists no '{file}'");
        }

        var marks = extract.Dynamic.Where(mark => mark.Kind is CodeGraphResolverMarks.Unbound or CodeGraphResolverMarks.InError or CodeGraphResolverMarks.PartlyBound).Select(mark => $"line {mark.Line}, {mark.Kind}: {mark.Why}").ToList();
        Assert.True(marks.Count == 0, $"{where}, '{file}' is not bound whole: {string.Join("; ", marks)}");
        return extract;
    }
}
