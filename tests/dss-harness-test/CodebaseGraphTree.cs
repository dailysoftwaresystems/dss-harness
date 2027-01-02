using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>A tree, a run of it, and the sync of its graph over a registry the test chooses.</summary>
internal sealed class CodebaseGraphTree : IDisposable
{
    private readonly TempDirectory _temp;
    private readonly TempDirectory _worktrees = new();
    private readonly TempDirectory _elsewhere = new();
    private readonly CancellationToken _token = TestContext.Current.CancellationToken;
    private CodeGraphExtractors _registry;
    private CodebaseGraphShape _shape;
    private IGitClient _git;
    private IFileSystem? _files;
    private IHostPlatform _platform;
    private IReadOnlyList<ICodeGraphResolver>? _resolvers;
    private CodebaseGraphService _service;

    /// <summary>Every answer the tree handed out - a read only's (<see cref="ReadOnlyAsync"/>), a check's (<see cref="CheckAsync"/>) - let go as the tree ends.</summary>
    private readonly ConcurrentQueue<CodebaseGraphRead> _reads = new();

    private CodebaseGraphTree(TempDirectory temp, CodebaseGraphShape shape)
    {
        _temp = temp;
        _shape = shape;
        Tree = temp.Path;
        Layout = new HarnessLayout(temp.Path, temp.Path);
        Run = RecordLess(Layout, "run");
        _registry = new CodeGraphExtractors([Toy, new ListedExtractor(), new MarkdownExtractor(), new AmbiguousExtractor("ambone"), new AmbiguousExtractor("ambtwo")]);
        _git = Harness.GitClient;
        _platform = Harness.Platform;
        _service = Made();
        Output.When(output => output.Publish(Arg.Any<RunEvent>())).Do(call => Events.Enqueue(call.Arg<RunEvent>()));
    }

    public HarnessFactory Harness { get; } = new();

    /// <summary>
    /// The build tool the tree's C# resolver asks, at the process seam (<see cref="MsbuildDouble"/>): never the machine's, so
    /// no sync of a row restores or builds for real, and a C# file binds where a project file of the tree compiles it
    /// (<see cref="Project"/>).
    /// </summary>
    public MsbuildDouble Msbuild { get; } = new();

    /// <summary>
    /// The toy language's toolchain the tree's resolvers run, at the process seam beside <see cref="Msbuild"/>: what a toy
    /// resolver that installs its projects (<see cref="ToyResolver"/>) has run; a program neither answers is not on the machine.
    /// </summary>
    public ToyToolchain ToyToolchain { get; } = new();

    public ToyExtractor Toy { get; } = new();

    public ManualClock Clock { get; } = new();

    public IHarnessOutput Output { get; } = Substitute.For<IHarnessOutput>();

    /// <summary>Every event the syncs told of, in order.</summary>
    public ConcurrentQueue<RunEvent> Events { get; } = new();

    public HarnessLayout Layout { get; private set; }

    public OrchestratorLayout Run { get; private set; }

    public OrchestrationStore Store => Harness.OrchestrationStore;

    public string Tree { get; private set; }

    /// <summary>Where <see cref="MoveElsewhere"/> moves the tree.</summary>
    public string Elsewhere => _elsewhere.Combine("tree");

    /// <summary>The worktrees root the run says, whose state the graph never lists.</summary>
    public string WorktreesRoot { get; set; } = "worktrees";

    public static async Task<CodebaseGraphTree> CreateAsync(CodebaseGraphShape? shape = null)
    {
        var graph = new CodebaseGraphTree(new TempDirectory(), shape ?? CodebaseGraphShape.Default);
        await graph.Harness.InitializeGitRepositoryAsync(graph.Tree, TestContext.Current.CancellationToken);
        return graph;
    }

    /// <summary>The project file a repository's tree holds at its root where it holds C# (<see cref="RepositoryAsync"/>).</summary>
    public const string RepositoryProject = "Repository.csproj";

    /// <summary>What a repository's tree's project says (<see cref="RepositoryAsync"/>): an SDK project with xUnit's, whose tests its C# files hold.</summary>
    public static MsbuildProject RepositoryBuild => new() { Packages = ["xunit.v3"] };

    /// <summary>What the project of a repository's tree of the files <paramref name="paths"/> says: <see cref="RepositoryBuild"/>, of the SDK that compiles Razor's files too where one of them is.</summary>
    public static MsbuildProject RepositoryBuildOf(IEnumerable<string> paths) => RepositoryBuild with { Razor = paths.Any(RazorDouble.Is) };

    /// <summary>
    /// The tree of <paramref name="files"/> as a repository holds them, committed and synced over this build's implementations:
    /// where one of them is C#, with the project that compiles its C# files at its root (<see cref="RepositoryProject"/>, an SDK
    /// project with xUnit's), so they bind through the build tool's double as a repository's do. A row that tests C# no project
    /// compiles makes its tree without this, and says so.
    /// </summary>
    public static async Task<CodebaseGraphTree> RepositoryAsync(params (string Path, string Text)[] files)
    {
        var tree = await CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);

        if (files.Any(file => file.Path.EndsWith(".cs", StringComparison.Ordinal)))
        {
            tree.Project(RepositoryProject, RepositoryBuildOf(files.Select(file => file.Path)));
        }

        foreach (var (path, text) in files)
        {
            tree.Write(path, text);
        }

