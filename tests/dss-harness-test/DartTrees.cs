using System.Text.Json.Nodes;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Projects;

namespace DssHarness.Tests;

/// <summary>
/// A tree of Dart files on disk, bound as a sync binds one by the analyzer of this machine's own Dart SDK. What pub would write of
/// its packages is written by the row, so nothing is fetched; <c>package:test</c> is a package of a few lines beside the tree, which
/// declares what the real one does. A machine with no Dart SDK skips the rows of it, but one meant to hold every test runner.
/// </summary>
internal sealed class DartTree : IDisposable
{
    /// <summary>The package the tree's own files are of.</summary>
    public const string Name = "shop";

    /// <summary>What <c>package:test</c> declares, as far as the rows call it.</summary>
    private const string TestPackage = """
        void test(Object? description, dynamic Function() body, {Object? tags}) {}
        void group(Object? description, dynamic Function() body, {Object? tags}) {}
        void setUp(dynamic Function() callback) {}
        void expect(dynamic actual, dynamic matcher) {}
        Object closeTo(num value, num delta) => value;
        Object startsWith(Object? prefix) => prefix!;
        """;

    private readonly TempDirectory _temp = new();
    private readonly TempDirectory _beside = new();
    private readonly Dictionary<string, CodeGraphFileEntry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FileExtract> _extracts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _changed = new(StringComparer.Ordinal);
    private readonly CodeGraphResolvers _resolvers;
    private readonly IProcessRunner _runner;
    private readonly string _test;
    private bool _bound;

    /// <summary>A tree of the package <see cref="Name"/>, resolved, bound over <paramref name="runner"/>; over this machine's own Dart where none is given, which the row then needs.</summary>
    public DartTree(IProcessRunner? runner = null, params IReadOnlyList<(string Path, string Text)> files)
        : this(runner, Files, files)
    {
    }

    /// <summary>A tree as the other makes one, whose resolver looks at the disk through <paramref name="fileSystem"/>.</summary>
    public DartTree(IProcessRunner? runner, IFileSystem fileSystem, params IReadOnlyList<(string Path, string Text)> files)
    {
        _runner = runner ?? new HarnessFactory().ProcessRunner;

        if (runner is null)
        {
            Need(_runner);
        }

        Resolver = new DartResolver(_runner, fileSystem, new HarnessFactory().OrchestrationStore, TestHost.System);
        _resolvers = new CodeGraphResolvers([Resolver], _runner);
        _test = WriteTestPackage(_beside.Path);
        Write((Pubspec.FileName, $"name: {Name}\nenvironment: {{sdk: ^3.5.0}}\n"));
        Resolved(string.Empty, Name);
        Write([.. files]);
    }

    /// <summary>The machine's own files.</summary>
    public static IFileSystem Files { get; } = new PhysicalFileSystem(FilePermissionsFactory.Create());

    /// <summary>Skips the row where this machine has no Dart SDK on its PATH - or fails it, where the machine is meant to hold every test runner.</summary>
    /// <param name="runner">Finds it.</param>
    public static void Need(IProcessRunner runner)
    {
        if (Missing(runner) is { } missing)
        {
            BuildTools.LacksRunner(missing);
        }
    }

    /// <summary>What a row over this machine's own Dart needs that is not here, as its skip says it; null where nothing is.</summary>
    /// <param name="runner">Finds it.</param>
    public static string? Missing(IProcessRunner runner)
        => new DartSdks(runner, Files, TestHost.System).Of(Path.GetTempPath(), string.Empty, null).Lacks is { } lacks ? $"This machine lacks a Dart SDK, whose analyzer binds Dart: {lacks}." : null;

    /// <summary>Writes the stand-in of <c>package:test</c> in <paramref name="folder"/>, and answers its own folder.</summary>
    /// <param name="folder">A folder outside every tree.</param>
    public static string WriteTestPackage(string folder)
    {
        var package = Path.Combine(folder, "test");
        Directory.CreateDirectory(Path.Combine(package, "lib"));
        File.WriteAllText(Path.Combine(package, "lib", "test.dart"), TestPackage);
        return package;
    }

    /// <summary>The resolver.</summary>
    public DartResolver Resolver { get; }

    /// <summary>The packages of the tree, looked for over <paramref name="runner"/>.</summary>
    /// <param name="runner">Finds the SDKs.</param>
    public async Task<DartPackages> PackagesAsync(IProcessRunner runner)
        => new(Tree(), runner, Files, TestHost.System, await CodeGraphCheckouts.OfAsync(Files, Root, TestContext.Current.CancellationToken));