        await tree.CommitAsync();
        await tree.SyncAsync();
        return tree;
    }

    /// <summary>
    /// The tree of <paramref name="files"/> as <see cref="RepositoryAsync"/> makes one, the files of <paramref name="language"/> linked
    /// by what their reader read alone, as a language with no resolver's are: for a row of what the graph makes of such a file.
    /// </summary>
    public static async Task<CodebaseGraphTree> ByNamesAsync(string language, params (string Path, string Text)[] files)
    {
        var tree = (await CreateAsync()).ByNames(language);
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);

        if (files.Any(file => file.Path.EndsWith(".cs", StringComparison.Ordinal)))
        {
            tree.Project(RepositoryProject, RepositoryBuild);
        }

        foreach (var (path, text) in files)
        {
            tree.Write(path, text);
        }

        await tree.CommitAsync();
        await tree.SyncAsync();
        return tree;
    }

    /// <summary>This graph with no resolver for <paramref name="language"/>, whose files are linked by what their reader read alone; told before the first sync.</summary>
    public CodebaseGraphTree ByNames(string? language)
    {
        _named = language;
        return this;
    }

    private string? _named;

    public void Write(string path, string text) => WriteBytes(path, Encoding.UTF8.GetBytes(text));

    public void WriteBytes(string path, byte[] bytes)
    {
        var file = Path.Combine(Tree, path.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, bytes);
    }

    /// <summary>
    /// Writes the C# project file at <paramref name="path"/> - an SDK project, or <paramref name="spec"/> - which compiles the
    /// <c>.cs</c> files of its folder and below as the build tool's own globs do, and keeps what its builds write (<c>bin/</c>,
    /// <c>obj/</c>) out of the tree's listing, as a repository's ignore file does.
    /// </summary>
    public void Project(string path, MsbuildProject? spec = null)
    {
        Write(path, (spec ?? new MsbuildProject()).Text);
        Exclude("bin/", "obj/");
    }

    /// <summary>
    /// Writes the toy project file at <paramref name="path"/> (<see cref="ToyResolver.ProjectEnding"/>), whose folder and below
    /// are its files, and keeps the lock its install writes beside it (<see cref="ToyToolchain.Lock"/>) out of the tree's
    /// listing, as a repository's ignore file does.
    /// </summary>
    public void ToyProject(string path)
    {
        Write(path, "toy project\n");
        Exclude(ToyToolchain.Lock);
    }

    /// <summary>Keeps <paramref name="patterns"/> out of the tree's listing, each once, as the repository's own ignore file does.</summary>
    public void Exclude(params string[] patterns)
    {
        var exclude = Path.Combine(Tree, ".git", "info", "exclude");
        var held = File.Exists(exclude) ? File.ReadAllText(exclude) : string.Empty;
        var missing = patterns.Where(pattern => !held.Split('\n').Contains(pattern, StringComparer.Ordinal)).ToList();

        if (missing.Count > 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(exclude)!);
            File.WriteAllText(exclude, held + (held.Length == 0 || held.EndsWith('\n') ? string.Empty : "\n") + string.Concat(missing.Select(pattern => pattern + "\n")));
        }
    }

    public async Task CommitAsync(string? force = null)
    {
        if (force is not null)
        {
            await RunGitAsync("add", "--force", force);
        }

        await Harness.CommitAllAsync(Tree, "change", _token);
    }

    public async Task<string> RunGitAsync(params string[] arguments) => (await Harness.RunGitAsync(Tree, arguments, _token)).StandardOutput;

    public async Task<string> HeadAsync() => (await RunGitAsync("rev-parse", "HEAD")).Trim();

    /// <summary>A worktree of the tree's HEAD for <paramref name="agent"/>, outside the tree, as an agent's is.</summary>
    public async Task<string> WorktreeAsync(string agent)
    {
        var path = Path.Combine(_worktrees.Path, agent);
        await RunGitAsync("worktree", "add", "--detach", path);
        return path;
    }

    /// <summary>Writes <paramref name="text"/> to <paramref name="path"/> under <paramref name="tree"/>.</summary>
    public static void WriteIn(string tree, string path, string text)
    {
        var file = Path.Combine(tree, path.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    /// <summary>This graph synced by a process that could not load <paramref name="unloaded"/>, a part of the core, from now on (<see cref="CodeGraphExtractors.Unloaded"/>).</summary>
    public CodebaseGraphTree Without(DssHarness.Core.CorePartUnloaded unloaded)
    {
        _registry = new CodeGraphExtractors(_registry.All) { Unloaded = [unloaded] };
        _service = Made();
        return this;
    }

    /// <summary>This graph synced over a registry of <paramref name="extractors"/> from now on.</summary>
    public CodebaseGraphTree Over(params ICodeGraphExtractor[] extractors)
    {
        _registry = new CodeGraphExtractors(extractors);
        _service = Made();
        return this;
    }

    /// <summary>
    /// This graph synced with <paramref name="resolvers"/> binding their languages' files from now on, in place of this
    /// build's (<see cref="CodeGraphResolvers.OfThisBuild"/>): the service is given them as it is given any.
    /// </summary>
    public CodebaseGraphTree Resolving(params ICodeGraphResolver[] resolvers)
    {
        _resolvers = resolvers;
        _service = Made();
        return this;
    }

    /// <summary>This graph synced through <paramref name="git"/> from now on.</summary>
    public CodebaseGraphTree WithGit(IGitClient git)
    {
        _git = git;
        _service = Made();
        return this;
    }

    /// <summary>This graph synced by a service that holds nothing of it from now on, as a process begun again is.</summary>
    public CodebaseGraphTree Restarted()
    {
        _service = Made();
        return this;
    }

    /// <summary>
    /// The tree moved whole to <see cref="Elsewhere"/>, its run's records with it as they stand inside it, and synced there from
    /// now on by a service that holds nothing of it: every answer handed out is let go first, as each holds the records open.
    /// </summary>
    public CodebaseGraphTree MoveElsewhere()
    {
        while (_reads.TryDequeue(out var read))
        {
            read.Dispose();
        }

        Directory.Move(Tree, Elsewhere);
        Tree = Elsewhere;
        Layout = new HarnessLayout(Tree, Tree);
        Run = Run.RecordLess ? RecordLess(Layout, Run.Name) : OrchestratorLayout.Of(Layout, Run.Name);
        return Restarted();
    }

    /// <summary>The same tree given by <paramref name="root"/>, another path that leads to it, and synced by a service that holds nothing of it from now on.</summary>
    /// <param name="root">A short name of its folder, a link to it, a letter mapped to it.</param>
    public CodebaseGraphTree GivenAs(string root)
    {
        Tree = root;
        Layout = new HarnessLayout(root, root);
        Run = RecordLess(Layout, Run.Name);
        return Restarted();
    }

    /// <summary>This graph synced by a service that holds nothing of it, over <paramref name="files"/>, from now on.</summary>
    public CodebaseGraphTree WithFiles(IFileSystem files)
    {
        _files = files;
        _service = Made();
        return this;
    }

    /// <summary>This graph synced on <paramref name="platform"/> from now on.</summary>
    public CodebaseGraphTree WithPlatform(IHostPlatform platform)
    {
        _platform = platform;
        _service = Made();
        return this;
    }

    /// <summary>This graph synced in <paramref name="shape"/> from now on.</summary>
    public CodebaseGraphTree Shaped(CodebaseGraphShape shape)
    {
        _shape = shape;
        return this;
    }

    /// <summary>
    /// The layout of a graph kept where the orchestrator <paramref name="name"/> of <paramref name="layout"/> would be, beside
    /// no record (<see cref="OrchestratorLayout.RecordLessGraph"/>): every test layout of a graph no record stands beside,
    /// so none is read as an orchestrator's that no longer stands.
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <param name="name">The graph's name.</param>
    public static OrchestratorLayout RecordLess(HarnessLayout layout, string name)
        => OrchestratorLayout.RecordLessGraph(name, OrchestratorLayout.Of(layout, name).Directory);

    /// <summary>This graph's syncs made for the run <paramref name="name"/> from now on: a run the store lists.</summary>
    public CodebaseGraphTree ForRun(string name)
    {
        Run = OrchestratorLayout.Of(Layout, name);
        Directory.CreateDirectory(Run.Directory);
        File.WriteAllText(Run.RecordFile, "{}");
        return this;
    }

    /// <summary>A whole sync of the base, stopped by <paramref name="token"/> where it is given, and by the test's own where it is not.</summary>
    public async Task<CodebaseGraphSynced> SyncAsync(bool rebuild = false, CancellationToken? token = null)
    {
        // Every sync of the test is told apart by the clock, as syncs a minute apart are.
        Clock.Advance(TimeSpan.FromSeconds(1));
        return await _service.SyncAsync(Request(rebuild: rebuild), token ?? _token);
    }

    /// <summary>A whole sync of <paramref name="agent"/>'s view of <paramref name="worktree"/>.</summary>
    public async Task<CodebaseGraphSynced> SyncViewAsync(string agent, string worktree)
    {
        Clock.Advance(TimeSpan.FromSeconds(1));
        return await _service.SyncAsync(Request(agent, worktree), _token);
    }

    /// <summary>A sync of the base by <paramref name="paths"/> alone.</summary>
    public Task<CodebaseGraphSynced?> SyncPathsAsync(params string[] paths) => _service.SyncPathsAsync(Request(), paths, _token);

    /// <summary>
    /// The check of <paramref name="paths"/> in <paramref name="agent"/>'s view - the base's where it names none - whose answer
    /// holds the graph until the row lets it go, or the tree ends.
    /// </summary>
    public async Task<CodebaseGraphChecked> CheckAsync(string? agent, string? worktree, params string[] paths)
    {
        var answer = await _service.CheckAsync(Request(agent, worktree), paths, _token);
        _reads.Enqueue(answer.Read);
        return answer;
    }

    public Task DropAsync(string agent) => _service.DropViewAsync(Run, agent, _token);

    /// <summary>
    /// The run's graph read only - the base, or <paramref name="agent"/>'s view - as the query verb reads it: holding the
    /// graph until the row lets it go, or the tree ends.
    /// </summary>
    public async Task<CodebaseGraphRead?> ReadOnlyAsync(string? agent = null)
    {
        var read = await _service.ReadOnlyAsync(Run, agent, AgentsWork, _token);

        if (read is not null)
        {
            _reads.Enqueue(read);
        }

        return read;
    }

    /// <summary>The service the syncs run through.</summary>
    public ICodebaseGraphService Service => _service;

    public CodeGraphView View(string agent) => Store.ReadGraphView(Run, agent)!;

    public CodeGraphManifest Manifest() => Store.ReadGraphManifest(Run)!;

    /// <summary>The whole link of the graph as its lookups on disk hold it, of the manifest on disk (<see cref="GraphLookupsAlike.Whole(IFileSystem, OrchestratorLayout, string)"/>).</summary>
    public CodeGraphSymbolsFile Symbols() => GraphLookupsAlike.Whole(Harness.FileSystem, Run, Manifest().Digest)!;

    /// <summary>Where the record of the lookups of the graph of the manifest on disk is kept, whether or not one is there.</summary>
    public string LookupsFile => Run.GraphLookupsFile(Manifest().Digest);

    /// <summary>What the lookups on disk say they were made of.</summary>
    public GraphLookupsMade LookupsMade() => JsonStateFile.Read<GraphLookupsRecord>(Harness.FileSystem, LookupsFile)!.Made;

    /// <summary>Writes the record of the lookups on disk again, made of what <paramref name="made"/> says instead.</summary>
    public void LookupsMadeOf(Func<GraphLookupsMade, GraphLookupsMade> made)
    {
        var record = JsonStateFile.Read<GraphLookupsRecord>(Harness.FileSystem, LookupsFile)!;
        JsonStateFile.Write(Harness.FileSystem, LookupsFile, record with { Made = made(record.Made) }, _token);
    }

    public IReadOnlyList<string> Extracts()
        => Directory.Exists(Run.GraphExtractsDirectory)
            ? [.. Directory.EnumerateFiles(Run.GraphExtractsDirectory, "*", SearchOption.AllDirectories).Select(Path.GetFileName).Order(StringComparer.Ordinal)!]
            : [];

    /// <summary>The JSON the extract at <paramref name="extract"/> holds, inflated.</summary>
    public static string ExtractText(string extract)
    {
        using var inflated = new StreamReader(new System.IO.Compression.GZipStream(File.OpenRead(extract), System.IO.Compression.CompressionMode.Decompress));
        return inflated.ReadToEnd();
    }

    public IReadOnlyList<string> SyncLines() => File.ReadAllLines(Run.GraphSyncFile);

    /// <summary>
    /// Rewrites the extract kept at <paramref name="extract"/> as one of another schema - a record there that does not read
    /// as one of this build's, as a crash or a hand leaves it - and gives why it does not, as the store says it.
    /// </summary>
    public static string Unread(string extract)
    {
        var record = System.Text.Json.Nodes.JsonNode.Parse(ExtractText(extract))!;
        record["schema"] = 0;

        using (var written = new System.IO.Compression.GZipStream(File.Create(extract), System.IO.Compression.CompressionMode.Compress))
        {
            written.Write(System.Text.Encoding.UTF8.GetBytes(record.ToJsonString()));
        }

        return $"its schema is 0, and this build reads {SchemaAlone.Reads(CodeGraphManifest.ReadSchemas())}";
    }

    public void Dispose()
    {
        foreach (var read in _reads)
        {
            read.Dispose();
        }

        _temp.Dispose();
        _worktrees.Dispose();
        _elsewhere.Dispose();
        Msbuild.Dispose();
    }

    /// <summary>The sync of <paramref name="agent"/>'s view of <paramref name="worktree"/> - the base's where it names none - as the tests ask the service.</summary>
    public CodebaseGraphSync Request(string? agent = null, string? worktree = null, bool rebuild = false)
        => new(Layout, Run, _shape, WorktreesRoot, rebuild, "graph#1") { Worktree = agent is null ? null : new CodebaseGraphWorktree(agent, worktree!), AgentsWork = AgentsWork };

    /// <summary>What says the tree may hold agents' work, as each request says it; null, a person's own.</summary>
    public GraphAgentsWork? AgentsWork { get; set; }

    /// <summary>What decides the isolation of the toolchain of a tree whose request says it holds agents' work; none is held unless a test's answer says one.</summary>
    public TestIsolation Isolation { get; set; } = new();

    private CodebaseGraphService Made()
        => _files is { } files
            ? new(_git, files, new OrchestrationStore(files, Output), _registry, _platform, new RunningToolDouble("19.9.9"), Output, Clock, Resolvers(files, new OrchestrationStore(files, Output)), new GraphToolchains(Isolation, files, WindowsDouble.Disks(), Harness.Platform, Output, new AgentsWork(Harness.FileSystem, _git, Store, Harness.Identity)))
            : new(_git, Harness.FileSystem, Store, _registry, _platform, new RunningToolDouble("19.9.9"), Output, Clock, Resolvers(Harness.FileSystem, Store), new GraphToolchains(Isolation, Harness.FileSystem, WindowsDouble.Disks(), Harness.Platform, Output, new AgentsWork(Harness.FileSystem, _git, Store, Harness.Identity)));

    /// <summary>
    /// The resolvers the service is given: those the test chose, or this build's of the languages the implementations it chose
    /// read - the service refuses one of a language none reads - each on the tree's toolchains, never the machine's.
    /// </summary>
    private CodeGraphResolvers Resolvers(IFileSystem files, OrchestrationStore store)
    {
        var machine = new Machine(Tree, Own ?? Harness.ProcessRunner, _dart, (CSharpProjects.Dotnet, _buildTool ?? Msbuild), (ToyToolchain.Program, ToyToolchain));
        return _resolvers is { } chosen
            ? new CodeGraphResolvers(chosen, machine)
            : new CodeGraphResolvers([.. CodeGraphResolvers.OfThisBuild(machine, files, store, TestHost.System).All.Where(resolver => _registry.Find(resolver.Language) is not null && resolver.Language != _named)], machine);
    }

    /// <summary>
    /// The tree with this machine's own Dart SDK, whose analyzer binds its Dart files, and its package <paramref name="name"/> resolved as pub
    /// resolves one - <c>package:test</c> a few lines beside the tree. Skips the row where the machine has none (<see cref="DartTree.Need"/>).
    /// </summary>
    /// <param name="name">The package's name.</param>
    public CodebaseGraphTree WithDart(string name)
    {
        DartTree.Need(Harness.ProcessRunner);
        _dart = Harness.ProcessRunner;
        Write("pubspec.yaml", $"name: {name}\nenvironment: {{sdk: ^3.5.0}}\n");
        DartTree.WriteConfig(Tree, (name, Tree), ("test", DartTree.WriteTestPackage(_worktrees.Path)));
        Exclude(".dart_tool/");
        return Restarted();
    }

    private IProcessRunner? _dart;

    /// <summary>
    /// The tree with this machine's own .NET SDK, whose build tool and compiler bind its C#, in place of the double - its programs started through what <paramref name="through"/> makes of the machine's own, where a row gives it. Skips the row where the machine has none.
    /// </summary>
    public CodebaseGraphTree WithBuildTool(Func<IProcessRunner, IProcessRunner>? through = null)
    {
        Assert.SkipUnless(Harness.ProcessRunner.Locate(CSharpProjects.Dotnet).Present, "The build tool is not on this machine.");
        _buildTool = through is null ? Harness.ProcessRunner : through(Harness.ProcessRunner);
        _service = Made();
        return this;
    }

    private IProcessRunner? _buildTool;

    /// <summary>What runs the programs the tree itself holds, from the next service made on; this machine's own unless a row gives one.</summary>
    public IProcessRunner? Own { get; set; }

    /// <summary>
    /// The machine the tree's resolvers run on: each program one of <paramref name="toolchains"/> answers sent to it, and any
    /// other not found, as a machine without it says - never one of the real machine's, but one <paramref name="tree"/> itself holds, a compiler
    /// a row installed in it, which <paramref name="own"/> runs, with the node a TypeScript there runs on, and its Dart SDK through <paramref name="dart"/>, where the tree is one of Dart's
    /// that is bound (<see cref="WithDart"/>).
    /// </summary>
    private sealed class Machine(string tree, IProcessRunner own, IProcessRunner? dart, params (string Program, IProcessRunner Runner)[] toolchains) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            return Of(request.FileName) is { } runner ? runner.RunAsync(request, cancellationToken) : throw new ExecutableNotFoundException(request.FileName);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => Of(command)?.Locate(command) ?? new(command, DssHarness.Core.Hosts.ProgramFound.Nowhere);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Of(command)?.Locate(command, startsIn) ?? new(command, DssHarness.Core.Hosts.ProgramFound.Nowhere);

        /// <summary>What a run sees on this machine: the tree's build tool's (<see cref="MsbuildDouble.Sees"/>), never the process's the rows run in, which another of them may change.</summary>
        public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment) => Of(CSharpProjects.Dotnet)!.Sees(environment);

        private IProcessRunner? Of(string program)
            => toolchains.FirstOrDefault(toolchain => toolchain.Program == program).Runner
                ?? (Path.GetFileNameWithoutExtension(program) is "dart" or "flutter" ? dart
                    : program == "node" ? (Directory.Exists(Path.Combine(tree, "node_modules", "typescript")) ? own : null)
                    : Path.IsPathFullyQualified(program) && !Path.GetRelativePath(_real, program).StartsWith("..", StringComparison.Ordinal) ? own : null);

        /// <summary>The tree with no link in its path, as a program it holds is started by.</summary>
        private readonly string _real = new HarnessFactory().FileSystem.ResolveLinks(tree);
    }
}

/// <summary>
/// The toy language's toolchain at the process seam, for the tests: <c>toy install &lt;project&gt; --offline</c>, run with its
/// offline setting (<c>TOY_OFFLINE=1</c>), writes the project's lock beside it (<see cref="Lock"/>) - or, where it is told to
/// fail, says why and writes nothing. Anything else it is asked it refuses; where it is not installed, it cannot be started.
/// </summary>
internal sealed class ToyToolchain : IProcessRunner
{
    /// <summary>The toolchain's program.</summary>
    public const string Program = "toy";

    /// <summary>What its install writes beside a project: the project is ready where it is there.</summary>
    public const string Lock = "toy.lock";

    /// <summary>The setting its install runs offline by, and the value it is set to.</summary>
    public static IReadOnlyDictionary<string, string> Offline { get; } = new Dictionary<string, string>(StringComparer.Ordinal) { ["TOY_OFFLINE"] = "1" };

    /// <summary>Every run it was asked, in order.</summary>
    public List<ProcessRequest> Started { get; } = [];

    /// <summary>Whether the machine has it; where it does not, nothing it is asked can be started.</summary>
    public bool Installed { get; set; } = true;

    /// <summary>What each install says it failed on, where it is told to fail; none where it succeeds.</summary>
    public string? Failing { get; set; }