    /// <summary>The text of the file at <paramref name="path"/> as it was last written.</summary>
    /// <param name="path">A file of the tree.</param>
    public string TextOf(string path) => _texts[path];

    /// <summary>Where the tree stands.</summary>
    public string Root => _temp.Path;

    /// <summary>A folder of its own beside the tree.</summary>
    public string Beside => _beside.Path;

    /// <summary>Each file of the tree, as a sync keeps it.</summary>
    public IReadOnlyDictionary<string, CodeGraphFileEntry> Entries => _entries;

    /// <summary>What the graph holds of the file at <paramref name="path"/>.</summary>
    /// <param name="path">A Dart file of the tree.</param>
    public FileExtract this[string path] => _extracts[path];

    /// <summary>Writes what pub writes of the package in <paramref name="folder"/>, called <paramref name="name"/>, with <c>package:test</c> and each of <paramref name="also"/>.</summary>
    /// <param name="folder">Its folder, from the root.</param>
    /// <param name="name">Its name.</param>
    /// <param name="also">Another package, with its folder.</param>
    public void Resolved(string folder, string name, params (string Name, string Folder)[] also)
        => WriteConfig(Path.Combine(Root, folder), [(name, Path.Combine(Root, folder)), ("test", _test), .. also]);

    /// <summary>Writes the <c>package_config.json</c> of <paramref name="folder"/>, which lists <paramref name="packages"/>.</summary>
    /// <param name="folder">An absolute folder.</param>
    /// <param name="packages">Each package it lists, with its absolute folder.</param>
    public static void WriteConfig(string folder, params (string Name, string Folder)[] packages)
    {
        var config = new JsonObject
        {
            ["configVersion"] = 2,
            ["packages"] = new JsonArray([.. packages.Select(package => (JsonNode)new JsonObject { ["name"] = package.Name, ["rootUri"] = new Uri(package.Folder).AbsoluteUri, ["packageUri"] = "lib/", ["languageVersion"] = "3.5" })]),
        };

        Directory.CreateDirectory(Path.Combine(folder, ".dart_tool"));
        File.WriteAllText(Path.Combine(folder, ".dart_tool", "package_config.json"), config.ToJsonString());
    }

    /// <summary>Writes <paramref name="files"/>, each a file the tree tracks, changed since the last bind.</summary>
    /// <param name="files">Each file's path and text.</param>
    public void Write(params (string Path, string Text)[] files)
    {
        foreach (var (path, text) in files)
        {
            _temp.WriteFile(path, text);
            _texts[path] = text.TrimStart('\uFEFF');
            _changed.Add(path);
            var blob = FileContentHash.HalfOf(FileContentHash.OfText(text));

            if (!path.EndsWith(".dart", StringComparison.Ordinal))
            {
                _entries[path] = new CodeGraphFileEntry(blob, CodeFileStates.Listed, text.Length);
                continue;
            }

            _extracts[path] = new DartExtractor().Extract(new CodeFileInput(path, _texts[path]));
            _entries[path] = new CodeGraphFileEntry(blob, CodeFileStates.Parsed, text.Length) { Language = DartExtractor.Name, Lines = CodeFileText.Lines(text).Count, Extract = "read" };
        }
    }

    /// <summary>Writes the file at <paramref name="path"/> as one git ignores, which no tree tracks.</summary>
    /// <param name="path">The file.</param>
    /// <param name="text">Its text.</param>
    public void Ignored(string path, string text) => _temp.WriteFile(path, text);

    /// <summary>Takes the file at <paramref name="path"/> out of the tree.</summary>
    /// <param name="path">The file.</param>
    public void Remove(string path)
    {
        File.Delete(_temp.Combine(path.Split('/')));
        _entries.Remove(path);
        _extracts.Remove(path);
        _texts.Remove(path);
        _changed.Add(path);
    }

    /// <summary>The tree, as a sync hands it.</summary>
    /// <param name="changed">What changed; null of every file.</param>
    public CodeGraphTree Tree(IReadOnlySet<string>? changed = null) => new(Root, Path.Combine(Beside, "place"), new Dictionary<string, CodeGraphFileEntry>(_entries, StringComparer.Ordinal)) { Changed = changed };