    public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        Started.Add(request);

        if (!Installed)
        {
            throw new ExecutableNotFoundException(request.FileName);
        }

        return Task.FromResult(request.Arguments.ToArray() switch
        {
            ["install", var project, "--offline"] when request.FileName == Program && File.Exists(project)
                && Offline.All(setting => request.Environment.GetValueOrDefault(setting.Key) == setting.Value) => Install(project),
            _ => Result(1, $"error TOY00: the toy toolchain does not answer '{request.FileName} {string.Join(' ', request.Arguments)}' with its offline setting\n"),
        });
    }

    public DssHarness.Core.Hosts.ProgramLocation Locate(string command)
        => Installed && command == Program ? new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command) : new(command, DssHarness.Core.Hosts.ProgramFound.Nowhere);

    public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);

    private ProcessResult Install(string project)
    {
        if (Failing is { } said)
        {
            return Result(1, $"installing {Path.GetFileName(project)}\nerror TOY01: {said}\n");
        }

        File.WriteAllText(Path.Combine(Path.GetDirectoryName(project)!, Lock), "locked\n");
        return Result(0, "installed\n");
    }

    private static ProcessResult Result(int code, string output) => new(code, output, string.Empty, TimeSpan.Zero, TimedOut: false);
}

/// <summary>
/// A resolver of the toy language (<see cref="ToyExtractor"/>) for the tests, binding its files through the one contract
/// every language's resolver binds by (<see cref="ICodeGraphResolver"/>) - what the rows of the bound graph are driven
/// through for any language: each call bound to the node the tree declares of the name it calls, and to nothing where it
/// declares none; each edge the test says given by the file that declares where it runs from; and each file the test
/// leaves unbound marked so with its why (<see cref="CodeGraphResolverMarks.Unbound"/>), no reference of it linked. Where it
/// installs its projects, each toy project (<see cref="ProjectEnding"/>) is prepared by its toolchain's install
/// (<see cref="ToyToolchain"/>) before the files of its folder bind - a file of no project, or of one whose install failed,
/// bound to nothing with why - and a project whose lock is gone, or a file of which it did not bind, is read again, so the
/// tree is bound again though no file of it changed (<see cref="JudgeAsync"/>). It keys each binding as a real resolver does,
/// by everything it read - each name the file writes with whether a file of the tree declares it, and each edge said of its
/// nodes; or why it is not bound - and its tag holds that key, so told a change it answers each file the change names and each
/// whose key moved, every other keeping the binding the graph holds. Told a change of a place whose files it holds as its
/// last bind left them (<see cref="ToyHeld"/>), it asks of those files alone - each the change names, and each naming a node
/// whose declaring came or went by it - each step counted (<see cref="DssHarness.Core.Work.Step"/>), so its pass costs what the change
/// reaches; told none, holding none, or installing its projects, it asks of every toy file the graph holds, held anew. Where
/// it keeps what it bound, a file the graph holds bound under its tag is handed back as the very extract held, as a resolver
/// whose build did not move hands it back.
/// </summary>
/// <param name="said">The edges its toolchain says, each given by the file that declares the node it runs from.</param>
/// <param name="unbound">The files no build of the toy language binds, each with why.</param>
/// <param name="installs">Whether it installs its projects before it binds their files.</param>
/// <param name="keeps">Whether it hands back the very extract the graph holds bound under its tag.</param>
/// <param name="also">Another language's files it binds with the toy's (<see cref="ToyExtractor"/> of that name), a call bound to what either declares; null for none.</param>
internal sealed class ToyResolver(IReadOnlyList<ExtractEdge> said, IReadOnlyDictionary<string, string>? unbound = null, bool installs = false, bool keeps = false, string? also = null) : ICodeGraphResolver
{
    /// <summary>What begins the tag of every file it binds, the key of what its binding read after it.</summary>
    public const string Tag = "bound:toy:";

    /// <summary>What begins the tag of a file of a tree whose projects it installs that it could not bind, a digest of why after it.</summary>
    public const string Unbound = "unbound:toy:";

    /// <summary>How a toy project file's name ends: the toy files of its folder and below are its.</summary>
    public const string ProjectEnding = ".toyproj";

    /// <summary>What it holds of each place's toy files, as its last bind left them (<see cref="ToyHeld"/>).</summary>
    private readonly Dictionary<string, ToyHeld> _held = new(StringComparer.Ordinal);

    /// <summary>The edges its toolchain says, by the node each runs from: each file's own looked up by its nodes alone.</summary>
    private readonly ILookup<string, ExtractEdge> _said = said.ToLookup(edge => edge.From, StringComparer.Ordinal);

    public string Language => "toy";

    public IReadOnlyList<string> Languages { get; } = also is null ? ["toy"] : ["toy", also];

    /// <summary>The node each of its languages would name a declaration of <paramref name="name"/> by.</summary>
    private IEnumerable<string> Named(string name) => Languages.Select(language => $"{language}:{name}");

    public IResolverPreparationEntry? Preparation => installs ? ToyInstall.Entry : null;

    /// <summary>
    /// Where it installs its projects, each of the tree not ready, read again: its lock is gone, or a file of it is not bound -
    /// the tree moved where any is; none where it installs none.
    /// </summary>
    public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tree);

        if (!installs)
        {
            return Task.FromResult(new CodeGraphJudgement([]));
        }

        var projects = Projects(tree);
        var loose = DssHarness.Core.Work.Each(tree.Entries)
            .Where(entry => Languages.Contains(entry.Value.Language) && entry.Value.Extract is not null && entry.Value.Settings?.StartsWith(Tag, StringComparison.Ordinal) != true)
            .Select(entry => ProjectOf(projects, entry.Key))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        return Task.FromResult(new CodeGraphJudgement([.. projects.Where(project => loose.Contains(project) || !File.Exists(LockOf(tree.Root, project)))]));
    }

    public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        lock (_held)
        {
            return Task.FromResult(Bound(request));
        }
    }

    /// <summary>Each file of the version, and each other whose names lead elsewhere among the side's files than its last bind left them, bound by what those declare.</summary>
    public Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(CodeGraphVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        var files = DssHarness.Core.Work.Each(version.Side.Entries)
            .Where(entry => Languages.Contains(entry.Value.Language))
            .Select(entry => (Path: entry.Key, Extract: version.Held(entry.Key)))
            .Where(file => file.Extract is not null)
            .ToList();
        var declared = files.SelectMany(file => file.Extract!.Nodes).Select(node => node.Id.Whole()).ToHashSet(StringComparer.Ordinal);
        var bound = new Dictionary<string, FileExtract>(StringComparer.Ordinal);

        foreach (var (path, extract) in files)
        {
            var was = version.Was?.Invoke(path);
            var why = unbound?.GetValueOrDefault(path) ?? was?.Dynamic.FirstOrDefault(mark => mark.Kind == CodeGraphResolverMarks.Unbound)?.Why;
            var edges = extract!.Nodes.SelectMany(node => _said[node.Id.Whole()]).ToList();
            var its = why is not null ? extract.UnboundBy(why) : extract with
            {
                Bound = true,
                References = [.. extract.References.Select(reference => reference with { Targets = [.. Named(reference.Name).Where(declared.Contains)] })],
                Edges = edges.Count > 0 ? edges : null,
            };

            if (version.Texts.ContainsKey(path) || !Targets(its).SequenceEqual(Targets(extract), StringComparer.Ordinal))
            {
                bound[path] = its;
            }
        }

        return Task.FromResult<IReadOnlyDictionary<string, FileExtract>>(bound);

        static IEnumerable<string> Targets(FileExtract of) => of.References.Select(reference => string.Join('|', reference.Targets ?? []));
    }

    /// <summary>What it binds of <paramref name="request"/>: each file it asks of (<see cref="Asked"/>), keyed and bound.</summary>
    private IReadOnlyDictionary<string, CodeGraphBoundFile> Bound(CodeGraphResolveRequest request)
    {
        var (asked, held) = Asked(request);
        var projects = installs ? Projects(request.Tree) : [];
        var bound = new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal);

        foreach (var path in asked)
        {
            DssHarness.Core.Work.Step();

            // The extract the graph holds of it now - the very one a binding kept is handed back as - whose names are the ones
            // it holds of it.
            if (request.Held(path) is not { } extract)
            {
                continue;
            }

            var edges = extract.Nodes.SelectMany(node => _said[node.Id.Whole()]).ToList();
            var why = unbound?.GetValueOrDefault(path) ?? (installs ? Unready(request, projects, path) : null);

            // The key of what its binding reads: why it is not bound; else each name it writes with whether a file of the tree
            // declares it, and each edge said of its nodes.
            var tag = why is not null
                ? installs ? Unbound + Digest(why) : Tag + Digest("unbound\n" + why)
                : Tag + Digest(string.Join('\n', extract.References.Select(reference => $"{reference.Name}\0{string.Join(',', Named(reference.Name).Select(held.Declares))}")
                    .Concat(edges.Select(edge => $"{edge.From}\0{edge.To}\0{edge.Kind}\0{edge.Line}"))));

            // Told a change, a file it does not name, bound under the key it would be given now, keeps the binding the graph holds.
            if (request.Changed is { } changed && !changed.Contains(path) && extract.Bound && request.Entries[path].Settings == tag)
            {
                continue;
            }

            if (why is not null)
            {
                bound[path] = new CodeGraphBoundFile(extract.UnboundBy(why), tag);
                continue;
            }

            if (keeps && extract.Bound && request.Entries[path].Settings == tag)
            {
                bound[path] = new CodeGraphBoundFile(extract, tag);
                continue;
            }

            bound[path] = new CodeGraphBoundFile(
                extract with
                {
                    Bound = true,
                    References = [.. extract.References.Select(reference => reference with { Targets = [.. Named(reference.Name).Where(held.Declares)] })],
                    Edges = edges.Count > 0 ? edges : null,

                    // What the graph holds of a file is what it last bound: a mark a binding before gave is no mark of this one.
                    Dynamic = [.. extract.Dynamic.Where(mark => !CodeGraphResolverMarks.IsOne(mark.Kind))],
                },
                tag);
        }

        return bound;
    }

    /// <summary>
    /// The files it binds of <paramref name="request"/>, in order, with what it holds of its place after it: told a change of
    /// a place whose files it holds, each it holds put right by each path the change names first - each such file of the toy
    /// language the graph holds, and each naming a node whose declaring came or went by the change; else every toy file the
    /// graph holds, held anew.
    /// </summary>
    private (IReadOnlyCollection<string> Asked, ToyHeld Held) Asked(CodeGraphResolveRequest request)
    {
        if (installs || request.Changed is not { } changed || !_held.TryGetValue(request.Place, out var held))
        {
            var whole = _held[request.Place] = new ToyHeld(Named);

            foreach (var (path, entry) in request.Entries)
            {
                DssHarness.Core.Work.Step();

                if (Languages.Contains(entry.Language) && request.Held(path) is { } extract)
                {
                    whole.Put(path, extract);
                }
            }

            return ([.. whole.Files.Order(StringComparer.Ordinal)], whole);
        }

        var asked = new SortedSet<string>(StringComparer.Ordinal);

        // Each node the change touched, with whether a file declared it before the change.
        var before = new Dictionary<string, bool>(StringComparer.Ordinal);

        foreach (var path in changed)
        {
            DssHarness.Core.Work.Step();
            held.Remove(path, before);

            if (request.Entries.TryGetValue(path, out var entry) && Languages.Contains(entry.Language) && request.Held(path) is { } extract)
            {
                held.Put(path, extract, before);
                asked.Add(path);
            }
        }

        foreach (var (node, declared) in before)
        {
            DssHarness.Core.Work.Step();

            if (declared == held.Declares(node))
            {
                continue;
            }

            foreach (var path in held.Naming(node))
            {
                DssHarness.Core.Work.Step();
                asked.Add(path);
            }
        }

        return (asked, held);
    }

    /// <summary>
    /// What it holds of a place's toy files as its last bind left them: each file's extract, how many files declare each node,
    /// and the files naming each node - put right by each path a change names, so it asks of what the change reaches alone.
    /// </summary>
    private sealed class ToyHeld(Func<string, IEnumerable<string>> named)
    {
        private readonly Dictionary<string, FileExtract> _extracts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _declared = new(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> _naming = new(StringComparer.Ordinal);

        /// <summary>Each file it holds, by its path.</summary>
        public IReadOnlyCollection<string> Files => _extracts.Keys;

        /// <summary>Whether a file it holds declares the node <paramref name="node"/>.</summary>
        public bool Declares(string node) => _declared.ContainsKey(node);

        /// <summary>Each file it holds whose references name the node <paramref name="node"/>.</summary>
        public IEnumerable<string> Naming(string node) => _naming.GetValueOrDefault(node) ?? [];

        /// <summary>
        /// Holds <paramref name="extract"/> as the file at <paramref name="path"/>'s; each node it declares put in
        /// <paramref name="before"/>, where given, with whether a file declared it before, unless there already.
        /// </summary>
        public void Put(string path, FileExtract extract, Dictionary<string, bool>? before = null)
        {
            _extracts[path] = extract;

            foreach (var node in extract.Nodes)
            {
                DssHarness.Core.Work.Step();
                var id = node.Id.Whole();
                before?.TryAdd(id, Declares(id));
                _declared[id] = _declared.GetValueOrDefault(id) + 1;
            }

            foreach (var reference in extract.References)
            {
                DssHarness.Core.Work.Step();

                foreach (var id in named(reference.Name))
                {
                    (_naming.TryGetValue(id, out var files) ? files : _naming[id] = new HashSet<string>(StringComparer.Ordinal)).Add(path);
                }
            }
        }

        /// <summary>
        /// Holds nothing of the file at <paramref name="path"/>; each node it declared put in <paramref name="before"/> as one a
        /// file declared, unless there already.
        /// </summary>
        public void Remove(string path, Dictionary<string, bool> before)
        {
            if (!_extracts.Remove(path, out var extract))
            {
                return;
            }

            foreach (var node in extract.Nodes)
            {
                DssHarness.Core.Work.Step();
                var id = node.Id.Whole();
                before.TryAdd(id, true);

                if (--_declared[id] == 0)
                {
                    _declared.Remove(id);
                }
            }

            foreach (var reference in extract.References)
            {
                DssHarness.Core.Work.Step();

                foreach (var id in named(reference.Name))
                {
                    if (_naming.TryGetValue(id, out var files) && files.Remove(path) && files.Count == 0)
                    {
                        _naming.Remove(id);
                    }
                }
            }
        }
    }

    /// <summary>Why the file at <paramref name="path"/> is not bound: of no project, its project's install failed, or its project is not installed; none where it is.</summary>
    private static string? Unready(CodeGraphResolveRequest request, IReadOnlyList<string> projects, string path)
        => ProjectOf(projects, path) is not { } project ? "no toy project holds it"
            : request.Prepared.GetValueOrDefault(project)?.Doubt
                ?? (File.Exists(LockOf(request.Root, project)) ? null : $"its project '{project}' is not installed");

    /// <summary>The first 32 hex digits of the SHA-256 of <paramref name="text"/>.</summary>
    private static string Digest(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32];

    /// <summary>The tree's toy projects, by their paths, in order.</summary>
    private static List<string> Projects(CodeGraphTree tree) => [.. DssHarness.Core.Work.Each(tree.Entries.Keys).Where(path => path.EndsWith(ProjectEnding, StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

    /// <summary>The project of <paramref name="projects"/> whose folder holds <paramref name="path"/> nearest; none where none does.</summary>
    private static string? ProjectOf(IReadOnlyList<string> projects, string path)
        => projects.Where(project => Folder(project) is var folder && (folder.Length == 0 || path.StartsWith(folder + "/", StringComparison.Ordinal))).MaxBy(project => Folder(project).Length);

    private static string Folder(string project) => project.LastIndexOf('/') is var at and >= 0 ? project[..at] : string.Empty;

    /// <summary>The lock the install of <paramref name="project"/> of the tree at <paramref name="root"/> writes.</summary>
    private static string LockOf(string root, string project)
        => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Path.Combine(root, project.Replace('/', Path.DirectorySeparatorChar))))!, ToyToolchain.Lock);

    /// <summary>The toy language's preparation: a project is ready where its install's lock is beside it, and is installed by its toolchain with its offline setting.</summary>
    private sealed class ToyInstall : IResolverPreparationEntry
    {
        public static ToyInstall Entry { get; } = new();

        public string Language => "toy";

        public IReadOnlyDictionary<string, string> Environment => ToyToolchain.Offline;

        public Task<bool> IsReadyAsync(string project, CancellationToken cancellationToken = default)
            => Task.FromResult(File.Exists(Path.Combine(Path.GetDirectoryName(project)!, ToyToolchain.Lock)));

        public Task<string> StandingAsync(string project, CancellationToken cancellationToken = default)
            => Task.FromResult(string.Join('\n', new[] { project, Path.Combine(Path.GetDirectoryName(project)!, ToyToolchain.Lock) }.Select(file => File.Exists(file) ? File.ReadAllText(file) : "none")));

        public Task<ResolverCommand> PrepareAsync(string project, string root, CancellationToken cancellationToken = default) => Task.FromResult<ResolverCommand>(new ResolverCommand.Told(ToyToolchain.Program, ["install", project, "--offline"]));
    }
}