    /// <summary>Binds the tree as a sync does - the first time every file, then what changed since - and answers the files it bound, in order.</summary>
    public async Task<IReadOnlyList<string>> BindAsync()
    {
        var binding = await _resolvers.BindAsync(Resolver, Tree(_bound ? new HashSet<string>(_changed, StringComparer.Ordinal) : null), path => _extracts.GetValueOrDefault(path), _resolvers.Preparation(), TestContext.Current.CancellationToken);
        Assert.Null(binding.Failed);
        _bound = true;
        _changed.Clear();

        foreach (var (path, bound) in binding.Files)
        {
            Assert.Null(bound.Extract.Problem(DartExtractor.Name, _entries[path].Lines!.Value));
            _extracts[path] = bound.Extract;
            _entries[path] = _entries[path] with { Settings = bound.Tag };
        }

        return [.. binding.Files.Keys.Order(StringComparer.Ordinal)];
    }

    /// <summary>What the graph's one linker makes of what is held.</summary>
    public CodeGraphLinked Linked() => CodeGraphLinker.Link([.. _extracts.Select(file => new CodeGraphFile(file.Key, DartExtractor.Name, file.Value))], TreeRoots.Any);

    /// <summary>The tree as it is held, to ask the graph's questions of.</summary>
    /// <param name="also">Each file of no Dart code to hold beside them.</param>
    public AffectedTree Affecting(params IReadOnlyList<string> also)
        => _extracts.Aggregate(AffectedTree.Of([.. _extracts.Keys.Concat(also).Select(path => (path, _texts[path]))]), (tree, file) => tree.Rebound(file.Key, _ => file.Value));

    /// <inheritdoc/>
    public void Dispose()
    {
        _temp.Dispose();
        _beside.Dispose();
    }

    /// <summary>What <paramref name="from"/> of <paramref name="extract"/> is linked to: each reference's kind and targets, in the order written.</summary>
    /// <param name="extract">A file's extract.</param>
    /// <param name="from">A declaration's id.</param>
    public static IReadOnlyList<string> Links(FileExtract extract, string from)
        => [.. extract.References.Where(reference => reference.From.Whole() == from).Select(reference => $"{reference.Kind} {string.Join(", ", reference.Targets!)}")];

    /// <summary>What <paramref name="extract"/> says it could not follow, with each line.</summary>
    /// <param name="extract">A file's extract.</param>
    public static IReadOnlyList<string> Marks(FileExtract extract) => [.. extract.Dynamic.Select(mark => $"{mark.Line} {mark.Kind}: {mark.Why}")];
}

/// <summary>A machine as Dart's resolver looks at it: what its PATH finds, the environment its children see, and what each program started answers.</summary>
/// <param name="programs">Where each program found is, by its name.</param>
/// <param name="environment">The environment.</param>
/// <param name="answer">What a program started answers; null where none may be started.</param>
internal sealed class DartMachine(IReadOnlyDictionary<string, string> programs, IReadOnlyDictionary<string, string?>? environment = null, Func<ProcessRequest, ProcessResult>? answer = null) : IProcessRunner
{
    /// <summary>Each program started.</summary>
    public List<ProcessRequest> Started { get; } = [];

    /// <inheritdoc/>
    public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
    {
        Started.Add(request);
        return Task.FromResult(answer is null ? throw new InvalidOperationException($"{request.FileName} is started, and nothing may be.") : answer(request));
    }

    /// <inheritdoc/>
    public ProgramLocation Locate(string command) => programs.TryGetValue(command, out var path) ? new(command, ProgramFound.OnPath, path) : new(command, ProgramFound.Nowhere);

    /// <inheritdoc/>
    public ProgramLocation Locate(string command, string startsIn) => Locate(command);

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> given) => environment ?? new Dictionary<string, string?>(StringComparer.Ordinal);

    /// <summary>Makes what a Dart SDK is told by in <paramref name="folder"/>, and answers its <c>dart</c>.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="version">Its version.</param>
    public static string Sdk(string folder, string version)
    {
        var program = Path.Combine(folder, "bin", OperatingSystem.IsWindows() ? "dart.exe" : "dart");

        foreach (var (file, text) in new[] { (Path.Combine(folder, "version"), version + "\n"), (Path.Combine(folder, "lib", "core", "core.dart"), "library dart.core;\n"), (program, string.Empty) })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }

        return program;
    }
}