/// <summary>
/// A toy language: each <c>class X</c> line declares the type <c>X</c>; under it each <c>def M</c> line declares its member
/// <c>X.M</c>, and a <c>test T</c> line its test <c>X.T</c>, which a runner lists by that name; under a member each <c>fn</c> line declares an anonymous function
/// it makes (<c>X.M.&lt;fn1&gt;</c>, counted a member); each <c>call Y</c> line calls <c>Y</c>, and each <c>find X</c> line
/// lists the members of <c>X</c> as it runs, from the node above it. A <c>call Y</c> line gives <c>Y</c> each word after it:
/// <c>fn</c>, an anonymous function the line's node makes there (<c>&lt;fnN&gt;</c>, counted with the member's), any other the
/// function it names, given as a value; a <c>use Y</c> line reads <c>Y</c>. A first line <c>// generated</c> marks the file
/// generated, a file that says <c>boom</c> fails it, a line <c>wrong</c> declares a type whose lines are not the file's, and
/// one that says <c>hold</c> waits for <see cref="Gate"/> where it is set. A member's lines, and its type's, run to the last
/// line under it.
/// </summary>
/// <param name="language">The language's name, which its files' extension and its nodes' ids are of: another than the toy's is a second language written as it is.</param>
internal sealed class ToyExtractor(string language = "toy") : ICodeGraphExtractor
{
    /// <summary>The kind of the mark a <c>find</c> line makes.</summary>
    public const string Finding = "reflection";

    private int _reads;

    /// <summary>What a file that says <c>hold</c> waits for; none where it is not set.</summary>
    public ManualResetEventSlim? Gate { get; set; }

    /// <summary>Set once a file that says <c>hold</c> waits.</summary>
    public ManualResetEventSlim Holding { get; } = new();

    /// <summary>How many files it has read.</summary>
    public int Reads => _reads;

    public string Language => language;

    public int Version { get; set; } = 1;

    public CodeGraphClaims Claims { get; } = CodeGraphClaims.OfExtensions($".{language}");

    public bool Outlines => false;

    public CodeGraphExtractorHelp Help { get; } = new("toy files", []);

    public FileExtract Extract(CodeFileInput input)
    {
        Interlocked.Increment(ref _reads);

        if (input.Text.Contains("boom"))
        {
            throw new InvalidOperationException("boom");
        }

        if (input.Text.Contains("hold") && Gate is { } gate)
        {
            Holding.Set();
            gate.Wait(TestBound.Hang.Span);
        }

        var lines = input.Lines;
        var nodes = new List<ExtractNode>();
        var references = new List<ExtractReference>();
        var marks = new List<ExtractDynamic>();
        var (type, member, made) = (-1, -1, 0);

        // The anonymous functions a line makes in a call's words: no line after is in them, so they follow every node a line opens.
        var given = new List<ExtractNode>();

        for (var at = 0; at < lines.Count; at++)
        {
            var line = at + 1;

            if (lines[at].StartsWith("class ", StringComparison.Ordinal))
            {
                var name = lines[at]["class ".Length..];
                nodes.Add(new ExtractNode($"{language}:{name}", CodeNodeKinds.Type, name, name, line, line, lines[at]));
                (type, member) = (nodes.Count - 1, -1);
            }
            else if (lines[at] == "wrong")
            {
                nodes.Add(new ExtractNode($"{language}:Wrong", CodeNodeKinds.Type, "Wrong", "Wrong", line, line + 8, "wrong"));
            }
            else if ((lines[at].StartsWith("def ", StringComparison.Ordinal) || lines[at].StartsWith("test ", StringComparison.Ordinal)) && type >= 0)
            {
                var owner = nodes[type];
                var name = lines[at][(lines[at].IndexOf(' ', StringComparison.Ordinal) + 1)..];
                var test = lines[at].StartsWith("test ", StringComparison.Ordinal);
                nodes.Add(new ExtractNode($"{owner.Id.Whole()}.{name}", CodeNodeKinds.Member, name, $"{owner.Qualified.Whole()}.{name}", line, line, lines[at])
                {
                    Parent = owner.Id,
                    Test = test,
                    Listed = test ? new ExtractTest([]) { Name = name } : null,
                });
                (member, made) = (nodes.Count - 1, 0);
                Under(line);
            }
            else if (lines[at] == "fn" && member >= 0)
            {
                var maker = nodes[member];
                var name = $"<fn{++made}>";
                nodes.Add(new ExtractNode($"{maker.Id.Whole()}.{name}", CodeNodeKinds.Member, name, $"{maker.Qualified.Whole()}.{name}", line, line, lines[at])
                {
                    Parent = maker.Id,
                    SubKind = CodeSubKinds.Delegate,
                    Anonymous = true,
                });
                Under(line);
            }
            else if (lines[at].StartsWith("call ", StringComparison.Ordinal) && nodes.Count > 0)
            {
                var words = lines[at].Split(' ');
                references.Add(new ExtractReference(nodes[^1].Id, CodeEdgeKinds.Calls, words[1], line));

                foreach (var word in words.Skip(2))
                {
                    if (word == "fn" && member >= 0)
                    {
                        var maker = nodes[^1];
                        var name = $"<fn{++made}>";
                        given.Add(new ExtractNode($"{maker.Id.Whole()}.{name}", CodeNodeKinds.Member, name, $"{maker.Qualified.Whole()}.{name}", line, line, word)
                        {
                            Parent = maker.Id,
                            SubKind = CodeSubKinds.Delegate,
                            Anonymous = true,
                        });
                    }
                    else
                    {
                        references.Add(new ExtractReference(nodes[^1].Id, CodeEdgeKinds.Uses, word, line));
                    }
                }

                Under(line);
            }
            else if (lines[at].StartsWith("use ", StringComparison.Ordinal) && nodes.Count > 0)
            {
                references.Add(new ExtractReference(nodes[^1].Id, CodeEdgeKinds.Uses, lines[at]["use ".Length..], line));
                Under(line);
            }
            else if (lines[at].StartsWith("find ", StringComparison.Ordinal) && nodes.Count > 0)
            {
                var found = lines[at]["find ".Length..];
                marks.Add(new ExtractDynamic(line, $"it lists the members of {found} as it runs", Finding)
                {
                    Node = nodes[^1].Id,
                });
                Under(line);
            }
        }

        return new FileExtract([.. nodes, .. given])
        {
            References = references,
            Dynamic = marks,
            Generated = lines[0].StartsWith("// generated", StringComparison.Ordinal) ? "a generator wrote it" : null,
            Gives = lines.Contains("gives") ? new ExtractSettings("toy-naming", 0, new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)) : null,
        };

        // The line ends the member open above it - and the function it made last, where the line is under that - and its type;
        // nothing where no member is open.
        void Under(int at)
        {
            if (member < 0)
            {
                return;
            }

            foreach (var open in new[] { type, member, nodes.Count - 1 }.Distinct())
            {
                nodes[open] = nodes[open] with { End = Math.Max(nodes[open].End, at) };
            }
        }
    }
}

/// <summary>An implementation whose content test of <c>.chk</c> fails on every file.</summary>
internal sealed class CheckingExtractor : ICodeGraphExtractor
{
    public string Language => "checking";

    public int Version => 1;

    public CodeGraphClaims Claims { get; } = new([], [new CodeGraphClaim(".chk", _ => throw new InvalidOperationException("no test of this."))]);

    public bool Outlines => false;

    public CodeGraphExtractorHelp Help { get; } = new("chk files", []);

    public FileExtract Extract(CodeFileInput input) => FileExtract.Empty;
}

/// <summary>An implementation of <c>.shr</c> memory runs out in: as it tests a content, or as it reads a file.</summary>
internal sealed class ShortExtractor(bool testing) : ICodeGraphExtractor
{
    public string Language => "short";

    public int Version => 1;

    public CodeGraphClaims Claims { get; } = new([], [new CodeGraphClaim(".shr", _ => testing ? throw new OutOfMemoryException() : true)]);

    public bool Outlines => false;

    public CodeGraphExtractorHelp Help { get; } = new("shr files", []);

    public FileExtract Extract(CodeFileInput input) => throw new OutOfMemoryException();
}

/// <summary>An implementation of <c>.dyn</c> that declares nothing and marks every line that says <c>dyn</c> a place it cannot bind, with why.</summary>
internal sealed class DynamicExtractor : ICodeGraphExtractor
{
    public string Language => "dynamic";

    public int Version => 1;

    public CodeGraphClaims Claims { get; } = CodeGraphClaims.OfExtensions(".dyn");

    public bool Outlines => false;

    /// <summary>The kind of every mark it makes, the sign of its one limit.</summary>
    public const string DynCall = "dyn-call";

    public CodeGraphExtractorHelp Help { get; } = new("dyn files", [new CodeGraphLimit("dyn-calls", "a call through dyn: marked dynamic") { Signs = [DynCall] }]);

    public FileExtract Extract(CodeFileInput input)
        => new([])
        {
            Dynamic = [.. input.Lines.Select((line, at) => (line, at)).Where(one => one.line.StartsWith("dyn", StringComparison.Ordinal)).Select(one => new ExtractDynamic(one.at + 1, $"a call through {one.line}", DynCall))],
        };
}

/// <summary>One of implementations that claim <c>.mk</c>, each saying a file is its own where its text holds its marker, anywhere in it.</summary>
internal sealed class MarkedExtractor(string language, string marker) : ICodeGraphExtractor
{
    public string Language => language;

    public int Version => 1;

    public CodeGraphClaims Claims { get; } = new([], [new CodeGraphClaim(".mk", text => text.Contains(marker))]);

    public bool Outlines => false;

    public CodeGraphExtractorHelp Help { get; } = new("mk files", []);

    public FileExtract Extract(CodeFileInput input) => FileExtract.Empty;
}

/// <summary>One of two implementations that claim <c>.amb</c> and both say yes to every file.</summary>
internal sealed class AmbiguousExtractor(string language) : ICodeGraphExtractor
{
    public string Language => language;

    public int Version => 1;

    public CodeGraphClaims Claims { get; } = new([], [new CodeGraphClaim(".amb", _ => true)]);

    public bool Outlines => false;

    public CodeGraphExtractorHelp Help { get; } = new("amb files", []);

    public FileExtract Extract(CodeFileInput input) => FileExtract.Empty;
}
